using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
class VerifyCheckpointSafety
{
    static void Check(bool b,string s){if(!b)throw new Exception(s);}
    static MethodDefinition M(TypeDefinition t,string n){return t.Methods.Single(m=>m.Name==n);}
    static bool Call(Instruction i,string name){return i.Operand is MethodReference && ((MethodReference)i.Operand).Name==name;}
    static void Main(string[] args){try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run(string[] args)
    {
        var resolver=new DefaultAssemblyResolver();foreach(var p in args.Skip(1))resolver.AddSearchDirectory(p);resolver.AddSearchDirectory(Path.GetDirectoryName(args[0]));
        var a=AssemblyDefinition.ReadAssembly(args[0],new ReaderParameters{AssemblyResolver=resolver});
        var session=a.MainModule.Types.Single(t=>t.Name=="NetworkSession");
        foreach(var name in new[]{"RequestCheckpoint","CaptureCheckpointAtBoundary"}) {
            var code=M(session,name).Body.Instructions;
            var guard=code.First(i=>Call(i,"CheckpointWorldReady"));
            Check(code.IndexOf(guard)<8,name+" first action is safety guard");
            var jump=guard.Next; Check(jump.OpCode==OpCodes.Brtrue,"safe path continues original method");
            var original=(Instruction)jump.Operand;
            Check(code.Skip(code.IndexOf(jump)).Take(code.IndexOf(original)-code.IndexOf(jump)).Any(i=>i.OpCode==OpCodes.Ret),"unsafe path cannot reach capture");
            Check(code.Skip(code.IndexOf(jump)).Take(code.IndexOf(original)-code.IndexOf(jump)).Any(i=>Call(i,"CancelUnsafeCheckpoint")),"unsafe request cleared");
        }
        Check(Call(M(session,"Fail").Body.Instructions[1],"CancelUnsafeCheckpoint"),"failure cancels queued capture before original failure handling");
        var cancel=M(session,"CancelUnsafeCheckpoint");
        Check(!cancel.Body.Instructions.Any(i=>i.Operand is FieldReference && ((FieldReference)i.Operand).Name=="checkpointWrite"),"captured snapshot write must survive");
        var plugin=a.MainModule.Types.Single(t=>t.Name=="Plugin");var wrapper=M(plugin,"CheckpointSaveButton");var card=M(plugin,"DrawSessionCard");
        Check(card.Body.Instructions.Any(i=>Call(i,"CheckpointSaveButton"))&&card.Body.Instructions.Any(i=>Call(i,"OpenCheckpointBrowser")),"save gated while load recovery remains");
        Check(wrapper.Body.Instructions.Any(i=>Call(i,"CheckpointWorldReady"))&&wrapper.Body.ExceptionHandlers.Count==1&&wrapper.Body.ExceptionHandlers[0].HandlerType==ExceptionHandlerType.Finally,"GUI enabled restored even if drawing throws");
        int refs=0;
        foreach(var m in new[]{M(session,"CheckpointWorldReady"),cancel,M(session,"RequestCheckpoint"),M(session,"CaptureCheckpointAtBoundary"),M(session,"Fail"),wrapper,card})foreach(var i in m.Body.Instructions){
            if(i.Operand is MethodReference){Check(((MethodReference)i.Operand).Resolve()!=null,"method resolution");refs++;}
            if(i.Operand is FieldReference){Check(((FieldReference)i.Operand).Resolve()!=null,"field resolution");refs++;}
            if(i.Operand is Instruction)Check(m.Body.Instructions.Contains((Instruction)i.Operand),"branch target");
        }
        Console.WriteLine("PASS checkpoint safety IL: request/capture/failure/UI guarded; load recovery and captured writes retained; "+refs+" references resolved.");
    }
}
