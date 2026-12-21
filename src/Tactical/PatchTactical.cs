using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(ModuleDefinition m,string name){return m.Types.Single(t=>t.Name==name);}
    static MethodDefinition M(TypeDefinition t,string name){return t.Methods.Single(m=>m.Name==name);}
    static FieldDefinition F(TypeDefinition t,string name){return t.Fields.Single(f=>f.Name==name);}
    static void Before(MethodDefinition m,params Instruction[] list){var p=m.Body.Instructions[0];foreach(var i in list)m.Body.GetILProcessor().InsertBefore(p,i);}
    static void Main(string[] args){try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run(string[] args)
    {
        var resolver=new DefaultAssemblyResolver();foreach(var path in args.Skip(3))resolver.AddSearchDirectory(path);
        var rp=new ReaderParameters{AssemblyResolver=resolver};var assembly=AssemblyDefinition.ReadAssembly(args[1],rp);target=assembly.MainModule;
        var helper=AssemblyDefinition.ReadAssembly(args[2],rp);Directory.CreateDirectory(args[3]);
        if(args[0]=="adapter") {
            Merge(T(helper.MainModule,"TacticalPresentation"));var view=types["DnoCoop.GameAdapter.TacticalPresentation"];var world=T(target,"NetworkWorld");
            Before(M(world,"DrawLocalConstruction"),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(world,"world")),
                Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(world,"commands")),Instruction.Create(OpCodes.Ldnull),Instruction.Create(OpCodes.Ceq),Instruction.Create(OpCodes.Call,M(view,"Draw")));
            Before(M(world,"Dispose"),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(world,"world")),Instruction.Create(OpCodes.Call,M(view,"Release")));
            Merge(T(helper.MainModule,"CrewBuffer"));var crew=types["DnoCoop.GameAdapter.CrewBuffer"];var observe=M(T(target,"EntityReplacements"),"Observe");
            var box=observe.Body.Instructions.Single(i=>i.OpCode==OpCodes.Box && ((TypeReference)i.Operand).Name=="DynamicBuffer`1");box.OpCode=OpCodes.Nop;box.Operand=null;
            var select=observe.Body.Instructions.Single(i=>i.Operand is GenericInstanceMethod && ((GenericInstanceMethod)i.Operand).Name=="Select" && ((GenericInstanceMethod)i.Operand).GenericArguments[0].Name=="GhostCitizenReference");
            select.Operand=M(crew,"Select");
        } else {
            Merge(T(helper.MainModule,"PingWire"));Merge(T(helper.MainModule,"TacticalSession"));var helperType=types["DnoCoop.Runtime.TacticalSession"];var session=T(target,"NetworkSession");
            Before(M(session,"Boundary"),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Call,M(helperType,"Frame")));
            Before(M(session,"CaptureInput"),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,M(helperType,"Input")));
            Before(M(session,"Dispose"),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,M(helperType,"Release")));
            var plugin=T(target,"Plugin");
            Before(M(plugin,"WaveGameStatePostfix"),Instruction.Create(OpCodes.Ldsfld,F(plugin,"Instance")),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,M(helperType,"UnitActions")));
            var receive=AllTypes(session).SelectMany(t=>t.Methods).Single(m=>m.HasBody && m.Parameters.Count==2 && m.Parameters[1].ParameterType.FullName=="System.Byte[]" &&
                m.Body.Instructions.Any(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name=="Protocol" && ((MethodReference)i.Operand).Name=="Decode"));
            var owner=receive.DeclaringType.Fields.Single(f=>f.FieldType.FullName==session.FullName);var start=receive.Body.Instructions[0];
            Before(receive,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,owner),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Ldarg_2),
                Instruction.Create(OpCodes.Call,M(helperType,"Receive")),Instruction.Create(OpCodes.Brfalse,start),Instruction.Create(OpCodes.Ret));
            Console.WriteLine("Ping receive hook: "+receive.FullName);
        }
        foreach(var t in target.Types.SelectMany(AllTypes))foreach(var m in t.Methods)if(m.HasBody){LongBranches(m);m.Body.MaxStackSize=Math.Max(16,m.Body.MaxStackSize);}
        target.Mvid=Guid.NewGuid();assembly.Write(Path.Combine(args[3],Path.GetFileName(args[1])));Console.WriteLine("Tactical updated: "+assembly.Name.Name);
    }
}
