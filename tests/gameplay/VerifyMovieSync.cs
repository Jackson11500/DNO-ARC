using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyMovieSync
{
    static int checks;
    static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); checks++; }
    static IEnumerable<TypeDefinition> Types(TypeDefinition t)
    {
        yield return t;
        foreach (var n in t.NestedTypes.SelectMany(Types)) yield return n;
    }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return "";
        var c=m.Body.Instructions;
        Func<Instruction,int> pos=i=>i==null ? -1 : c.IndexOf(i);
        return String.Join("\n", c.Select(i=>{
            object operand=i.Operand;
            if (operand is Instruction) operand=pos((Instruction)operand);
            if (operand is Instruction[]) operand=String.Join(",",((Instruction[])operand).Select(pos));
            return i.OpCode.Name+" "+operand;
        }).Concat(m.Body.ExceptionHandlers.Select(h=>String.Join(",",h.HandlerType,h.CatchType,pos(h.TryStart),
            pos(h.TryEnd),pos(h.HandlerStart),pos(h.HandlerEnd),pos(h.FilterStart)))));
    }
    static bool Is(Instruction i,string type,string name)
    {
        var member=i.Operand as MemberReference;
        return member!=null && member.DeclaringType!=null && member.DeclaringType.Name==type && member.Name==name;
    }
    static string[] Calls(MethodDefinition m)
    {
        return m.Body.Instructions.Where(i=>i.Operand is MethodReference).Select(i=>i.Operand.ToString()).ToArray();
    }
    static void CheckAdapter(MethodDefinition before,MethodDefinition after)
    {
        var code=after.Body.Instructions;
        var gate=code.Single(i=>Is(i,"CinematicWorld","ActiveTrafficMovie"));
        var test=code.Single(i=>Is(i,"MovieTraffic",after.Name=="Render" ? "Interpolate":"Begin"));
        Check(gate.Offset<test.Offset && test.Next.OpCode==OpCodes.Brfalse, "missing scoped gate");
        var skip=(Instruction)test.Next.Operand;
        if(after.Name=="Render")
        {
            Check(code.Count(i=>i.Offset<gate.Offset && i.Operand is MethodReference &&
                ((MethodReference)i.Operand).Name=="CheckDeadline")==2,"replica timeout checks");
            Check(code.Single(i=>Is(i,"NetworkWorld","interpolation")).Offset>test.Offset &&
                Is(skip.Next,"NetworkWorld","manager") && code.Any(i=>i.Offset>skip.Offset &&
                Is(i,"ReplicaPresentation","ApplyPresentationClock")), "preserve clock after interpolation");
            Check(after.Body.ExceptionHandlers.Any(h=>h.TryStart.Offset>test.Offset && h.HandlerEnd==skip), "skip entire enumerator");
        }
        else
        {
            Check(code.Single(i=>Is(i,"CinematicWorld","Capture")).Offset<gate.Offset, "movie capture must remain");
            foreach(var f in new[]{"birthBarrier","missingCrewOwners","nextId","objects"})
                Check(code.Any(i=>i.Offset>gate.Offset && i.Offset<test.Offset && Is(i,"NetworkWorld",f)), "host guard "+f);
            var include=code.Single(i=>Is(i,"MovieTraffic","Includes"));
            var send=code.Single(i=>Is(i,"MovieTraffic","Send"));
            Check(test.Offset<include.Offset && include.Offset<send.Offset && send.Offset<skip.Offset &&
                skip.Previous.OpCode==OpCodes.Initobj && skip.Next.Operand.ToString().Contains("readerCompared"), "only actor traversal may be skipped");
            Check(code.Any(i=>i.Offset<send.Offset && Is(i,"ReplicaBirthBarrier","CanSend")) &&
                code.Any(i=>i.Offset<send.Offset && Is(i,"ActorCaptureSlice","SampleTime")),"original birth barrier and clock");
            Check(code.Any(i=>i.Offset>skip.Offset && Is(i,"ActorCaptureSlice","get_CaptureGlobals")),"globals still scheduled");
        }
        // Compare every original call in order, allowing only these two replacements
        // and the new budget checks. This includes spawn/retire and pending queues.
        var old=before.Body.Instructions.Where(i=>i.Operand is MethodReference &&
            !Is(i,"ActorCaptureSlice","Contains") && !Is(i,"InterestScheduler","ShouldSend")).Select(i=>i.Operand.ToString());
        var kept=code.Where(i=>i.Operand is MethodReference && (i.Offset<gate.Offset || i.Offset>test.Offset) &&
            !Is(i,"MovieTraffic","Includes") && !Is(i,"MovieTraffic","Send")).Select(i=>i.Operand.ToString());
        Check(old.SequenceEqual(kept),"unrelated call changed in "+before.Name);
    }
    static void Main(string[] args)
    {
        var resolver=new DefaultAssemblyResolver();
        foreach(var dir in args.Skip(2)) resolver.AddSearchDirectory(dir);
        var rp=new ReaderParameters{AssemblyResolver=resolver};
        int changes=0;
        foreach(bool core in new[]{true,false})
        {
            var name="DnoCoop."+(core?"Core":"GameAdapter")+".dll";
            using(var before=ModuleDefinition.ReadModule(Path.Combine(args[core?1:0],name),rp))
            using(var after=ModuleDefinition.ReadModule(Path.Combine(args[2],name),rp))
            // ResidentCapture verifies the two metadata calls added later to
            // CaptureSlice.MoveNext and checks that method against the final DLL.
            using(var beforeResident=ModuleDefinition.ReadModule(Path.Combine(core ? args[3] : args[5],name),rp))
            using(var final=ModuleDefinition.ReadModule(Path.Combine(args[3],name),rp))
            {
                Check(!final.AssemblyReferences.Any(a=>a.Name.Contains("MovieTrafficHelper")), "standalone helper");
                var methods=after.Types.SelectMany(Types).SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName);
                var output=final.Types.SelectMany(Types).SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName);
                foreach(var old in before.Types.SelectMany(Types).SelectMany(t=>t.Methods))
                {
                    var updated=methods[old.FullName]; methods.Remove(old.FullName);
                    if(Body(old)==Body(updated)) { checks++; continue; }
                    changes++;
                    var published = output[old.FullName];
                    if (!core && old.DeclaringType.Name.StartsWith("<CaptureSlice>") && old.Name=="MoveNext")
                        published=beforeResident.GetTypes().SelectMany(t=>t.Methods).Single(m=>m.FullName==old.FullName);
                    Check(Body(updated)==Body(published),"lost change "+old.FullName);
                    if(core)
                    {
                        Check(old.Name=="ShouldSend" && old.DeclaringType.Name=="InterestScheduler","core scope");
                        var impl=updated.DeclaringType.Methods.Single(m=>m.Name=="ShouldSendForCapture");
                        Check(Calls(old).SequenceEqual(Calls(impl)) && impl.Body.Instructions.Count==old.Body.Instructions.Count,"same comparison and bounds");
                        for(int j=0;j<old.Body.Instructions.Count;j++)
                        {
                            var a=old.Body.Instructions[j]; var b=impl.Body.Instructions[j];
                            if(a.OpCode==OpCodes.Ldc_R8 && (double)a.Operand==0.999) Check(b.OpCode==OpCodes.Ldarg_3,"configurable refresh");
                            else Check(a.OpCode==b.OpCode && (a.Operand is Instruction ?
                                old.Body.Instructions.IndexOf((Instruction)a.Operand)==impl.Body.Instructions.IndexOf((Instruction)b.Operand) :
                                Convert.ToString(a.Operand)==Convert.ToString(b.Operand)), "scheduler logic changed at "+j);
                        }
                        Check(updated.Body.Instructions.Count==6 && (double)updated.Body.Instructions[3].Operand==0.999 &&
                            updated.Body.Instructions[4].Operand==impl,"original callers retain one second refresh");
                    }
                    else
                    {
                        Check((old.DeclaringType.Name.StartsWith("<CaptureSlice>") && old.Name=="MoveNext") ||
                            (old.DeclaringType.Name=="NetworkWorld" && old.Name=="Render"),"adapter scope "+old.FullName);
                        CheckAdapter(old,updated);
                    }
                }
                foreach(var m in methods.Values)
                {
                    Check(m.DeclaringType.Name=="MovieTraffic" || m.Name=="ActiveTrafficMovie" || m.Name=="ShouldSendForCapture","new method "+m);
                    Check(Body(m)==Body(output[m.FullName]),"final helper not retained");
                    foreach(var call in m.Body.Instructions.Select(i=>i.Operand).OfType<MethodReference>())
                        Check(call.Resolve()!=null,"unresolved "+call);
                }
            }
        }
        Check(changes==3,"expected three changed methods");
        Console.WriteLine("PASS movie sync IL: "+checks+" checks. Original scheduler wrapper, actor loop and replica interpolation only.");
    }
}
