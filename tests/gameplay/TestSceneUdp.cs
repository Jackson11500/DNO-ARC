using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Threading;
using DnoCoop.Core;
using DnoCoop.Transport;
class TestSceneUdp {
    static void Main(){try{Run();}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run(){
        int port;using(var socket=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp)){socket.Bind(new IPEndPoint(IPAddress.Loopback,0));port=((IPEndPoint)socket.LocalEndPoint).Port;}
        UdpTransport.ConfiguredRequireJoinCode=false;UdpTransport.ConfiguredMaxPlayers=6;
        using(var host=new UdpTransport())using(var client=new UdpTransport()){
            var ledger=new SceneSync.Ledger();int received=0;int[] kinds=new int[10];
            var records=new List<SceneSync.Record>();
            records.Add(new SceneSync.Record{Action=SceneSync.Begin,Id=1});
            byte[] actions={SceneSync.Corpse,SceneSync.TreeRemoved,SceneSync.BerryRemoved,SceneSync.DecorationRemoved};
            for(int i=1;i<=300;i++){
                if(i==150)records.Add(new SceneSync.Record{Action=SceneSync.FairyPose,Id=1,Prefab=1161866222,X=-7.5f,Animation=2,Start=15,HostTime=15.1f,Loop=1});
                records.Add(new SceneSync.Record{Action=actions[i%4],Id=(ulong)i+1,Prefab=193,Animation=13,Flags=1});
            }
            records.Add(new SceneSync.Record{Action=SceneSync.End,Id=302});
            records.Add(new SceneSync.Record{Action=SceneSync.FairyPose,Id=1,Prefab=1161866222,X=3,Animation=2,Start=15,HostTime=15.9f,Loop=1});
            records.Add(new SceneSync.Record{Action=SceneSync.FairyPose,Id=1,Prefab=1161866222,X=3,Animation=1,Start=16,HostTime=16.1f,Flags=4});
            records.Add(new SceneSync.Record{Action=SceneSync.FairyGone,Id=1});
            records.Add(new SceneSync.Record{Action=SceneSync.FairyPose,Id=1,Prefab=1161866222,X=17,Animation=2,Start=395,HostTime=395.2f,Loop=1});
            records.Add(new SceneSync.Record{Action=SceneSync.FairyGone,Id=1});
            client.Received+=(channel,bytes)=>{
                var p=Protocol.Decode(bytes,6);var actual=p.Scene;var expected=records[received];
                if(channel!=Channel.World||p.Epoch!=789||actual.Version!=(ulong)received+1||actual.Action!=expected.Action||actual.Id!=expected.Id)
                    throw new Exception("Scene ordering/channel/epoch changed");
                if(!ledger.Accept(actual))throw new Exception("Fresh scene packet rejected");
                if(actual.Action==SceneSync.FairyPose&&(actual.Prefab!=expected.Prefab||actual.X!=expected.X||actual.Animation!=expected.Animation||
                    actual.Start!=expected.Start||actual.HostTime!=expected.HostTime||actual.Loop!=expected.Loop||actual.Flags!=expected.Flags||ledger.Complete!=(kinds[SceneSync.FairyPose]>0)))
                    throw new Exception("Fairy baseline or live pose differs");
                kinds[actual.Action]++;received++;
            };
            host.StartHost("127.0.0.1",port,"123456");client.Connect("127.0.0.1","127.0.0.1",port,"");
            var clock=Stopwatch.StartNew();while((!host.Connected||!client.Connected)&&clock.ElapsedMilliseconds<5000){host.Poll(5);client.Poll(5);Thread.Sleep(5);}
            host.Poll(5);client.Poll(5);if(!host.Connected||!client.Connected)throw new Exception("UDP handshake timeout");
            for(int i=0;i<records.Count;i++){
                records[i].Version=(ulong)i+1;
                var p=new Packet{Kind=(MessageKind)91,Epoch=789,Scene=records[i]};
                host.Send(PacketChannels.Expected(p),Protocol.Encode(p,6));
            }
            clock.Restart();while(received<records.Count&&clock.ElapsedMilliseconds<8000){host.Poll(5);client.Poll(5);Thread.Sleep(5);}
            if(received!=records.Count||!ledger.Complete)throw new Exception("Scene baseline or live delivery incomplete");
            foreach(byte action in actions)if(kinds[action]!=75)throw new Exception("Scene action missing from UDP delivery");
            if(kinds[SceneSync.FairyPose]!=4||kinds[SceneSync.FairyGone]!=2)throw new Exception("Fairy visits incomplete");
            Console.WriteLine("PASS "+received+" mixed scene packets (75 each corpse/tree/berry/decoration, 4 fairy poses, 2 departures) over real loopback UDP, ordered world channel, complete baseline");
        }
    }
}
