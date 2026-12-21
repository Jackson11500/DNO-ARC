using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.Runtime;
using DnoCoop.GameAdapter;
class TestTactical
{
    static int checks;
    static void Check(bool b,string s){if(!b)throw new Exception(s);checks++;}
    static void Main(string[] args){
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{foreach(var dir in args){var path=Path.Combine(dir,new AssemblyName(e.Name).Name+".dll");if(File.Exists(path))return Assembly.LoadFrom(path);}return null;};
        try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
    }
    [MethodImpl(MethodImplOptions.NoInlining)] static void Run(string[] args)
    {
        var m=new PingWire.Mark{Epoch=51*256,Sequence=1,Player=5,X=10,Z=-20};PingWire.Mark result;
        var bytes=PingWire.Encode(m);Check(bytes.Length==25&&bytes[6]==92,"party barrier discriminator");
        Check(PingWire.Decode(bytes,out result)&&result.Player==5&&result.X==10&&result.Z==-20,"roundtrip");
        for(int i=0;i<bytes.Length;i++)Check(!PingWire.Decode(bytes.Take(i).ToArray(),out result),"truncation");
        Check(!PingWire.Decode(bytes.Concat(new byte[]{0}).ToArray(),out result),"trailing bytes");
        foreach(int i in new[]{0,1,2,3,4,5,6,7}){var bad=(byte[])bytes.Clone();bad[i]=255;Check(!PingWire.Decode(bad,out result),"header corruption");}
        foreach(float v in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity,100001}){m.X=v;Check(!PingWire.Decode(PingWire.Encode(m),out result),"invalid position");}m.X=10;
        var host=new PingWire.Ledger();host.Reset(m.Epoch);
        Check(!host.Accept(m,4,true,10,100),"spoofed sender");Check(host.Accept(m,5,true,10,100),"authenticated guest");
        Check(!host.Accept(m,5,true,12,100),"duplicate");m.Sequence=2;Check(!host.Accept(m,5,true,10.2,100),"cooldown");
        m.Sequence=3;Check(host.Accept(m,5,true,11,100),"cooldown expires");m.Sequence=4; m.Broadcast=true;
        Check(!host.Accept(m,5,true,12,100),"guest cannot broadcast");
        var client=new PingWire.Ledger();client.Reset(m.Epoch);
        Check(!client.Accept(m,1,false,12,100),"only host broadcasts");Check(client.Accept(m,0,false,12,100),"host broadcast");Check(!client.Accept(m,0,false,13,100),"no duplicate marker");
        m.Sequence++;m.X=101;Check(!client.Accept(m,0,false,14,100),"map bounds");m.X=10;m.Epoch++;Check(!client.Accept(m,0,false,14,100),"stale epoch");
        client.Reset(m.Epoch);m.Sequence=1;Check(client.Accept(m,0,false,15,100),"new epoch resets sequence");
        Check(TacticalPresentation.OfferDisband(2,1,true)&&TacticalPresentation.OfferDisband(150,150,true),"multi selection disband");
        Check(!TacticalPresentation.OfferDisband(2,0,true)&&!TacticalPresentation.OfferDisband(1,1,true)&&!TacticalPresentation.OfferDisband(3,2,false),"ineligible/mixed selection hidden");
        // Resolve every reflected member against the shipped runtime, not the helper build.
        var session=typeof(TacticalSession).Assembly.GetType("DnoCoop.Runtime.NetworkSession");
        foreach(var name in new[]{"Running","Failed","PeerUnavailable","Recovering","MapTransitionActive","ClosingSession","InCampaignNode","WorldEpoch","IsHost","AcceptsWorldInput"})Check(session.GetProperty(name)!=null,"session property "+name);
        foreach(var name in new[]{"pendingDisconnect","pendingFailure","bridge","transport","localSlot"})Check(session.GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)!=null,"session field "+name);
        int jit=0,unity=0;
        foreach(var t in new[]{typeof(PingWire),typeof(TacticalSession),typeof(TacticalPresentation),typeof(CrewBuffer)}.SelectMany(Types))foreach(var method in t.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance|BindingFlags.DeclaredOnly))
            try{RuntimeHelpers.PrepareMethod(method.MethodHandle);jit++;}catch(System.Security.SecurityException e){if(!e.Message.Contains("ECall"))throw;unity++;}
        Console.WriteLine("PASS "+checks+" tactical assertions; "+jit+" JIT; "+unity+" require Unity runtime.");
    }
    static System.Collections.Generic.IEnumerable<Type> Types(Type t){yield return t;foreach(var n in t.GetNestedTypes(BindingFlags.Public|BindingFlags.NonPublic))foreach(var x in Types(n))yield return x;}
}
