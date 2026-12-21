using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using DnoCoop.Core;
using DnoCoop.GameAdapter;

class TestFairyPresentation {
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static int checks;
    static void Check(bool condition,string label){if(!condition)throw new Exception(label);checks++;}
    static SceneSync.Record Pose(float time){
        return new SceneSync.Record{Action=SceneSync.FairyPose,Id=1,Prefab=1161866222,
            X=time,Y=0,Z=-time,HostTime=time,Animation=1,Loop=1};
    }
    static SceneSync.Record Gone(){return new SceneSync.Record{Action=SceneSync.FairyGone,Id=1};}
    static void Main(string[] args){
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{
            foreach(string dir in args){
                string path=Path.Combine(dir,new AssemblyName(e.Name).Name+".dll");
                if(File.Exists(path))return Assembly.LoadFrom(path);
            }
            return null;
        };
        try{Run();Console.WriteLine("PASS "+checks+" fairy presentation assertions on merged adapter (queue, baseline, history, pause, animation); no Unity ECS execution");}
        catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(){
        var first=Pose(10);
        var still=Pose(10); still.HostTime=100;
        Check(SceneWorld.SameFairy(first,still),"clock alone should not resend an idle visitor");
        Check(!SceneWorld.SameFairy(null,Gone())&&SceneWorld.SameFairy(Gone(),Gone()),"explicit absence only once");
        Check(!SceneWorld.SameFairy(first,Gone())&&!SceneWorld.SameFairy(Gone(),first),"lifecycle edges");
        foreach(var change in new Action<SceneSync.Record>[] {
            r=>r.X++,r=>r.Y++,r=>r.Z++,r=>r.Qx++,r=>r.Qy++,r=>r.Qz++,r=>r.Qw++,
            r=>r.Prefab++,r=>r.Start++,r=>r.Animation++,r=>r.Loop=0,r=>r.Flags=4}){
            var moved=Pose(10);change(moved);
            Check(!SceneWorld.SameFairy(first,moved),"visual change suppressed");
        }
        var history=new SceneWorld.FairyHistory();
        SceneSync.Record a,b;
        history.Push(first);
        history.Sample(0,out a,out b);Check(a==first&&b==first,"baseline snaps");
        for(int i=11;i<=14;i++)history.Push(Pose(i));
        Check(history.Sample(5,out a,out b)==0&&a.X==11&&b.X==12,"four-frame cap and early clock");
        Check(history.Sample(12.25f,out a,out b)==0.25f&&a.X==12&&b.X==13,"sample by host time");
        Check(history.Sample(20,out a,out b)==1&&a==b&&a.X==14,"no extrapolation");
        var paused=Pose(14);paused.Animation=3;
        history.Push(paused);history.Sample(13,out a,out b);
        Check(a==paused&&b==paused,"same-time animation change during pause");
        history.Push(first);history.Sample(14,out a,out b);Check(a==first&&b==first,"new clock");
        history.Clear();history.Push(Pose(400));history.Sample(390,out a,out b);
        Check(a==b&&a.X==400,"no interpolation across visits");

        // Exercise the actual private coalescing queue without creating a Unity World.
        Type type=typeof(SceneWorld);
        var scene=(SceneWorld)FormatterServices.GetUninitializedObject(type);
        var order=new Queue<string>();
        var pending=new Dictionary<string,SceneSync.Record>();
        int transitions=0;
        type.GetField("order",Flags).SetValue(scene,order);
        type.GetField("pending",Flags).SetValue(scene,pending);
        type.GetField("fairyKey",Flags).SetValue(scene,"f");
        type.GetField("audit",Flags).SetValue(scene,new Action<object>(x=>transitions++));
        Action<SceneSync.Record> publish=r=>type.GetMethod("PublishFairy",Flags).Invoke(scene,new object[]{r});
        Func<SceneSync.Record> take=()=>(SceneSync.Record)type.GetMethod("Take",Flags).Invoke(scene,null);
        publish(Gone());publish(Pose(1));publish(Pose(2));
        Check(take().Action==SceneSync.FairyGone&&take().X==2,"two visits cannot share a queue slot");
        publish(Pose(3));publish(Pose(4));
        type.GetMethod("Queue",Flags).Invoke(scene,new object[]{new SceneSync.Record{Action=SceneSync.Corpse,Id=1,Prefab=119}});
        publish(Gone());publish(Pose(406));publish(Pose(407));
        Check(order.Count==3&&pending.Count==3,"departure, unrelated corpse and next visit queued");
        Check(take().Action==SceneSync.FairyGone&&take().Action==SceneSync.Corpse&&take().X==407,"unsent poses coalesced without losing departure");
        Check(order.Count==0&&pending.Count==0&&transitions==4,"bounded queue and lifecycle logging");
        var ledger=new SceneSync.Ledger();
        type.GetField("ledger",Flags).SetValue(scene,ledger);
        ledger.Accept(new SceneSync.Record{Action=SceneSync.Begin,Version=1});
        ledger.Accept(new SceneSync.Record{Action=SceneSync.End,Version=2});
        bool rejected=false;
        try{scene.FinishBaseline();}catch(InvalidDataException){rejected=true;}
        Check(rejected,"missing fairy baseline cannot silently pass");
    }
}
