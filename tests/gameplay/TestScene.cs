using System;
using System.Linq;
using System.IO;
using DnoCoop.Core;
class TestScene {
    static int tests;
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);tests++;}
    static void Reject(Action a,string name){try{a();}catch(Exception e){if(e is InvalidDataException||e is EndOfStreamException||e is ArgumentOutOfRangeException){tests++;return;}throw;}throw new Exception("Accepted invalid: "+name);}
    static Packet P(SceneSync.Record r){return new Packet{Kind=(MessageKind)91,Epoch=123,Scene=r};}
    static SceneSync.Record R(byte action,ulong version=1){return new SceneSync.Record{Action=action,Version=version,Id=42,Prefab=193,X=3,Y=4,Z=5,Animation=13,Start=24,Death=24,Flags=3,Fog=0.2f,Actor=7};}
    static void Main(){try{Run();Fairy();Console.WriteLine("PASS "+tests+" scene protocol/ledger assertions including fairy lifecycle");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static SceneSync.Record Pose(ulong version){
        return new SceneSync.Record{Action=SceneSync.FairyPose,Id=1,Version=version,Prefab=1161866222,X=-7.5f,Y=1.25f,Z=-20.75f,
            Qx=0.5f,Qy=-0.5f,Qz=0.5f,Qw=0.5f,Animation=2,Start=35.75f,HostTime=36.25f,Loop=1,Flags=4};
    }
    static SceneSync.Record Gone(ulong version){return new SceneSync.Record{Action=SceneSync.FairyGone,Id=1,Version=version};}
    static void Fairy(){
        Check(SceneSync.FairyPose==8&&SceneSync.FairyGone==9,"Fairy wire actions");
        foreach(int capacity in new[]{2,3,4,5,6})foreach(var r in new[]{Pose(2),Gone(3)}){
            byte[] bytes=Protocol.Encode(P(r),capacity);
            var packet=Protocol.Decode(bytes,capacity);var v=packet.Scene;
            Check(PacketChannels.Expected(packet)==Channel.World&&(byte)packet.Kind==91&&packet.Epoch==123,"Fairy reliable world routing");
            Check(v.Id==1&&v.Action==r.Action&&v.Version==r.Version,"Fairy singleton identity");
            Check(bytes.SequenceEqual(Protocol.Encode(packet,capacity)),"Stable fairy wire bytes");
            if(r.Action==SceneSync.FairyPose){
                Check(bytes.Length==77&&v.HostTime==r.HostTime,"Fairy wire size and host time");
                Check(v.Prefab==r.Prefab&&v.X==r.X&&v.Y==r.Y&&v.Z==r.Z,"Fairy position");
                Check(v.Qx==r.Qx&&v.Qy==r.Qy&&v.Qz==r.Qz&&v.Qw==r.Qw,"Fairy rotation");
                Check(v.Animation==r.Animation&&v.Start==r.Start&&v.Loop==1&&v.Flags==4,"Fairy animation and visibility");
            }else Check(bytes.Length==28,"Fairy gone is header only");
            if(capacity!=6)continue;
            for(int size=0;size<bytes.Length;size++){var broken=bytes.Take(size).ToArray();Reject(()=>Protocol.Decode(broken,6),"truncated fairy");}
            Reject(()=>Protocol.Decode(bytes.Concat(new byte[]{0}).ToArray(),6),"trailing fairy");
            bytes[12]=2;Reject(()=>Protocol.Decode(bytes,6),"non-singleton fairy on wire");
            r.Id=2;Reject(()=>Protocol.Encode(P(r),6),"non-singleton fairy");
            r.Id=0;Reject(()=>Protocol.Encode(P(r),6),"missing fairy ID");
        }
        var bad=Pose(1);bad.Prefab=0;Reject(()=>Protocol.Encode(P(bad),6),"missing fairy prefab");
        bad=Pose(1);bad.Qw=2;Reject(()=>Protocol.Encode(P(bad),6),"non-unit fairy rotation");
        foreach(byte flags in new byte[]{1,2,5,8,255}){bad=Pose(1);bad.Flags=flags;Reject(()=>Protocol.Encode(P(bad),6),"fairy flags");}
        foreach(float loop in new[]{-1f,0.5f,2f}){bad=Pose(1);bad.Loop=loop;Reject(()=>Protocol.Encode(P(bad),6),"fairy loop");}
        var fields=new Action<SceneSync.Record,float>[]{
            (r,x)=>r.X=x,(r,x)=>r.Y=x,(r,x)=>r.Z=x,(r,x)=>r.Qx=x,(r,x)=>r.Qy=x,(r,x)=>r.Qz=x,(r,x)=>r.Qw=x,
            (r,x)=>r.Animation=x,(r,x)=>r.Start=x,(r,x)=>r.Loop=x,(r,x)=>r.HostTime=x};
        foreach(float value in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity}){
            foreach(var set in fields){
                bad=Pose(1);set(bad,value);Reject(()=>Protocol.Encode(P(bad),6),"nonfinite fairy field");
            }
            // Host time follows the 28-byte header, prefab and visibility byte.
            byte[] broken=Protocol.Encode(P(Pose(1)),6);BitConverter.GetBytes(value).CopyTo(broken,33);
            Reject(()=>Protocol.Decode(broken,6),"nonfinite fairy host time on wire");
        }
        var ledger=new SceneSync.Ledger();
        Reject(()=>ledger.Accept(Pose(1)),"fairy pose before baseline");Reject(()=>ledger.Accept(Gone(1)),"fairy gone before baseline");
        Check(ledger.Accept(R(SceneSync.Begin))&&!ledger.HasFairyState()&&ledger.Accept(Pose(2))&&ledger.HasFairyState(),"active fairy on load");
        foreach(byte action in new[]{SceneSync.Corpse,SceneSync.TreeRemoved,SceneSync.BerryRemoved,SceneSync.DecorationRemoved,SceneSync.CorpseRemoved}){
            var same=R(action,action==SceneSync.CorpseRemoved?4UL:3UL);same.Id=1;
            Check(ledger.Accept(same),"Fairy ID independent of "+action);
        }
        Check(ledger.Accept(R(SceneSync.End,5))&&ledger.Complete,"Fairy baseline complete");
        Check(!ledger.Accept(Pose(2))&&ledger.Accept(Pose(6)),"Duplicate ignored and movement accepted after corpse retirement");
        Check(!ledger.Accept(Gone(5))&&ledger.Accept(Gone(7)),"Only fresh disappearance accepted");
        Check(!ledger.Accept(Pose(6))&&!ledger.Accept(Pose(7))&&!ledger.Accept(Gone(7)),"Late pose cannot revive departed fairy");
        Check(ledger.Accept(Pose(8))&&!ledger.Accept(Gone(7)),"New visit survives stale removal");
        var recovered=new SceneSync.Ledger();
        Check(recovered.Accept(R(SceneSync.Begin))&&recovered.Accept(Gone(2))&&recovered.HasFairyState()&&recovered.Accept(R(SceneSync.End,3))&&recovered.Accept(Pose(4)),"Absent on recovery then fresh visit");
    }
    static void Run(){
        foreach(int capacity in new[]{2,3,4,5,6})foreach(byte action in new[]{SceneSync.Begin,SceneSync.TreeRemoved,SceneSync.BerryRemoved,SceneSync.DecorationRemoved,SceneSync.Corpse,SceneSync.CorpseRemoved,SceneSync.End}){
            var source=P(R(action));byte[] bytes=Protocol.Encode(source,capacity);var target=Protocol.Decode(bytes,capacity);
            Check(target.Kind==source.Kind&&target.Epoch==source.Epoch&&target.Scene.Id==42&&target.Scene.Action==action,"Roundtrip header");
            Check(bytes.SequenceEqual(Protocol.Encode(target,capacity)),"Stable roundtrip bytes");
            Check(bytes.Length<=1000&&PacketChannels.Expected(target)==Channel.World,"Reliable world classification");
        }
        var good=Protocol.Encode(P(R(SceneSync.Corpse)),6);
        for(int size=0;size<good.Length;size++){byte[] broken=good.Take(size).ToArray();Reject(()=>Protocol.Decode(broken,6),"truncated "+size);}
        Reject(()=>Protocol.Decode(good.Concat(new byte[]{0}).ToArray(),6),"trailing");
        foreach(int offset in new[]{0,4,6,11}){var broken=(byte[])good.Clone();broken[offset]=255;Reject(()=>Protocol.Decode(broken,6),"header/action");}
        foreach(int capacity in new[]{0,1,7}){Reject(()=>Protocol.Decode(good,capacity),"capacity read");Reject(()=>Protocol.Encode(P(R(3)),capacity),"capacity write");}
        foreach(float bad in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity}){var r=R(3);r.X=bad;Reject(()=>Protocol.Encode(P(r),6),"float");}
        var invalid=R(3);invalid.Qw=0;Reject(()=>Protocol.Encode(P(invalid),6),"quaternion");
        invalid=R(3);invalid.Flags=128;Reject(()=>Protocol.Encode(P(invalid),6),"flags");
        invalid=R(3);invalid.Prefab=0;Reject(()=>Protocol.Encode(P(invalid),6),"content");
        invalid=R(3);invalid.Version=0;Reject(()=>Protocol.Encode(P(invalid),6),"version");
        var zero=P(R(3));zero.Epoch=0;Reject(()=>Protocol.Encode(zero,6),"epoch");
        var ledger=new SceneSync.Ledger();Reject(()=>ledger.Accept(R(3)),"before baseline");Check(ledger.Accept(R(1)),"begin");
        Check(ledger.Accept(R(3,2)),"corpse born");Check(!ledger.Accept(R(3,2)),"duplicate");Check(!ledger.Accept(R(3,1)),"stale");
        Check(ledger.Accept(R(2,1)),"tree namespace independent");Check(ledger.Accept(R(4,3)),"corpse removed");Check(!ledger.Accept(R(3,2)),"late corpse update");
        Reject(()=>ledger.Accept(R(3,4)),"resurrection");Check(ledger.Accept(R(5,5))&&ledger.Complete,"baseline commit");Reject(()=>ledger.Accept(R(1)),"second begin");Reject(()=>ledger.Accept(R(5,6)),"second end");
        var recovery=new SceneSync.Ledger();Check(recovery.Accept(R(1)),"fresh recovery ledger");Check(recovery.Accept(R(3)),"recovery lower version accepted");
        var baseline=R(SceneSync.Begin);baseline.BerryCount=17;baseline.DecorationCount=23;
        var restored=Protocol.Decode(Protocol.Encode(P(baseline),6),6).Scene;
        Check(restored.BerryCount==17&&restored.DecorationCount==23,"Vegetation baseline counts survive wire");
        foreach(byte action in new[]{SceneSync.Begin,SceneSync.TreeRemoved,SceneSync.BerryRemoved,SceneSync.DecorationRemoved}){
            var encoded=Protocol.Encode(P(R(action)),6);
            for(int size=28;size<encoded.Length;size++){var broken=encoded.Take(size).ToArray();Reject(()=>Protocol.Decode(broken,6),"truncated vegetation payload");}
            Reject(()=>Protocol.Decode(encoded.Concat(new byte[]{0}).ToArray(),6),"trailing vegetation payload");
        }
        foreach(int count in new[]{-1,1000001}){
            var bad=R(SceneSync.Begin);bad.BerryCount=count;Reject(()=>Protocol.Encode(P(bad),6),"berry count");
            bad=R(SceneSync.Begin);bad.DecorationCount=count;Reject(()=>Protocol.Encode(P(bad),6),"decoration count");
        }
        foreach(byte action in new[]{SceneSync.TreeRemoved,SceneSync.BerryRemoved,SceneSync.DecorationRemoved}){
            var bad=R(action);bad.Cell=-2;Reject(()=>Protocol.Encode(P(bad),6),"negative removal cell");
            bad=R(action);bad.Id=0;Reject(()=>Protocol.Encode(P(bad),6),"zero removal ID");
            var fresh=new SceneSync.Ledger();Reject(()=>fresh.Accept(R(action)),"removal before baseline");
            Check(fresh.Accept(R(SceneSync.Begin)),"removal recovery begin");
            Check(fresh.Accept(R(action,3)),"baseline removal accepted");
            Check(!fresh.Accept(R(action,3))&&!fresh.Accept(R(action,2)),"duplicate and late removal ignored");
            Check(fresh.Accept(R(SceneSync.End,4))&&fresh.Complete,"removal baseline complete");
            Check(fresh.Accept(new SceneSync.Record{Action=action,Id=43,Version=5}),"live removal after baseline");
        }
        Check(ledger.Accept(R(SceneSync.BerryRemoved,1))&&ledger.Accept(R(SceneSync.DecorationRemoved,1)),"tree berry decoration and corpse IDs have independent ledgers");
        var berry=R(SceneSync.BerryRemoved);berry.Cell=123;berry.CellFlags=64;
        restored=Protocol.Decode(Protocol.Encode(P(berry),6),6).Scene;Check(restored.Cell==123&&restored.CellFlags==64,"berry map delta survives wire");
        var decoration=R(SceneSync.DecorationRemoved);decoration.Cell=0;Reject(()=>Protocol.Encode(P(decoration),6),"decoration cell mutation");
        decoration.Cell=-1;decoration.CellFlags=1;Reject(()=>Protocol.Encode(P(decoration),6),"decoration flag mutation");
        // Existing p103 traffic still takes its original codec, including six-player state.
        var heartbeat=new Packet{Kind=MessageKind.Heartbeat,Epoch=123};Check(Protocol.Decode(Protocol.Encode(heartbeat,6),6).Kind==MessageKind.Heartbeat,"existing codec preserved");
    }
}
