using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Net;
using System.Net.Sockets;
using DnoCoop.Core;
using DnoCoop.Transport;
using DnoCoop.Runtime;
class TestTacticalUdp
{
    static void Pump(Action poll,Func<bool> done){var clock=Stopwatch.StartNew();while(!done()&&clock.ElapsedMilliseconds<10000){poll();Thread.Sleep(5);}if(!done())throw new Exception("UDP timeout");}
    static void Main(){try{Run();}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run()
    {
        int port;using(var socket=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp)){socket.Bind(new IPEndPoint(IPAddress.Loopback,0));port=((IPEndPoint)socket.LocalEndPoint).Port;}
        UdpTransport.ConfiguredMaxPlayers=6;UdpTransport.ConfiguredRequireJoinCode=false;
        var clients=new List<LobbyConnection>();var pipes=new List<UdpTransport>();var slots=new List<byte>();
        using(var host=new LobbyConnection(true,new string('C',64),"127.0.0.1","",port,"123456",s=>s.Validate(),"H",true))try {
            host.Select(new LobbySelection{Revision=1,Epoch=13056,Kind=LobbyEntryKind.Map,Map=0});
            for(int i=0;i<5;i++)clients.Add(new LobbyConnection(false,new string('C',64),"127.0.0.1","127.0.0.1",port,"",s=>s.Validate(),"G"+i));
            Action poll=()=>{host.Poll();foreach(var c in clients)c.Poll();};
            Pump(poll,()=>host.Roster!=null&&host.Roster.OccupiedMask==63&&clients.All(c=>c.Roster!=null&&c.State.Selection!=null));
            foreach(var c in clients)c.SetReady(true);Pump(poll,()=>host.State.Ready&&host.Roster.ReadyMask==63);
            host.Start();Pump(poll,()=>clients.All(c=>c.State.Started));host.HostWorldReady();Pump(poll,()=>clients.All(c=>c.State.HandedOff));
            pipes.Add(host.Detach().Transport);foreach(var c in clients){var h=c.Detach();pipes.Add(h.Transport);slots.Add(h.LocalSlot);}
            var ledger=new PingWire.Ledger();ledger.Reset(13056);int accepted=0,rejected=0;var seen=new HashSet<byte>[5];
            pipes[0].Received+=(channel,data)=>{PingWire.Mark m;if(channel!=Channel.Control||!PingWire.Decode(data,out m))throw new Exception("bad ping wire");
                if(ledger.Accept(m,pipes[0].SourceSlot,true,10,100)){accepted++;m.Broadcast=true;pipes[0].Send(Channel.Control,PingWire.Encode(m));}else rejected++;};
            for(int i=0;i<5;i++){int index=i;seen[i]=new HashSet<byte>();var receiver=new PingWire.Ledger();receiver.Reset(13056);
                pipes[i+1].Received+=(channel,data)=>{PingWire.Mark m;if(channel!=Channel.Control||!PingWire.Decode(data,out m))throw new Exception("bad broadcast");if(receiver.Accept(m,0,false,10,100))seen[index].Add(m.Player);};}
            poll=()=>{foreach(var p in pipes)p.Poll(5);};
            pipes[1].Send(Channel.Control,PingWire.Encode(new PingWire.Mark{Epoch=13056,Sequence=1,Player=0,X=1,Z=2}));
            Pump(poll,()=>rejected==1);
            for(int i=0;i<5;i++){var m=new PingWire.Mark{Epoch=13056,Sequence=1,Player=slots[i],X=i,Z=-i};pipes[i+1].Send(Channel.Control,PingWire.Encode(m));pipes[i+1].Send(Channel.Control,PingWire.Encode(m));}
            pipes[0].Send(Channel.Control,PingWire.Encode(new PingWire.Mark{Epoch=13056,Sequence=1,Player=0,X=10,Z=20,Broadcast=true}));
            Pump(poll,()=>accepted==5&&rejected==6&&seen.All(s=>s.Count==6));
            Console.WriteLine("PASS six-player UDP handoff: five authenticated requests relayed to all five guests; host marker; 30 deliveries; spoof and duplicates rejected; epoch 13056 does not collide with LeaveSession.");
        }finally{foreach(var p in pipes)p.Dispose();foreach(var c in clients)c.Dispose();}
    }
}
