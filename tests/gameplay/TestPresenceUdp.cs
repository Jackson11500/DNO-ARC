using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.IO;
using DnoCoop.Core;
using DnoCoop.Transport;
using DnoCoop.Runtime;
class TestPresenceUdp
{
    static int checks;
    static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
    static void Pump(Action poll,Func<bool> done){var clock=Stopwatch.StartNew();while(!done()&&clock.ElapsedMilliseconds<12000){poll();Thread.Sleep(5);}if(!done())throw new Exception("Presence UDP timeout");}
    static PresenceWire.Packet Point(byte slot,ulong token,uint sequence,bool broadcast)
    {return new PresenceWire.Packet{Kind=PresenceWire.Sample,Epoch=456,Player=slot,Token=token,Sequence=sequence,Broadcast=broadcast,Flags=3,Coordinates=new float[]{slot,slot,0,0,10,0,10,10,0,10}};}
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{foreach(string dir in args){var path=Path.Combine(dir,new AssemblyName(e.Name).Name+".dll");if(File.Exists(path))return Assembly.LoadFrom(path);}return null;};
        try{Run();}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] static void Run()
    {
        int port;using(var socket=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp)){socket.Bind(new IPEndPoint(IPAddress.Loopback,0));port=((IPEndPoint)socket.LocalEndPoint).Port;}
        UdpTransport.ConfiguredMaxPlayers=6;UdpTransport.ConfiguredRequireJoinCode=false;
        var clients=new List<LobbyConnection>();var pipes=new List<UdpTransport>();var slots=new List<byte>();
        using(var host=new LobbyConnection(true,new string('D',64),"127.0.0.1","",port,"123456",s=>s.Validate(),"房主",true))try
        {
            host.Select(new LobbySelection{Revision=1,Epoch=456,Kind=LobbyEntryKind.Map,Map=0});
            for(int i=0;i<5;i++)clients.Add(new LobbyConnection(false,new string('D',64),"127.0.0.1","127.0.0.1",port,"",s=>s.Validate(),"玩家"+i));
            Action poll=()=>{host.Poll();foreach(var client in clients)client.Poll();};
            Pump(poll,()=>host.Roster!=null&&host.Roster.OccupiedMask==63&&clients.All(c=>c.Roster!=null&&c.State.Selection!=null));
            foreach(var client in clients)client.SetReady(true);Pump(poll,()=>host.State.Ready&&host.Roster.ReadyMask==63);
            host.Start();Pump(poll,()=>clients.All(c=>c.State.Started));host.HostWorldReady();Pump(poll,()=>clients.All(c=>c.State.HandedOff));
            pipes.Add(host.Detach().Transport);foreach(var client in clients){var handoff=client.Detach();pipes.Add(handoff.Transport);slots.Add(handoff.LocalSlot);}
            var names=new string[6];var tokens=new ulong[6];names[0]="房主";tokens[0]=100;
            var ledger=new PresenceWire.Ledger();int identified=0,accepted=0,rejected=0,rosters=0,echoes=0;
            var received=new HashSet<byte>[5];var guestLedgers=new PresenceWire.Ledger[5];var guestTokens=new ulong[5][];
            var watch=Stopwatch.StartNew();
            pipes[0].Received+=(channel,bytes)=>
            {
                PresenceWire.Packet packet;Check(PresenceWire.Decode(bytes,out packet),"host wire parse");
                if(!PresenceWire.Source(packet,456,pipes[0].SourceSlot,true)){rejected++;return;}
                if(packet.Kind==PresenceWire.Hello){Check(channel==Channel.Control,"hello reliable");names[packet.Player]=packet.Name;tokens[packet.Player]=packet.Token;ledger.Identify(packet.Player,packet.Token);identified++;}
                else if(packet.Kind==PresenceWire.Sample)
                {Check(channel==Channel.State,"sample unreliable");if(!ledger.Accept(packet,true,watch.Elapsed.TotalSeconds,100)){rejected++;return;}accepted++;packet.Broadcast=true;pipes[0].Send(Channel.State,PresenceWire.Encode(packet));}
                else if(packet.Kind==PresenceWire.Echo){Check(channel==Channel.Control&&packet.Token==100&&packet.Sequence==800+(uint)packet.Player,"RTT echo returns host nonce/sequence through real authenticated peer");echoes++;}
            };
            for(int i=0;i<5;i++)
            {
                int index=i;received[i]=new HashSet<byte>();guestLedgers[i]=new PresenceWire.Ledger();guestTokens[i]=new ulong[6];
                pipes[i+1].Received+=(channel,bytes)=>
                {
                    PresenceWire.Packet packet;Check(PresenceWire.Decode(bytes,out packet)&&PresenceWire.Source(packet,456,0,false),"guest only host messages");
                    if(packet.Kind==PresenceWire.Roster){for(byte slot=0;slot<6;slot++){guestTokens[index][slot]=packet.Tokens[slot];guestLedgers[index].Identify(slot,packet.Tokens[slot]);}Check(packet.Names[slots[index]]=="玩家"+index,"actual nickname in reliable roster");rosters++;}
                    else if(packet.Kind==PresenceWire.Sample){if(guestLedgers[index].Accept(packet,false,watch.Elapsed.TotalSeconds,100))received[index].Add(packet.Player);}
                    else if(packet.Kind==PresenceWire.Probe){Check(packet.Player==slots[index],"probe addressed to its seat");packet.Kind=PresenceWire.Echo;packet.Broadcast=false;pipes[index+1].Send(Channel.Control,PresenceWire.Encode(packet));}
                };
            }
            poll=()=>{foreach(var pipe in pipes)pipe.Poll(5);};
            for(int i=0;i<5;i++)pipes[i+1].Send(Channel.Control,PresenceWire.Encode(new PresenceWire.Packet{Kind=PresenceWire.Hello,Epoch=456,Player=slots[i],Token=(ulong)(100+slots[i]),Sequence=1,Name="玩家"+i}));
            Pump(poll,()=>identified==5);
            Action roster=()=>pipes[0].Send(Channel.Control,PresenceWire.Encode(new PresenceWire.Packet{Kind=PresenceWire.Roster,Epoch=456,Player=0,Token=100,Sequence=500,Broadcast=true,Mask=63,Names=names,Tokens=tokens,Latencies=new[]{0,-1,1,2,3,4}}));
            roster();Pump(poll,()=>rosters==5);
            pipes[1].Send(Channel.State,PresenceWire.Encode(Point(0,100,1,false)));Pump(poll,()=>rejected==1);
            for(int i=0;i<5;i++)pipes[i+1].Send(Channel.State,PresenceWire.Encode(Point(slots[i],tokens[slots[i]],10,false)));
            pipes[0].Send(Channel.State,PresenceWire.Encode(Point(0,100,10,true)));
            Pump(poll,()=>accepted==5&&received.All(s=>s.Count==6));
            for(int i=0;i<5;i++)pipes[i+1].Send(Channel.State,PresenceWire.Encode(Point(slots[i],tokens[slots[i]],9,false)));
            Pump(poll,()=>rejected==6);
            for(int i=0;i<5;i++)pipes[0].SendTo(slots[i],Channel.Control,PresenceWire.Encode(new PresenceWire.Packet{Kind=PresenceWire.Probe,Epoch=456,Player=slots[i],Token=100,Sequence=800+(uint)slots[i],Broadcast=true}));
            Pump(poll,()=>echoes==5);
            // A new occupant identity uses the same authenticated slot; old delayed
            // State datagrams must not replace it after the new reliable roster.
            byte renewed=slots[0];ulong old=tokens[renewed];tokens[renewed]=900;
            ledger.Clear(renewed);pipes[1].Send(Channel.Control,PresenceWire.Encode(new PresenceWire.Packet{Kind=PresenceWire.Hello,Epoch=456,Player=renewed,Token=900,Sequence=1,Name="玩家0"}));
            Pump(poll,()=>identified==6);roster();Pump(poll,()=>rosters==10);
            pipes[0].Send(Channel.State,PresenceWire.Encode(Point(renewed,old,1000,true)));
            pipes[1].Send(Channel.State,PresenceWire.Encode(Point(renewed,old,1000,false)));Pump(poll,()=>rejected==7);
            foreach(var gl in guestLedgers)Check(!gl.Accept(Point(renewed,old,1001,true),false,watch.Elapsed.TotalSeconds,100),"retired sample remains rejected after receipt");
            pipes[1].Send(Channel.State,PresenceWire.Encode(Point(renewed,900,1,false)));Pump(poll,()=>accepted==6);
            Check(guestTokens.All(t=>t[renewed]==900),"new generation delivered to every peer");
            Console.WriteLine("PASS Presence six-player UDP: "+checks+" checks; reliable actual-name roster and five RTT echoes, 30 world samples, source spoof/out-of-order/retired generation rejection, slot identity renewal. Unity and real Steam not exercised.");
        }
        finally{foreach(var pipe in pipes)pipe.Dispose();foreach(var client in clients)client.Dispose();}
    }
}
