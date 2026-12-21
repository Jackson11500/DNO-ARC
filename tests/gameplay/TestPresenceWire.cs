using System;
using System.IO;
using System.Linq;
using System.Reflection;
using DnoCoop.Runtime;
class TestPresenceWire
{
    static int checks;
    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks++; }
    static PresenceWire.Packet Sample(byte slot, ulong token, uint sequence)
    { return new PresenceWire.Packet { Kind = PresenceWire.Sample, Epoch = 456, Sequence = sequence, Player = slot, Token = token, Flags = 3, Coordinates = new float[] { 1, 2, -10, -20, 10, -20, 30, 20, -30, 20 } }; }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { foreach (string dir in args) { string path = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll"); if (File.Exists(path)) return Assembly.LoadFrom(path); } return null; };
        try { Run(); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] static void Run()
    {
        PresenceWire.Packet decoded = null;
        var packets = new[] {
            Sample(5, 90, 1),
            new PresenceWire.Packet {Kind=PresenceWire.Hello,Epoch=456,Sequence=2,Player=5,Token=90,Name="名字五"},
            new PresenceWire.Packet {Kind=PresenceWire.Roster,Epoch=456,Sequence=3,Player=0,Token=80,Broadcast=true,Mask=63,Names=Enumerable.Range(0,6).Select(i=>new string('中',24)).ToArray(),Latencies=new[]{0,-1,25,90,800,60000},Tokens=new ulong[]{80,81,82,83,84,90}},
            new PresenceWire.Packet {Kind=PresenceWire.Probe,Epoch=456,Sequence=4,Player=5,Token=80,Broadcast=true},
            new PresenceWire.Packet {Kind=PresenceWire.Echo,Epoch=456,Sequence=4,Player=5,Token=80}};
        foreach (var packet in packets)
        {
            var bytes = PresenceWire.Encode(packet);
            Check(bytes.Length < 1000 && PresenceWire.Decode(bytes, out decoded), "bounded wire roundtrip");
            Check(decoded.Kind == packet.Kind && decoded.Player == packet.Player && decoded.Token == packet.Token, "identity preserved");
            if (packet.Kind == PresenceWire.Roster) Check(decoded.Tokens.SequenceEqual(packet.Tokens) && decoded.Names.SequenceEqual(packet.Names) && decoded.Latencies.SequenceEqual(packet.Latencies), "authoritative roster preserves exact generation and RTT");
            for (int i = 0; i < bytes.Length; i++) Check(!PresenceWire.Decode(bytes.Take(i).ToArray(), out decoded), "every truncated frame rejected");
            Check(!PresenceWire.Decode(bytes.Concat(new byte[1]).ToArray(), out decoded), "trailing bytes rejected");
        }
        Check(!PresenceWire.IsPresence(new byte[]{1,2,3,4}), "unrelated protocol remains separate");
        foreach (string raw in new[]{"<b>名字</b>", new string('中',100), "\n\r\t", "a\uD800b", ""})
        { var clean = PresenceWire.DisplayName(raw); Check(clean.Length > 0 && PresenceWire.NameValid(clean), "profile names cannot break sending"); }
        Check(PresenceWire.DisplayName("玩家\uD83D\uDE00") == "玩家\uD83D\uDE00", "valid emoji nickname preserved");
        var sample = Sample(5, 90, 1);
        Check(PresenceWire.Source(sample,456,5,true), "authenticated own slot");
        Check(!PresenceWire.Source(sample,456,4,true) && !PresenceWire.Source(sample,455,5,true), "spoof and epoch reject");
        sample.Broadcast=true;
        Check(!PresenceWire.Source(sample,456,5,true) && PresenceWire.Source(sample,456,0,false), "only host can broadcast");
        Check(!PresenceWire.Source(packets[2],456,5,true) && !PresenceWire.Source(packets[2],456,1,false), "guest cannot inject roster");
        foreach (float invalid in new[]{float.NaN,float.NegativeInfinity,float.PositiveInfinity,100001f})
        { var p=Sample(5,90,1); p.Coordinates[0]=invalid; Check(!PresenceWire.CoordinatesValid(p.Coordinates,3,100),"invalid coordinate rejected"); }
        var camera=Sample(5,90,1); camera.Coordinates[2]=250; Check(PresenceWire.CoordinatesValid(camera.Coordinates,3,100),"off-map camera corner retained");
        camera.Coordinates[0]=101;Check(!PresenceWire.CoordinatesValid(camera.Coordinates,3,100),"cursor stays in map");
        var hostLedger=new PresenceWire.Ledger();var guestLedger=new PresenceWire.Ledger();
        Check(!hostLedger.Accept(sample,true,1,100) && !guestLedger.Accept(sample,false,1,100),"sample cannot introduce a generation");
        hostLedger.Identify(5,90);guestLedger.Identify(5,90);
        Check(hostLedger.Accept(sample,true,1,100) && guestLedger.Accept(sample,false,1,100),"identified sample accepted");
        Check(!hostLedger.Accept(sample,true,2,100),"duplicate rejected");
        sample.Sequence=2;Check(!hostLedger.Accept(sample,true,1.01,100),"host rate bounds authenticated peer");
        sample.Sequence=3;Check(hostLedger.Accept(sample,true,1.11,100),"later sample accepted");
        guestLedger.Identify(5,100);hostLedger.Identify(5,100);
        Check(!guestLedger.Accept(sample,false,2,100) && !hostLedger.Accept(sample,true,2,100),"old occupant delayed sample cannot revive");
        sample.Token=100;sample.Sequence=1;
        Check(guestLedger.Accept(sample,false,2,100) && hostLedger.Accept(sample,true,2,100),"new occupant sequence starts independently");
        guestLedger.Clear(5);Check(!guestLedger.Accept(sample,false,3,100),"disconnected occupant requires new authoritative roster");
        int jit=0,unity=0;
        foreach(var method in typeof(PresenceSession).GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.DeclaredOnly))
        {
            try {System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(method.MethodHandle);jit++;}
            catch(System.Security.SecurityException e){if(!e.Message.Contains("ECall"))throw;unity++;}
        }
        Console.WriteLine("PASS Presence wire: "+checks+" framing, six-slot identity, UTF8, camera bounds, authority, rate, disconnect/rejoin assertions; "+jit+" session JIT, "+unity+" Unity ECall boundaries (not game execution).");
    }
}
