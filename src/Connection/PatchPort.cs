using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static class PatchPort
{
    const string Expected = "575F6899338C7EDD83FF6218A7E262B1473037FF00F283BA5C0BFAB4F2DE5C27";
    static IEnumerable<TypeDefinition> Types(TypeDefinition t) { yield return t; foreach(var n in t.NestedTypes) foreach(var c in Types(n)) yield return c; }
    static string Body(MethodDefinition m) { return m.HasBody ? String.Join("\n",m.Body.Instructions.Select(i => i.ToString())) : ""; }
    static void LongBranches(MethodDefinition m)
    {
        var longCodes = typeof(OpCodes).GetFields().Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)).Where(o => o.OperandType == OperandType.InlineBrTarget).ToDictionary(o => o.Name);
        foreach(var i in m.Body.Instructions) if(i.OpCode.OperandType == OperandType.ShortInlineBrTarget) i.OpCode = longCodes[i.OpCode.Name.Substring(0,i.OpCode.Name.Length-2)];
    }
    public static void Main(string[] args)
    {
        try { Run(args); } catch(Exception ex) { Console.WriteLine(ex); Environment.ExitCode = 1; }
    }
    static void Run(string[] args)
    {
        using(var sha=SHA256.Create()) if(BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(args[0]))).Replace("-","") != Expected) throw new Exception("Unsupported runtime input");
        var resolver=new DefaultAssemblyResolver(); foreach(var path in args.Skip(2)) resolver.AddSearchDirectory(path);
        var rp=new ReaderParameters {AssemblyResolver=resolver};
        var assembly=AssemblyDefinition.ReadAssembly(args[0],rp);
        var module=assembly.MainModule;
        var plugin=module.Types.Single(t=>t.FullName=="DnoCoop.Runtime.Plugin");
        var port=plugin.Fields.Single(f=>f.Name=="lobbyPort");
        var ui=plugin.Methods.Single(m=>m.Name=="DrawNativeLobby");
        var label=ui.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="房主 IPv4 地址");
        var input=ui.Body.Instructions.SkipWhile(i=>i!=label).First(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="Input");
        var delegateConstructor=ui.Body.Instructions.SkipWhile(i=>i!=label).TakeWhile(i=>i!=input).Single(i=>i.OpCode==OpCodes.Newobj).Operand as MethodReference;
        var setter=new MethodDefinition("SetManualJoinPort",MethodAttributes.Private|MethodAttributes.HideBySig,module.TypeSystem.Void);
        setter.Parameters.Add(new ParameterDefinition("value",ParameterAttributes.None,module.TypeSystem.String)); plugin.Methods.Add(setter);
        var si=setter.Body.GetILProcessor(); si.Emit(OpCodes.Ldarg_0); si.Emit(OpCodes.Ldarg_1); si.Emit(OpCodes.Stfld,port); si.Emit(OpCodes.Ret);
        var extra=new[] {
            Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldstr,"UDP 端口（1–65535）"),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld,port), Instruction.Create(OpCodes.Ldc_I4_5),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldftn,setter), Instruction.Create(OpCodes.Newobj,delegateConstructor),
            Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Callvirt,(MethodReference)input.Operand)
        };
        var il=ui.Body.GetILProcessor(); var previous=input;
        foreach(var i in extra) { il.InsertAfter(previous,i); previous=i; }
        ui.Body.MaxStackSize=Math.Max(8,ui.Body.MaxStackSize); LongBranches(ui);
        var join=plugin.Methods.Single(m=>m.Name=="JoinManually");
        var reset=join.Body.Instructions.Single(i=>i.OpCode==OpCodes.Stfld && ((FieldReference)i.Operand).Name=="lobbyPort");
        if(reset.Previous.OpCode!=OpCodes.Ldstr || (string)reset.Previous.Operand!="27180" || reset.Previous.Previous.OpCode!=OpCodes.Ldarg_0) throw new Exception("Unexpected reset IL");
        foreach(var i in new[]{reset.Previous.Previous,reset.Previous,reset}) { i.OpCode=OpCodes.Nop; i.Operand=null; }
        module.Mvid=Guid.NewGuid(); assembly.Write(args[1]);

        // Compare the written result, not just the in-memory edits.
        var before=AssemblyDefinition.ReadAssembly(args[0],rp); var after=AssemblyDefinition.ReadAssembly(args[1],rp);
        var newMethods=after.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName);
        int compared=0,changed=0;
        foreach(var old in before.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods)) {
            compared++; MethodDefinition result;
            if(!newMethods.TryGetValue(old.FullName,out result)) throw new Exception("Missing method "+old.FullName);
            if(Body(old)!=Body(result)) {
                if(old.DeclaringType.FullName!="DnoCoop.Runtime.Plugin" || (old.Name!="DrawNativeLobby" && old.Name!="JoinManually")) throw new Exception("Unexpected change "+old.FullName);
                changed++; Console.WriteLine("CHANGED "+old.FullName);
            }
        }
        if(changed!=2 || newMethods.Count!=compared+1) throw new Exception("Unexpected method count");
        var p=after.MainModule.Types.Single(t=>t.Name=="Plugin");
        foreach(var method in p.Methods.Where(m=>m.Name=="DrawNativeLobby" || m.Name=="JoinManually" || m.Name=="SetManualJoinPort")) {
            var instructions=new HashSet<Instruction>(method.Body.Instructions);
            foreach(var i in instructions) {
                if(i.Operand is Instruction && !instructions.Contains((Instruction)i.Operand)) throw new Exception("Invalid branch");
                if(i.Operand is Instruction[] && ((Instruction[])i.Operand).Any(x=>!instructions.Contains(x))) throw new Exception("Invalid switch");
            }
        }
        if(p.Methods.Single(m=>m.Name=="JoinManually").Body.Instructions.Any(i=>i.OpCode==OpCodes.Stfld && ((FieldReference)i.Operand).Name=="lobbyPort")) throw new Exception("Port still overwritten");
        Console.WriteLine("PASS: "+compared+" existing methods compared; only manual-join UI and reset changed, one callback added.");
        Console.WriteLine("PASS: StartLobby port validation, internet-room allocation, LAN discovery and original default port are unchanged.");
        Console.WriteLine("PASS: branch targets valid; port field uses existing Input control, five characters, existing lobbyPort storage.");
    }
}
