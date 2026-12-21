using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;
class VerifyTactical
{
    static IEnumerable<TypeDefinition> Types(TypeDefinition t){yield return t;foreach(var n in t.NestedTypes)foreach(var x in Types(n))yield return x;}
    static string Body(MethodDefinition m){if(!m.HasBody)return "";var list=m.Body.Instructions;return String.Join("\n",list.Select(i=>{string op=i.OpCode.Name;if(i.OpCode.OperandType==OperandType.ShortInlineBrTarget)op=op.Substring(0,op.Length-2);object arg=i.Operand;if(arg is Instruction)arg=list.IndexOf((Instruction)arg);if(arg is Instruction[])arg=String.Join(",",((Instruction[])arg).Select(x=>list.IndexOf(x)));return op+" "+arg;}));}
    static void Check(bool b,string s){if(!b)throw new Exception(s);}
    static bool Calls(MethodDefinition m,string type,string name){return m.HasBody&&m.Body.Instructions.Any(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).DeclaringType.Name==type&&((MethodReference)i.Operand).Name==name);}
    static void Main(string[] args){try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run(string[] args)
    {
        var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(args[1]);foreach(var dir in args.Skip(2))resolver.AddSearchDirectory(dir);resolver.AddSearchDirectory(args[0]);
        var rp=new ReaderParameters{AssemblyResolver=resolver};int changed=0,refs=0;
        var allowed=new HashSet<string>{"EntityReplacements.Observe","NetworkWorld.DrawLocalConstruction","NetworkWorld.Dispose","NetworkSession.Boundary","NetworkSession.CaptureInput","NetworkSession.Dispose","Plugin.WaveGameStatePostfix","<>c__DisplayClass216_0.<.ctor>b__6"};
        foreach(var dll in new[]{"DnoCoop.GameAdapter.dll","DnoCoop.Runtime.dll"}) {
            var old=AssemblyDefinition.ReadAssembly(Path.Combine(args[0],dll),rp);var current=AssemblyDefinition.ReadAssembly(Path.Combine(args[1],dll),rp);
            var all=current.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods).ToArray();var added=new HashSet<MethodDefinition>(all);
            foreach(var method in old.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods)){
                var n=all.Single(m=>m.FullName==method.FullName);if(Body(n)==Body(method))added.Remove(n);else{string name=method.DeclaringType.Name+"."+method.Name;Check(allowed.Remove(name),"unexpected edit "+name);changed++;}
            }
            foreach(var m in added.Where(m=>m.HasBody))foreach(var i in m.Body.Instructions){
                if(i.Operand is Instruction)Check(m.Body.Instructions.Contains((Instruction)i.Operand),"branch");
                if(i.Operand is Instruction[])foreach(var p in (Instruction[])i.Operand)Check(m.Body.Instructions.Contains(p),"switch");
                var mr=i.Operand as MethodReference;var fr=i.Operand as FieldReference;if(mr!=null){Check(mr.Resolve()!=null,"method "+mr);refs++;}if(fr!=null){Check(fr.Resolve()!=null,"field "+fr);refs++;}
            }
            Check(!current.MainModule.GetTypeReferences().Any(t=>new[]{"TacticalPresentation","TacticalSession","PingWire"}.Contains(t.Scope.Name)),"external helper dependency");
            if(dll.Contains("GameAdapter")){
                var view=current.MainModule.Types.Single(t=>t.Name=="TacticalPresentation");
                Check(!view.Methods.Any(m=>Calls(m,"EntityManager","SetComponentData")||Calls(m,"EntityManager","DestroyEntity")||Calls(m,"EntityManager","AddComponentData")),"replica simulation write");
                var capture=all.Single(m=>m.DeclaringType.Name=="NetworkWorld"&&m.Name=="CaptureInput");Check(Calls(capture,"NetworkWorld","CaptureDisbandInput"),"disband capture removed");
                var observe=all.Single(m=>m.DeclaringType.Name=="EntityReplacements"&&m.Name=="Observe");Check(Calls(observe,"CrewBuffer","Select")&&!observe.Body.Instructions.Any(i=>i.OpCode==OpCodes.Box&&((TypeReference)i.Operand).Name=="DynamicBuffer`1"),"throwing crew enumeration remains");
                Check(!view.Methods.Any(m=>m.Name=="OuterRadius"||m.Name=="ConstructionGrid"||m.Name=="GridBounds"),"synthetic selection range/grid must not return");
                var policy=current.MainModule.Resources.OfType<EmbeddedResource>().Single(r=>r.Name=="DnoCoop.GameAdapter.engine-systems.txt");
                Check(System.Text.Encoding.UTF8.GetString(policy.GetResourceData()).Contains("Systems.DrawSystems.AttackRangeDrawSystem"),"original native range system must remain allowed");
            }else{
                var receive=all.Single(m=>m.DeclaringType.Name=="<>c__DisplayClass216_0"&&m.Name=="<.ctor>b__6");
                Check(Calls(receive,"TacticalSession","Receive")&&Calls(receive,"Protocol","Decode"),"wire hook/original protocol missing");
                var r=current.MainModule.Types.Single(t=>t.Name=="TacticalSession").Methods.Single(m=>m.Name=="Receive");Check(Calls(r,"UdpTransport","get_SourceSlot"),"untrusted sender identity");
            }
        }
        Check(allowed.Count==0,"missing hooks");Console.WriteLine("PASS tactical boundary: "+changed+" intended hooks; "+refs+" references resolved; replica writes blocked; original command/world channels preserved.");
    }
}
