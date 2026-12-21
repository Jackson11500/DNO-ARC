using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;
using DnoCoop.Core;
using DnoCoop.Transport;
class TestSix
{
    static int checks;
    static void Check(bool ok,string label) { if(!ok) throw new Exception(label); checks++; Console.WriteLine("PASS "+label); }
    static void Reject(Action action,string label) { bool rejected=false; try { action(); } catch(ArgumentException) { rejected=true; } catch(InvalidDataException) { rejected=true; } Check(rejected,label); }
    static void Pump(LobbyConnection host,List<LobbyConnection> clients,Func<bool> done,int milliseconds=5000) {
        var clock=Stopwatch.StartNew(); while(!done() && clock.ElapsedMilliseconds<milliseconds) {
            host.Poll(); foreach(var c in clients)c.Poll();
            if(host.Error.Length!=0 || clients.Any(c=>c.Error.Length!=0)) throw new Exception(host.Error+" "+String.Join(";",clients.Select(c=>c.Error)));
            Thread.Sleep(5);
        }
        Check(done(),"loopback lobby condition within deadline");
    }
    public static void Main() { try { Run(); Console.WriteLine("ALL "+checks+" SIX-PLAYER CHECKS PASSED"); } catch(Exception ex) { Console.WriteLine(ex); Environment.ExitCode=1; } }
    static void Run() {
        var sequencer=new CommandSequencer(1,6);
        var dialogue=new DialogueSequencer(1); var time=new SessionTimeAuthority(); var interest=new InterestScheduler();
        for(byte slot=0;slot<6;slot++) {
            var command=new CommandEnvelope{Epoch=1,Sequence=1,Operation=Operation.Stop,Targets=new ulong[]{1}};
            var result=sequencer.Execute(slot,command,c=>new CommandResult{Code=ResultCode.Committed});
            Check(result.Code==ResultCode.Committed && result.Player==slot,"commands for slot "+slot);
            Check(dialogue.Execute(slot,new DialogueCloseRequest{Epoch=1,Sequence=1,Id=1},id=>ResultCode.Committed).Code==ResultCode.Committed,"dialogue sequence initializes for slot "+slot);
            Check(time.Apply(slot,new SessionTimeRequest{Sequence=1,Action=SessionTimeAction.Pause})==ResultCode.Committed,"pause request for slot "+slot);
            if(slot!=0) Check(interest.Update(new InterestView{Version=1,X=0,Z=0,Radius=100},slot),"interest for slot "+slot);
            var packet=new Packet{Epoch=1,Kind=MessageKind.Result,Result=result};
            Check(Protocol.Decode(Protocol.Encode(packet,6),6).Result.Player==slot,"result wire roundtrip for slot "+slot);
        }
        Reject(()=>new CommandSequencer(1,7),"seven-player command capacity rejected");
        Reject(()=>interest.Update(new InterestView{Version=1,Radius=100},6),"out-of-range interest slot rejected");
        new GlobalSpellState{Version=1,Ray=1,Owner=5}.Validate(); Check(true,"sixth player's spell owner accepted");
        Reject(()=>new GlobalSpellState{Version=1,Ray=1,Owner=6}.Validate(),"seventh spell owner rejected");
        var roster=new LobbyPacket{Kind=LobbyMessage.Roster,Recipient=5,Names=new[]{"H","1","2","3","4","5"},OccupiedMask=63,ReadyMask=63};
        Check(LobbyWire.Decode(LobbyWire.Encode(roster)).Names.Length==6,"six-person roster encoding");
        roster.OccupiedMask=127; Reject(()=>LobbyWire.Encode(roster),"seventh roster bit rejected");
        roster.PlayerCapacity=3;roster.Recipient=2;roster.OccupiedMask=7;roster.ReadyMask=7;
        Check(LobbyWire.Decode(LobbyWire.Encode(roster)).PlayerCapacity==3,"room capacity travels in roster");
        roster.OccupiedMask=15;Reject(()=>LobbyWire.Encode(roster),"roster cannot exceed host capacity");
        roster.PlayerCapacity=7;Reject(()=>LobbyWire.Encode(roster),"invalid advertised capacity rejected");
        foreach(int capacity in new[]{2,3,4,5,6}) TestCapacity(capacity);
        UdpTransport.ConfiguredMaxPlayers=6;
        int port;
        using(var probe=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp)){probe.Bind(new IPEndPoint(IPAddress.Loopback,0));port=((IPEndPoint)probe.LocalEndPoint).Port;}
        var clients=new List<LobbyConnection>();
        using(var host=new LobbyConnection(true,new string('A',64),"127.0.0.1","",port,"123456",s=>s.Validate(),"Host",true)) {
            try {
                host.Select(new LobbySelection{Revision=1,Epoch=1,Kind=LobbyEntryKind.Map,Map=0});
                for(int n=1;n<=5;n++) clients.Add(new LobbyConnection(false,new string('A',64),"127.0.0.1","127.0.0.1",port,"",s=>s.Validate(),"Guest "+n));
                Pump(host,clients,()=>host.Roster!=null && host.Roster.OccupiedMask==63 && clients.All(c=>c.State.Validated && c.State.Selection!=null && c.Roster!=null && c.Roster.OccupiedMask==63));
                Check(!host.CanJoin,"six-person lobby reports full");
                Check(clients.Select(c=>c.Roster.Recipient).Distinct().Count()==5,"five guests receive distinct slots");
                using(var seventh=new LobbyConnection(false,new string('A',64),"127.0.0.1","127.0.0.1",port,"",s=>s.Validate(),"Extra")) {
                    var clock=Stopwatch.StartNew(); while(clock.ElapsedMilliseconds<1000 && seventh.Error.Length==0){host.Poll();foreach(var c in clients)c.Poll();seventh.Poll();Thread.Sleep(5);}
                    Check(!seventh.Connected && !seventh.State.Validated,"seventh player cannot join full lobby");
                }
                clients[4].Dispose(); clients.RemoveAt(4);
                Pump(host,clients,()=>host.CanJoin);
                clients.Add(new LobbyConnection(false,new string('A',64),"127.0.0.1","127.0.0.1",port,"",s=>s.Validate(),"Rejoin"));
                Pump(host,clients,()=>host.Roster.OccupiedMask==63 && clients.All(c=>c.State.Selection!=null && c.Roster!=null && c.Roster.OccupiedMask==63));
                foreach(var c in clients)c.SetReady(true);
                Pump(host,clients,()=>host.State.Ready && host.Roster.ReadyMask==63);
                host.Start(); Pump(host,clients,()=>clients.All(c=>c.State.Started));
                host.HostWorldReady(); Pump(host,clients,()=>clients.All(c=>c.State.HandedOff));
                Check(true,"six-player ready/start/handoff and seat reuse completed");
            } finally {foreach(var c in clients)c.Dispose();}
        }
    }
    static void TestCapacity(int capacity) {
        int port;using(var probe=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp)){probe.Bind(new IPEndPoint(IPAddress.Loopback,0));port=((IPEndPoint)probe.LocalEndPoint).Port;}
        var clients=new List<LobbyConnection>();UdpTransport.ConfiguredMaxPlayers=capacity;
        using(var host=new LobbyConnection(true,new string('B',64),"127.0.0.1","",port,"001234",s=>s.Validate(),"Host",true)) {
            try {
                UdpTransport.ConfiguredMaxPlayers=capacity==6?2:6;
                Check(host.PlayerCapacity==capacity,"host snapshots capacity "+capacity);
                host.Select(new LobbySelection{Revision=1,Epoch=1,Kind=LobbyEntryKind.Map,Map=0});
                for(int n=1;n<capacity;n++)clients.Add(new LobbyConnection(false,new string('B',64),"127.0.0.1","127.0.0.1",port,"",s=>s.Validate(),"Guest "+n));
                Pump(host,clients,()=>host.Roster!=null && host.Roster.OccupiedMask==((1<<capacity)-1) && clients.All(c=>c.Roster!=null && c.State.Selection!=null));
                Check(clients.All(c=>c.PlayerCapacity==capacity),"guests adopt host capacity "+capacity+" despite different local setting");
                Check(!host.CanJoin,"configured lobby full at "+capacity);
                using(var extra=new LobbyConnection(false,new string('B',64),"127.0.0.1","127.0.0.1",port,"",s=>s.Validate(),"Extra")) {
                    var clock=Stopwatch.StartNew();while(clock.ElapsedMilliseconds<1000 && extra.Error.Length==0){host.Poll();foreach(var c in clients)c.Poll();extra.Poll();Thread.Sleep(5);}
                    Check(!extra.Connected && !extra.State.Validated,"configured capacity rejects extra player at "+capacity);
                }
            } finally {foreach(var c in clients)c.Dispose();}
        }
    }
}
