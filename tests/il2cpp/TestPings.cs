using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DnoCoop.Core;
using DnoCoop.Runtime;
using DnoCoop.Il2Cpp;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Exercise the production overlay and input reader, substituting only
    // the native method calls. No real keyboard, camera or scene is used.
    internal static partial class Native
    {
        internal static P StaticField(string type,string member)
        {
            if(type=="Unity.Collections.Allocator" && member=="Temp")return (P)2;
            if(type=="Unity.Collections.Allocator" && member=="TempJob")return (P)2804;
            if(type=="Utility.Constants" && member=="GameWorldSceneIndex")return (P)2;
            if(type=="Utility.Constants" && member=="GameUISceneIndex")return (P)3;
            if(type=="Utility.Constants" && member=="GameWorldLoaderSceneIndex")return (P)4;
            if(type=="UnityEngine.SceneManagement.LoadSceneMode")return (P)(member=="Single"?0:1);
            if(type=="Utility.EnumsStorage.WorldLoadState" && member=="ReadyToRun")return (P)27;
            if(type==SpeedType)return (P)(951+Array.IndexOf(SpeedValues,member));
            if(type=="Systems.GameStateSystems.GameState" && member=="RayState")return (P)195;
            if(type=="Systems.GameStateSystems.GameState" && member=="ResourceState")return ReadHud();
            if(type=="Utility.ResourceUtility" && member=="EntityContainer")
            {
                if(!Active.Host || Active.CurrentBoundary!=RootBoundary.Simulation)throw new Exception("guest or unfenced stock");
                ++Active.StockDirectories;
                return (P)860;
            }
            if(type==FogType)return FogField(member);
            if(member=="Temp" && type=="Unity.Collections.AllocatorManager")return (P)653;
            if(member=="UIState" && type=="Systems.GameStateSystems.GameState")return (P)620;
            if(member=="SpellsSettingSingleton" && type=="Systems.GameStateSystems.GameState")return (P)626;
            if(member=="CommonState" && type=="Systems.GameStateSystems.GameState")return (P)601;
            if(member=="PlayerInputState" && type=="Systems.InputSystems.PlayerInputSystem")return (P)602;
            throw new Exception(member);
        }
        internal static P PingField(int id,string field)
        {
            if(id==601 && field=="globalAutoRepairOn" && Active.Host)
                return (P)(((Active.ControlFlags[0]&128)!=0 ^ Active.ControlFault=="maintenance-global")?6401:6400);
            if(id==601 && field=="cellSize")return Number(2);
            if(id==601 && field=="playableMapCellSize")return Number(Active.BadBounds?-1:80);
            if(id==602)
            {
                if(field=="groundPosition")return (P)66;
                if(field=="isInsidePlayableWorld")return (P)(Active.Focus=="outside"?6400:6401);
                if(field=="isOverMinimap" || field=="isOverGui")return (P)(Active.Focus==field?6401:6400);
            }
            if(id==603)
            {
                scalar=field=="x"?Active.ProjectX:field=="y"?150:Active.Behind?-1:7;
                return (P)17;
            }
            throw new Exception(field);
        }
        internal static P NewObject(string name)
        {
            if(name=="DNO-ARC team marks")return (P)9000;
            if(name=="Mark")return (P)9001;
            if(name.StartsWith("Player mark "))return (P)(9100+int.Parse(name.Substring(12))-1);
            throw new Exception(name);
        }
        internal static P Need(P value,string label)
        {if(value==P.Zero)throw new Exception(label);return value;}
        internal static P TypeOf(string name)
        {
            switch(name)
            {
                case "Systems.GameStateSystems.UIUpdateHandler":return (P)3960;
                case PlacementSystem:return (P)3920;
                case "Systems.FightSystems.UnitCommandSystem":return (P)9910;
                case "Systems.InputSystems.PlayerInputSystem":return (P)9710;
                case "Systems.ObjectSelectionSystem":return (P)9730;
                case "Systems.GameStateSystems.UIInputHandler":return (P)9720;
                case "Systems.SceneLoadingSystem":return (P)9580;
                case "Systems.GameWorldUnloaderSystem":return (P)9770;
                case "Systems.SaveLoadSystem":return (P)SessionCapture.SystemId;
                case "Systems.GameWorldLoaderSystem":return (P)9560;
                case "Unity.Entities.EntityManager":return (P)720;
                case "Unity.Entities.Entity":return (P)721;
                case "System.Boolean":return (P)723;
                case "Unity.Entities.LinkedEntityGroup":return (P)744;
                case "Components.RawComponents.GhostCitizenReference":return (P)743;
                case "Components.RawComponents.FightComponents.UnitQueueCommand":return (P)742;
                case "Components.WallMergeGroup":return (P)724;
                case "Components.PlaceElement":return (P)741;
                case "Unity.Entities.DynamicBuffer`1":return (P)734;
                case "Systems.GameStateSystems.GameStateUpdateHandler":return (P)8940;
                case FogType:return (P)6900;
                case "TMPro.TMP_InputField":return (P)6010;
                case "UnityEngine.UI.InputField":return (P)6011;
                case "UnityEngine.RectTransform":return (P)6012;
                case "UnityEngine.UI.Image":return (P)6013;
                case "UnityEngine.Canvas":return (P)6014;
                default:throw new Exception(name);
            }
        }
        internal static void Parent(P child,P parent){}
        internal static bool Alive(P value){return value!=P.Zero;}
        internal static void SetInt(P value,string name,int v)
        {
            if(name=="set_raycastTarget" && v!=0)throw new Exception("raycaster");
            int i=(int)value-9100;
            if(i>=0 && i<6 && name=="SetActive")
            {
                if(v!=0)Active.Shown|=1<<i;
                else Active.Shown&=~(1<<i);
            }
        }
        internal static void Pair(P value,string name,float x,float y)
        {if(name=="set_anchorMax")Active.Anchor=x;}
        internal static void Color(P value,float r,float g,float b,float a)
        {if(a<=0 || a>1)throw new Exception("alpha");}
        internal static unsafe P PingStatic(string type,string name,P[] args)
        {
            switch(name)
            {
                case "get_frameCount":return Number(Active.PingFrame);
                case "GetKeyDown":
                    if(*(int*)args[0]!=106)throw new Exception("wrong key");
                    return Active.KeyJ?(P)1:P.Zero;
                case "get_current":return (P)610;
                case "get_keyboardControl":return Number(Active.Focus=="keyboard"?1:0);
                case "get_main":return Active.NoCamera?P.Zero:(P)611;
                case "get_width":return Number(800);
                case "get_height":return Number(600);
                case "Destroy":return P.Zero;
                default:throw new Exception(type+"."+name);
            }
        }
        internal static unsafe P PingCall(P obj,string name,P[] args)
        {
            switch(name)
            {
                case "get_currentSelectedGameObject":return (P)612;
                case "GetComponent":return (int)args[0]==6010 && Active.Focus=="tmp" ||
                    (int)args[0]==6011 && Active.Focus=="input"?(P)613:P.Zero;
                case "WorldToScreenPoint":
                    float* v=(float*)args[0];
                    if(Active.BadDisplay)throw new Exception("synthetic camera failure");
                    Active.Projected.Add((int)v[0]*100+(int)v[2]);
                    return (P)603;
                case "get_transform":return (P)6012;
                case "get_renderMode":return P.Zero;
                case "AddComponent":return args[0];
                default:throw new Exception(name);
            }
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        public int PingFrame=1,Shown;
        public float Anchor,ProjectX=400;
        public string Focus;
        public bool KeyJ,BadDisplay,NoCamera,Behind,BadBounds;
        public HashSet<int> Projected=new HashSet<int>();
    }

    static void PingParty(Driver[] d,CoopSession[] s,Action poll)
    {
        for(int i=0;i<d.Length;i++)
        {
            d[i].GroundX=20+i;d[i].GroundZ=-3;
            d[i].KeyJ=true;++d[i].PingFrame;
        }
        Wait(()=>d.All(p=>p.Shown==(1<<d.Length)-1),poll);
        foreach(var peer in d)
        {
            peer.KeyJ=false;
            Check(peer.Projected.SetEquals(Enumerable.Range(0,d.Length).Select(i=>(20+i)*100-3)),
                "all paused players see the same ground marks");
        }
        d[1].Behind=true;d[2].ProjectX=600;
        poll();
        Check(d[1].Shown==0 && d[2].Anchor==.75f,"behind-camera marks hidden, projection follows camera");
        d[1].Behind=false;
        poll();
        Check(d.All(p=>p.Shown==(1<<d.Length)-1) && d.All(p=>p.Applied==0 && p.LocalSteps==(p.Host?730UL:0UL)),
            "paused pings never execute commands or simulate");
        foreach(var entry in s)
        {
            // Inspect the final log only once the writer has been closed.
            entry.Dispose();
            string rows=File.ReadAllText(entry.TracePath);
            Check(rows.Contains("ping-send") && rows.Contains("ping-receive") && !rows.Contains("ping-disabled"),
                "both directions of ping traffic traced");
        }
    }

    static void PingFailures()
    {
        int pins=Native.Pins;
        var d=Native.Active=new Driver(true){GroundX=80,GroundZ=-80,KeyJ=true};
        var sent=new List<byte[]>();
        using(var host=new BattlePings(5,0,7,null,bytes=>{sent.Add(bytes);return true;}))
        {
            host.Prepare();
            foreach(string block in new[]{"tmp","input","isOverMinimap","isOverGui","keyboard","outside"})
            {
                d.Focus=block;++d.PingFrame;host.Boundary(0,true);
                Check(sent.Count==0 && d.Shown==0,"suppress J on "+block);
            }
            d.Focus=null;d.GroundX=float.NaN;++d.PingFrame;host.Boundary(0,true);
            d.GroundX=81;++d.PingFrame;host.Boundary(0,true);
            Check(sent.Count==0,"discard nonfinite and outside ground points");
            d.GroundX=80;++d.PingFrame;
            host.Boundary(0,false);
            Check(sent.Count==0,"no J while controls disabled");
            host.Boundary(0,true);host.Boundary(1,true);
            Check(sent.Count==1 && d.Shown==1,"map edge allowed only once per rendered frame");
            ++d.PingFrame;host.Boundary(1.1,true);
            ++d.PingFrame;host.Boundary(1.2,true);
            Check(sent.Count==2,"one second repeat delay");
            d.KeyJ=false;
            var m=new PingWire.Mark{Epoch=5,Sequence=1,Player=1,X=7,Z=3};
            byte[] request=PingWire.Encode(m);
            Check(!host.Receive(Channel.Control,2,request,2) && !host.Receive(Channel.World,1,request,2) &&
                !host.Receive(Channel.Control,1,sent[0],2) && !host.Receive(Channel.Control,1,request.Take(7).ToArray(),2),
                "reject spoof, wrong channel, echo and truncated mark");
            m.Epoch=4;
            Check(!host.Receive(Channel.Control,1,PingWire.Encode(m),2),"ignore previous world");
            m.Epoch=5;m.X=81;
            Check(!host.Receive(Channel.Control,1,PingWire.Encode(m),2),"map limit applies to incoming marks");
            Check(host.Receive(Channel.Control,1,request,2) && !host.Receive(Channel.Control,1,request,2),
                "accept exactly one client request");
            m.X=7;m.Sequence=2;
            Check(!host.Receive(Channel.Control,1,PingWire.Encode(m),2.5) &&
                !host.Receive(Channel.Control,1,PingWire.Encode(m),3.5),"throttled request cannot be replayed later");
            host.Boundary(3.5,true);
            PingWire.Mark echo;
            Check(d.Shown==3 && sent.Count==3 && PingWire.Decode(sent.Last(),out echo) &&
                echo.Broadcast && echo.Player==1 && echo.Sequence==1,"host echoes the accepted origin once");
            d.NoCamera=true;host.Boundary(4,true);
            Check(d.Shown==0,"hide without a camera");
            d.NoCamera=false;host.Boundary(7.2,true);
            Check(d.Shown==2,"independent wall clock expiry");
            host.Boundary(8,true);
            Check(d.Shown==0,"six seconds clears last mark while simulation stays paused");
            d.BadDisplay=true;
            m.Sequence=3;
            Check(host.Receive(Channel.Control,1,PingWire.Encode(m),9),"new guest mark after expiry");
            host.Boundary(9,true);
            m.Sequence=4;
            Check(host.Receive(Channel.Control,1,PingWire.Encode(m),10),"camera failure cannot disable forwarding");
            host.Boundary(10,true);
            Check(sent.Count==5 && d.Shown==0,"no retry loop after display failure");
        }
        d.BadDisplay=false;
        using(var peer=new BattlePings(5,2,5,null,bytes=>false))
        {
            peer.Prepare();
            Check(!peer.Receive(Channel.Control,0,sent[2],11) && !peer.Receive(Channel.Control,1,sent[0],11) &&
                peer.Receive(Channel.Control,0,sent[0],11),"guest accepts only sealed roster marks from host");
            d.KeyJ=true;++d.PingFrame;
            peer.Boundary(11,true);
            Check(d.Shown==1,"failed local transport never displays a speculative mark");
        }
        d.BadBounds=true;
        using(var bad=new BattlePings(5,0,3,null,bytes=>{sent.Add(bytes);return true;}))
        {
            bad.Prepare();bad.Boundary(12,true);
            Check(sent.Count==5,"no guessing playable size on malformed CommonState");
        }
        Check(Native.Pins==pins,"release ping objects after expiry, failure and exit");
    }
}
