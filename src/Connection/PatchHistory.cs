using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;
public static partial class PatchAdapter
{
    static MethodDefinition H(string name) { return types["DnoCoop.Runtime.ConnectionHistory"].Methods.Single(m=>m.Name==name); }
    static void Prefix(MethodDefinition m, params Instruction[] code) { var il=m.Body.GetILProcessor(); var first=m.Body.Instructions[0]; foreach(var i in code) il.InsertBefore(first,i); LongBranches(m); }
    public static void Main(string[] args)
    {
        try { RunHistory(args); } catch(Exception ex) { Console.WriteLine(ex); Environment.ExitCode=1; }
    }
    static void RunHistory(string[] args)
    {
        // Input is the preceding stage of the unified build; upstream hashes are locked centrally.
        var resolver=new DefaultAssemblyResolver(); foreach(var path in args.Skip(3)) resolver.AddSearchDirectory(path);
        var assembly=AssemblyDefinition.ReadAssembly(args[0],new ReaderParameters {AssemblyResolver=resolver}); target=assembly.MainModule;
        var helper=AssemblyDefinition.ReadAssembly(args[1]); Merge(helper.MainModule.Types.Single(t=>t.Name=="ConnectionHistory"));
        var plugin=target.Types.Single(t=>t.Name=="Plugin");
        var bepinex=resolver.Resolve(target.AssemblyReferences.Single(r=>r.Name=="BepInEx"));
        var config=target.ImportReference(bepinex.MainModule.Types.Single(t=>t.FullName=="BepInEx.Paths").Methods.Single(m=>m.Name=="get_ConfigPath"));
        var restore=new MethodDefinition("RestoreManualJoinHistory",MethodAttributes.Private|MethodAttributes.HideBySig,target.TypeSystem.Void);
        var save=new MethodDefinition("SaveManualJoinHistory",MethodAttributes.Private|MethodAttributes.HideBySig,target.TypeSystem.Void);
        plugin.Methods.Add(restore); plugin.Methods.Add(save);
        foreach(var method in new[]{restore,save}) {
            var il=method.Body.GetILProcessor(); var end=Instruction.Create(OpCodes.Ret);
            if(method==restore) {
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld,plugin.Fields.Single(f=>f.Name=="lobby")); il.Emit(OpCodes.Brtrue,end);
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld,plugin.Fields.Single(f=>f.Name=="interactiveActive")); il.Emit(OpCodes.Brtrue,end);
            }
            il.Emit(OpCodes.Call,config);
            foreach(string name in new[]{"lobbyAddress","lobbyPort","lobbyToken"}) { il.Emit(OpCodes.Ldarg_0); il.Emit(method==restore ? OpCodes.Ldflda : OpCodes.Ldfld,plugin.Fields.Single(f=>f.Name==name)); }
            il.Emit(OpCodes.Call,H(method==restore?"Restore":"Save")); il.Append(end); method.Body.MaxStackSize=8;
        }
        Prefix(plugin.Methods.Single(m=>m.Name=="Awake"),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,restore));
        Prefix(plugin.Methods.Single(m=>m.Name=="JoinManually"),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,save));
        var reset=plugin.Methods.Single(m=>m.Name=="ResetLobby");
        var ret=reset.Body.Instructions.Last(i=>i.OpCode==OpCodes.Ret); ret.OpCode=OpCodes.Ldarg_0;
        var ri=reset.Body.GetILProcessor(); var call=Instruction.Create(OpCodes.Call,restore); ri.InsertAfter(ret,call); ri.InsertAfter(call,Instruction.Create(OpCodes.Ret)); LongBranches(reset);
        var tab=plugin.NestedTypes.SelectMany(t=>t.Methods).Single(m=>m.HasBody && m.Body.Instructions.Any(i=>i.OpCode==OpCodes.Stfld && ((FieldReference)i.Operand).Name=="nativeEntryTab" && i.Previous.OpCode==OpCodes.Ldc_I4_2));
        var outer=tab.DeclaringType.Fields.Single(f=>f.FieldType.FullName==plugin.FullName);
        Prefix(tab,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,outer),Instruction.Create(OpCodes.Call,restore));
        var ui=plugin.Methods.Single(m=>m.Name=="DrawNativeLobby");
        var start=ui.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="房主 IPv4 地址");
        var inputs=ui.Body.Instructions.SkipWhile(i=>i!=start).Where(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="Input").Take(3).ToArray();
        if(inputs.Length!=3) throw new Exception("Manual input shape");
        var actionCtor=target.ImportReference(typeof(Action).GetConstructor(new[]{typeof(object),typeof(IntPtr)}));
        var uiIl=ui.Body.GetILProcessor();
        foreach(var input in inputs) {
            var empty=input.Previous; if(empty.OpCode!=OpCodes.Ldnull) throw new Exception("Input finish callback already exists");
            empty.OpCode=OpCodes.Ldarg_0; var fn=Instruction.Create(OpCodes.Ldftn,save); uiIl.InsertAfter(empty,fn); uiIl.InsertAfter(fn,Instruction.Create(OpCodes.Newobj,actionCtor));
        }
        LongBranches(ui);
        foreach(var r in target.AssemblyReferences.Where(r=>r.Name==helper.Name.Name).ToArray()) target.AssemblyReferences.Remove(r);
        foreach(var type in types.Values) foreach(var m in type.Methods) if(m.HasBody) LongBranches(m);
        target.Mvid=Guid.NewGuid(); assembly.Write(args[2]); Console.WriteLine("Memory hooks: startup, manual tab, leave lobby, finish-edit and manual join; handshake unchanged.");
    }
}
