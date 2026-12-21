using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
class TestCheckpointSafety
{
    static int checks;
    const BindingFlags B=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static void Check(bool value,string why){if(!value)throw new Exception(why);checks++;}
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{foreach(var dir in args){var path=Path.Combine(dir,new AssemblyName(e.Name).Name+".dll");if(File.Exists(path))return Assembly.LoadFrom(path);}return null;};
        try {
            var runtime=Assembly.LoadFrom(Path.Combine(args[0],"DnoCoop.Runtime.dll"));
            var adapter=Assembly.LoadFrom(Path.Combine(args[0],"DnoCoop.GameAdapter.dll"));
            var type=runtime.GetType("DnoCoop.Runtime.NetworkSession",true);
            var session=FormatterServices.GetUninitializedObject(type);
            var world=FormatterServices.GetUninitializedObject(adapter.GetType("DnoCoop.GameAdapter.NetworkWorld",true));
            var ready=type.GetMethod("CheckpointWorldReady",B); var cancel=type.GetMethod("CancelUnsafeCheckpoint",B);
            for(int mask=0;mask<16;mask++) {
                bool running=(mask&1)!=0, failed=(mask&2)!=0,pending=(mask&4)!=0,bridge=(mask&8)!=0;
                type.GetField("<Running>k__BackingField",B).SetValue(session,running);
                type.GetField("<Failed>k__BackingField",B).SetValue(session,failed);
                type.GetField("pendingFailure",B).SetValue(session,pending?"receive validation failed":null);
                type.GetField("bridge",B).SetValue(session,bridge?world:null);
                Check((bool)ready.Invoke(session,null)==(running&&!failed&&!pending&&bridge),"world save readiness "+mask);
            }
            var queued=type.GetField("requestedCheckpoint",B); var status=type.GetProperty("CheckpointStatus",B);
            queued.SetValue(session,"must not capture after failed command");
            var write=type.GetField("checkpointWrite",B);
            // Actual field Task<CheckpointEntry>: an unstarted task proves cancellation
            // neither drops nor cancels the snapshot captured before the failure.
            var task=FormatterServices.GetUninitializedObject(write.FieldType); write.SetValue(session,task);
            cancel.Invoke(session,null);
            Check(queued.GetValue(session)==null,"queued unsafe capture cancelled");
            Check(((string)status.GetValue(session,null)).Contains("已取消保存"),"cancelled request has status");
            Check(Object.ReferenceEquals(write.GetValue(session),task),"already captured write retained");
            status.SetValue(session,"previous good snapshot is still writing",null); cancel.Invoke(session,null);
            Check((string)status.GetValue(session,null)=="previous good snapshot is still writing","no queued request preserves status");
            int jit=0,unity=0;
            foreach(var name in new[]{"CheckpointWorldReady","CancelUnsafeCheckpoint","RequestCheckpoint","CaptureCheckpointAtBoundary","Fail"})
                Prepare(type.GetMethod(name,B),ref jit,ref unity);
            var plugin=runtime.GetType("DnoCoop.Runtime.Plugin",true);
            foreach(var name in new[]{"CheckpointSaveButton","DrawSessionCard"}) Prepare(plugin.GetMethod(name,B),ref jit,ref unity);
            Console.WriteLine("PASS "+checks+" checkpoint safety assertions: complete readiness matrix, queued cancellation, captured snapshot retention; "+jit+" JIT, "+unity+" require Unity runtime.");
        } catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
    }
    static void Prepare(MethodInfo method,ref int jit,ref int unity)
    {
        try{RuntimeHelpers.PrepareMethod(method.MethodHandle);jit++;}
        catch(System.Security.SecurityException e){if(!e.Message.Contains("ECall"))throw;unity++;}
    }
}
