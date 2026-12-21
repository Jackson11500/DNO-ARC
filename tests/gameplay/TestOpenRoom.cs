using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Threading;
using System.Reflection;
using DnoCoop.Core;
using DnoCoop.Transport;
class TestOpenRoom {
    static int checks;static Type settings;
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;Console.WriteLine("PASS "+message);}
    static object Call(string name,params object[] args){try{return settings.GetMethod(name).Invoke(null,args);}catch(TargetInvocationException e){throw e.InnerException;}}
    static void Reject(Action action,string message){bool bad=false;try{action();}catch(ArgumentException){bad=true;}catch(IOException){bad=true;}catch(InvalidDataException){bad=true;}Check(bad,message);}
    static int Port(){using(var s=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp)){s.Bind(new IPEndPoint(IPAddress.Loopback,0));return ((IPEndPoint)s.LocalEndPoint).Port;}}
    static void Poll(Action poll,Func<bool> done,int timeout=4000){var sw=Stopwatch.StartNew();while(!done()&&sw.ElapsedMilliseconds<timeout){poll();Thread.Sleep(5);}}
    static void Room(bool party,bool require,string hostCode,string clientCode,bool expected,bool badBuild=false,bool closed=false){
        UdpTransport.ConfiguredRequireJoinCode=require;UdpTransport.ConfiguredMaxPlayers=3;int port=Port();
        using(var host=new LobbyConnection(true,new string('A',64),"127.0.0.1","",port,hostCode,s=>s.Validate(),"Host",party)){
            UdpTransport.ConfiguredRequireJoinCode=!require;
            if(closed){var t=(UdpTransport)typeof(LobbyConnection).GetField("transport",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(host);t.AllowIncoming=false;}
            using(var client=new LobbyConnection(false,new string(badBuild?'B':'A',64),"127.0.0.1","127.0.0.1",port,clientCode,s=>s.Validate(),"Guest")){
                Poll(()=>{host.Poll();client.Poll();},()=>(client.State.Validated&&(!expected||host.State.Validated))||client.Error.Length>0,expected?4000:1000);
                Check(client.State.Validated==expected,"join party="+party+" required="+require+" hostTokenLength="+hostCode.Length+" clientTokenLength="+clientCode.Length+" badBuild="+badBuild+" closed="+closed+" expected="+expected);
                if(expected)Check(host.State.Validated,"host fingerprint accepted on custom UDP port "+port);
            }
        }
    }
    static void Reconnect(){
        UdpTransport.ConfiguredRequireJoinCode=false;int port=Port();
        using(var host=new UdpTransport(true))using(var client=new UdpTransport()){
            host.StartHost("127.0.0.1",port,"123456");client.Connect("127.0.0.1","127.0.0.1",port,"");
            Poll(()=>{host.Poll(5);client.Poll(5);},()=>client.Connected&&host.PartyCount==1);
            Check(client.Connected&&host.PartyCount==1,"empty-token transport initial connection");
            host.RemoveMember(1);Poll(()=>{host.Poll(5);client.Poll(5);},()=>!client.Connected&&host.PartyCount==0);
            Check(!client.Connected&&host.PartyCount==0,"transport disconnection observed");
            client.Reconnect();Poll(()=>{host.Poll(5);client.Poll(5);},()=>client.Connected&&host.PartyCount==1);
            Check(client.Connected&&host.PartyCount==1,"transport reconnect reuses empty token successfully");
            using(var occupied=new UdpTransport(true))Reject(()=>occupied.StartHost("127.0.0.1",port,"123456"),"occupied host port rejected");
        }
    }
    static void Main(string[] args){try{Run(args);Console.WriteLine("ALL "+checks+" OPEN-ROOM CHECKS PASSED");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run(string[] args){
        settings=Assembly.LoadFrom(args[0]).GetType("DnoCoop.Runtime.OpenRoomSettings",true);string root=args[1];Directory.CreateDirectory(root);
        Check(!(bool)Call("RequireJoinCode",root),"missing setting defaults to no room-code requirement");
        foreach(bool require in new[]{true,false}){File.WriteAllText(Path.Combine(root,"DnoCoop.Room.cfg"),"[Room]\nMaxPlayers=4\nRequireJoinCode="+require);Check((bool)Call("RequireJoinCode",root)==require,"require-code config "+require);}
        File.WriteAllText(Path.Combine(root,"DnoCoop.Room.cfg"),"[Room]\nRequireJoinCode=maybe");Reject(()=>Call("RequireJoinCode",root),"invalid boolean rejected");
        File.WriteAllText(Path.Combine(root,"DnoCoop.Room.cfg"),"[Room]\nRequireJoinCode=true\nRequireJoinCode=false");Reject(()=>Call("RequireJoinCode",root),"duplicate boolean rejected");
        Check((string)Call("LoadHostPort",root)=="27180","new host defaults to 27180");
        Call("SaveHostPort",root," 027199 ");Check((string)Call("LoadHostPort",root)=="27199","host port persists and normalizes");
        foreach(string invalid in new[]{"","0","65536","abc"}){Reject(()=>Call("Port",invalid),"invalid port "+invalid);Call("SaveHostPort",root,invalid);}
        Check((string)Call("LoadHostPort",root)=="27199","invalid host edit preserves previous valid port");
        File.WriteAllText(Path.Combine(root,"DnoCoop.Host.ini"),"Port=bad");Check((string)Call("LoadHostPort",root)=="27180","corrupt host history uses default");
        Call("SaveHostPort",root,"65535");Check((string)Call("LoadHostPort",root)=="65535","highest valid port persists");
        string template="serverPort = 27280\r\nlocalPort = 27180\r\nremotePort = 31001\r\n";
        string rewritten=(string)Call("RewriteTunnel",template,"29123");Check(rewritten.Contains("localPort = 29123")&&rewritten.Contains("remotePort = 31001")&&rewritten.Contains("serverPort = 27280"),"FRP local port changes independently of allocated remote port");
        Reject(()=>Call("RewriteTunnel","remotePort = 27180","29123"),"missing tunnel local port rejected");
        Reject(()=>Call("RewriteTunnel","localPort = 1\nlocalPort = 2","29123"),"multiple tunnel local ports rejected");
        foreach(bool party in new[]{false,true}){
            Room(party,false,"123456","",true);Room(party,false,"123456","654321",true);
            Room(party,true,"123456","",false);Room(party,true,"123456","654321",false);Room(party,true,"123456","123456",true);
            Room(party,false,new string('A',64),"",false);Room(party,false,new string('A',64),new string('B',64),false);Room(party,false,new string('A',64),new string('A',64),true);
            Room(party,false,"123456","",false,true);Room(party,false,"123456","",false,false,true);
        }
        Reconnect();
    }
}
