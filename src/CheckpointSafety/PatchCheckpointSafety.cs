using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// A failed command can leave the authoritative world partially changed. Never
// capture that world; a snapshot already captured before failure may still commit.
public static class PatchCheckpointSafety
{
    static MethodDefinition M(TypeDefinition t, string n) { return t.Methods.Single(m => m.Name == n); }
    static FieldDefinition F(TypeDefinition t, string n) { return t.Fields.Single(f => f.Name == n); }
    static void Prefix(MethodDefinition m, params Instruction[] code)
    { var first=m.Body.Instructions[0]; foreach(var i in code) m.Body.GetILProcessor().InsertBefore(first,i); }
    public static void Main(string[] args)
    {
        try { Run(args); } catch(Exception e) { Console.WriteLine(e); Environment.ExitCode=1; }
    }
    static void Run(string[] args)
    {
        var resolver=new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        foreach(var p in args.Skip(2)) resolver.AddSearchDirectory(p);
        using(var a=AssemblyDefinition.ReadAssembly(args[0],new ReaderParameters{AssemblyResolver=resolver})) {
            var module=a.MainModule; var session=module.Types.Single(t=>t.Name=="NetworkSession");
            var ready=new MethodDefinition("CheckpointWorldReady",MethodAttributes.Assembly|MethodAttributes.HideBySig,module.TypeSystem.Boolean);
            session.Methods.Add(ready); var b=ready.Body.Instructions; var no=Instruction.Create(OpCodes.Ldc_I4_0);
            b.Add(Instruction.Create(OpCodes.Ldarg_0)); b.Add(Instruction.Create(OpCodes.Call,M(session,"get_Running"))); b.Add(Instruction.Create(OpCodes.Brfalse,no));
            b.Add(Instruction.Create(OpCodes.Ldarg_0)); b.Add(Instruction.Create(OpCodes.Call,M(session,"get_Failed"))); b.Add(Instruction.Create(OpCodes.Brtrue,no));
            b.Add(Instruction.Create(OpCodes.Ldarg_0)); b.Add(Instruction.Create(OpCodes.Ldfld,F(session,"pendingFailure"))); b.Add(Instruction.Create(OpCodes.Brtrue,no));
            b.Add(Instruction.Create(OpCodes.Ldarg_0)); b.Add(Instruction.Create(OpCodes.Ldfld,F(session,"bridge"))); b.Add(Instruction.Create(OpCodes.Ldnull)); b.Add(Instruction.Create(OpCodes.Cgt_Un)); b.Add(Instruction.Create(OpCodes.Ret));
            b.Add(no); b.Add(Instruction.Create(OpCodes.Ret));

            var cancel=new MethodDefinition("CancelUnsafeCheckpoint",MethodAttributes.Private|MethodAttributes.HideBySig,module.TypeSystem.Void);
            session.Methods.Add(cancel); b=cancel.Body.Instructions; var end=Instruction.Create(OpCodes.Ret);
            b.Add(Instruction.Create(OpCodes.Ldarg_0)); b.Add(Instruction.Create(OpCodes.Ldfld,F(session,"requestedCheckpoint"))); b.Add(Instruction.Create(OpCodes.Brfalse,end));
            b.Add(Instruction.Create(OpCodes.Ldarg_0)); b.Add(Instruction.Create(OpCodes.Ldnull)); b.Add(Instruction.Create(OpCodes.Stfld,F(session,"requestedCheckpoint")));
            b.Add(Instruction.Create(OpCodes.Ldarg_0)); b.Add(Instruction.Create(OpCodes.Ldstr,"已取消保存：会话已停止或世界尚未准备好。请载入此前的正常存档。"));
            b.Add(Instruction.Create(OpCodes.Call,M(session,"set_CheckpointStatus"))); b.Add(end);

            var request=M(session,"RequestCheckpoint"); var first=request.Body.Instructions[0];
            Prefix(request,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(session,"host")),Instruction.Create(OpCodes.Brfalse,first),
                Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,ready),Instruction.Create(OpCodes.Brtrue,first),
                Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,cancel),
                Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldstr,"当前会话已停止或世界尚未准备好，无法保存。请载入此前的正常存档。"),
                Instruction.Create(OpCodes.Call,M(session,"Notify")),Instruction.Create(OpCodes.Ret));
            var capture=M(session,"CaptureCheckpointAtBoundary"); first=capture.Body.Instructions[0];
            Prefix(capture,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,ready),Instruction.Create(OpCodes.Brtrue,first),
                Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,cancel),Instruction.Create(OpCodes.Ret));
            Prefix(M(session,"Fail"),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,cancel));

            // Keep the load/recovery controls available after failure, but disable
            // only the save button. Restore GUI.enabled before drawing anything else.
            var plugin=module.Types.Single(t=>t.Name=="Plugin"); var card=M(plugin,"DrawSessionCard");
            var code=card.Body.Instructions; var label=code.Single(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="保存进度");
            var button=code.Skip(code.IndexOf(label)).First(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="Button");
            var native=(MethodReference)button.Operand;
            if(native.Parameters.Count!=2 || native.Parameters[0].ParameterType.FullName!="System.String") throw new InvalidOperationException("Save button shape changed");
            var getEnabled=code.Select(i=>i.Operand).OfType<MethodReference>().First(m=>m.DeclaringType.Name=="GUI" && m.Name=="get_enabled");
            var setEnabled=code.Select(i=>i.Operand).OfType<MethodReference>().First(m=>m.DeclaringType.Name=="GUI" && m.Name=="set_enabled");
            var wrapper=new MethodDefinition("CheckpointSaveButton",MethodAttributes.Private|MethodAttributes.Static|MethodAttributes.HideBySig,module.TypeSystem.Boolean);
            wrapper.Parameters.Add(new ParameterDefinition(module.TypeSystem.String)); wrapper.Parameters.Add(new ParameterDefinition(native.Parameters[1].ParameterType)); wrapper.Parameters.Add(new ParameterDefinition(session));
            plugin.Methods.Add(wrapper); wrapper.Body.InitLocals=true; var old=new VariableDefinition(module.TypeSystem.Boolean); var result=new VariableDefinition(module.TypeSystem.Boolean); wrapper.Body.Variables.Add(old); wrapper.Body.Variables.Add(result);
            b=wrapper.Body.Instructions;
            b.Add(Instruction.Create(OpCodes.Call,getEnabled)); b.Add(Instruction.Create(OpCodes.Stloc,old));
            b.Add(Instruction.Create(OpCodes.Ldloc,old)); b.Add(Instruction.Create(OpCodes.Ldarg_2)); b.Add(Instruction.Create(OpCodes.Call,ready)); b.Add(Instruction.Create(OpCodes.And)); b.Add(Instruction.Create(OpCodes.Call,setEnabled));
            var start=Instruction.Create(OpCodes.Ldarg_0); b.Add(start); b.Add(Instruction.Create(OpCodes.Ldarg_1)); b.Add(Instruction.Create(OpCodes.Call,native)); b.Add(Instruction.Create(OpCodes.Stloc,result));
            var done=Instruction.Create(OpCodes.Ldloc,result); b.Add(Instruction.Create(OpCodes.Leave,done));
            var cleanup=Instruction.Create(OpCodes.Ldloc,old); b.Add(cleanup); b.Add(Instruction.Create(OpCodes.Call,setEnabled)); b.Add(Instruction.Create(OpCodes.Endfinally)); b.Add(done); b.Add(Instruction.Create(OpCodes.Ret));
            wrapper.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally){TryStart=start,TryEnd=cleanup,HandlerStart=cleanup,HandlerEnd=done});
            var il=card.Body.GetILProcessor(); il.InsertBefore(button,Instruction.Create(OpCodes.Ldarg_0)); il.InsertBefore(button,Instruction.Create(OpCodes.Ldfld,F(plugin,"networkSession"))); button.Operand=wrapper;
            foreach(var m in new[]{request,capture,M(session,"Fail"),card,ready,cancel,wrapper}) {
                // Existing short branches may span the inserted guard/UI arguments.
                foreach(var i in m.Body.Instructions) {
                    if(i.OpCode.OperandType!=OperandType.ShortInlineBrTarget) continue;
                    var name=i.OpCode.Name.Substring(0,i.OpCode.Name.Length-2);
                    i.OpCode=(OpCode)typeof(OpCodes).GetFields().Single(f=>f.FieldType==typeof(OpCode) && ((OpCode)f.GetValue(null)).Name==name).GetValue(null);
                }
                m.Body.MaxStackSize=Math.Max(16,m.Body.MaxStackSize);
            }
            Directory.CreateDirectory(args[1]); module.Mvid=Guid.NewGuid(); a.Write(Path.Combine(args[1],Path.GetFileName(args[0])));
            Console.WriteLine("Checkpoint safety: failed/pending-failure capture blocked; queued request cancelled; existing snapshot write retained; recovery controls preserved.");
        }
    }
}
