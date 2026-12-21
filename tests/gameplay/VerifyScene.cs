using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;
class VerifyConfig {
    static IEnumerable<TypeDefinition> Types(TypeDefinition t){yield return t;foreach(var n in t.NestedTypes)foreach(var x in Types(n))yield return x;}
    static string Body(MethodDefinition m){
        if(!m.HasBody)return "";var list=m.Body.Instructions;
        return String.Join("\n",list.Select(i=>{
            string op=i.OpCode.Name;if(i.OpCode.OperandType==OperandType.ShortInlineBrTarget)op=op.Substring(0,op.Length-2);
            string arg=i.Operand==null?"":i.Operand.ToString();
            if(i.Operand is Instruction)arg=list.IndexOf((Instruction)i.Operand).ToString();
            if(i.Operand is Instruction[])arg=String.Join(",",((Instruction[])i.Operand).Select(x=>list.IndexOf(x)));
            return op+" "+arg;
        }));
    }
    static void Main(string[] args){try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run(string[] args){
        var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(args[1]);foreach(var d in args.Skip(2))resolver.AddSearchDirectory(d);
        var rp=new ReaderParameters{AssemblyResolver=resolver};int all=0,diffs=0,refs=0;
        var allowed=new HashSet<string>{"Protocol.Encode","Protocol.Decode","PacketChannels.IsWorldReplication","NetworkSession.Boundary","NetworkWorld..ctor","NetworkWorld.CreateCatalog","NetworkWorld.ApplyCatalog","NetworkWorld.CapturePickableBaseline","NetworkWorld.CaptureSlice","NetworkWorld.Apply","NetworkWorld.FinishPickableBaseline","NetworkWorld.Dispose","UnitCommandAdapter.PrepareFormation","LocalWorkRadiusPresentation..ctor","LocalWorkRadiusPresentation.Draw","LocalConstructionPreview.TryWorkRadius","ConstructionCommandAdapter.Commit"};
        allowed.Add("NetworkWorld.Render");
        allowed.Add("HealingEffects..ctor");
        foreach(var name in new[]{"Core","Transport","Runtime","GameAdapter"}){
            var before=AssemblyDefinition.ReadAssembly(Path.Combine(args[0],"DnoCoop."+name+".dll"),rp);
            var after=AssemblyDefinition.ReadAssembly(Path.Combine(args[1],"DnoCoop."+name+".dll"),rp);
            if(name=="GameAdapter"){
                var commit=after.MainModule.Types.Single(t=>t.Name=="ConstructionCommandAdapter").Methods.Single(m=>m.Name=="Commit");
                var returns=commit.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray();
                if(returns.Length==0||returns.Any(i=>!(i.Previous.Operand is MethodReference)||((MethodReference)i.Previous.Operand).FullName.IndexOf("SceneWorld::CleanupConstruction(",StringComparison.Ordinal)<0))throw new Exception("Construction return bypasses cleanup guard");
                var callers=after.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods).Where(m=>m.HasBody&&m.Body.Instructions.Any(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).Name=="CleanupConstruction")).ToArray();
                if(callers.Length!=1||callers[0]!=commit)throw new Exception("Cleanup must only run on the authoritative commit path");
                var resource=after.MainModule.Resources.OfType<EmbeddedResource>().Single(r=>r.Name=="DnoCoop.GameAdapter.engine-systems.txt");
                string policy=System.Text.Encoding.UTF8.GetString(resource.GetResourceData());
                if(policy.Contains("Systems.TreeCleanupSystem")||policy.Contains("Systems.DeadProcessor")||policy.Contains("Systems.FairyCheatSystem"))throw new Exception("Replica native cleanup/death/fairy simulation enabled");
                Func<string,string,string> body=(owner,method)=>Body(after.MainModule.Types.Single(t=>t.Name==owner).Methods.Single(m=>m.Name==method));
                string effects=body("HealingEffects",".ctor");
                if(!effects.Contains("SceneWorld::RegisterFairyEffects(")||effects.IndexOf("SceneWorld::RegisterFairyEffects(",StringComparison.Ordinal)>=effects.IndexOf("Enumerable::OrderBy",StringComparison.Ordinal)||
                    !body("NetworkWorld","Render").Contains("SceneWorld::RenderFairy(")||!body("SceneWorld","Scan").Contains("SceneWorld::ScanFairy(")||
                    !body("SceneWorld","Apply").Contains("SceneWorld::ApplyFairy(")||!body("SceneWorld","FinishBaseline").Contains("Ledger::HasFairyState(")||
                    !body("SceneWorld","Dispose").Contains("SceneWorld::DisposeFairy("))throw new Exception("Fairy scene lifecycle hooks missing");
                string fairy=String.Join("\n",after.MainModule.Types.Single(t=>t.Name=="SceneWorld").Methods.Where(m=>m.Name.Contains("Fairy")).Select(Body));
                foreach(string forbidden in new[]{"FairyCheatSystem","PickableResource","AgentTarget","FairyDataSingleton","DeadProcessor","FogOfWarCalculationSystem"})
                    if(fairy.Contains(forbidden))throw new Exception("Fairy visual touched simulation: "+forbidden);
                foreach(string required in new[]{"::spawnEffect","::magicEffect","::despawnEffect","::FairyPerk","ReplicaPresentation::ApplyAnimation(","::HasComponent<Components.Fairy>","::GetComponentData<Components.MmAnimationPropertyLoop>"})
                    if(!fairy.Contains(required))throw new Exception("Fairy bridge missing: "+required);
                Console.WriteLine("PASS fairy host capture, required baseline, replica render/dispose and three original effect recipes, no fairy simulation or drops");
                Console.WriteLine("PASS construction cleanup covers every return, only Commit calls it, native replica simulation remains disabled");
            }
            foreach(var reference in after.MainModule.GetTypeReferences())if(reference.Scope.Name=="SceneWorld"||reference.Scope.Name=="SceneSync")throw new Exception("External helper leaked: "+reference.FullName);
            var methods=after.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName);
            var changed=new HashSet<string>();
            foreach(var m in before.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods)){
                all++;if(!methods.ContainsKey(m.FullName))throw new Exception("Method lost "+m.FullName);
                if(Body(m)!=Body(methods[m.FullName])){string label=m.DeclaringType.Name+"."+m.Name;if(!allowed.Remove(label))throw new Exception("Unexpected change "+label);diffs++;changed.Add(m.FullName);Console.WriteLine("CHANGED "+label);}
                else methods.Remove(m.FullName);
            }
            foreach(var m in after.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods).Where(m=>m.HasBody)){
                var instructions=new HashSet<Instruction>(m.Body.Instructions);
                foreach(var i in instructions){
                    if(i.Operand is Instruction && !instructions.Contains((Instruction)i.Operand))throw new Exception("Bad branch "+m.FullName);
                    if(i.Operand is Instruction[] && ((Instruction[])i.Operand).Any(x=>!instructions.Contains(x)))throw new Exception("Bad switch "+m.FullName);
                    if(!methods.ContainsKey(m.FullName))continue;
                    var mr=i.Operand as MethodReference;var fr=i.Operand as FieldReference;
                    if(mr!=null){if(mr.Resolve()==null)throw new Exception("Unresolved "+mr);refs++;}
                    if(fr!=null){if(fr.Resolve()==null)throw new Exception("Unresolved "+fr);refs++;}
                }
                foreach(var eh in m.Body.ExceptionHandlers)if(!instructions.Contains(eh.TryStart)||!instructions.Contains(eh.HandlerStart))throw new Exception("Bad exception block");
            }
        }
        if(allowed.Count>0)throw new Exception("Missing changes "+String.Join(",",allowed));
        Console.WriteLine("PASS "+all+" existing methods compared; "+diffs+" intended changes; "+refs+" references resolved; all branch targets valid.");
    }
}
