using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;

namespace DnoCoop.Il2Cpp
{
    internal static partial class Native
    {
        internal static Ref AtomBoolean(bool value)
        {
            if(!value)throw new Exception("mutable buffer requested");
            return new Ref((IntPtr)6401);
        }
        internal static IntPtr LoadArray(string type,params IntPtr[] arguments)
        {
            if(type=="System.Type" && arguments.Length==1 &&
                (arguments[0]==(IntPtr)724 || arguments[0]==(IntPtr)741 || arguments[0]==(IntPtr)742 && Active.OrderAccess ||
                    arguments[0]==(IntPtr)744 && Active.LinkedRead || arguments[0]==(IntPtr)743 && Active.CrewAccess))
            {
                readingPlaces=arguments[0]==(IntPtr)741;
                return (IntPtr)735;
            }
            if(type=="System.Object" && arguments.Length==2 && arguments[1]==(IntPtr)6401 &&
                (arguments[0]==(IntPtr)708 || arguments[0]==(IntPtr)750 || arguments[0]==(IntPtr)701 && (Active.OrderAccess || Active.CrewAccess) ||
                    arguments[0]==(IntPtr)(Active.ReadingRetirement?11:2962) && Active.LinkedRead ||
                    arguments[0]==(IntPtr)11 && Active.CrewAccess && Active.Host ||
                    Active.OrderAccess && Active.IsMoveActor(arguments[0])))
            {
                readingPlaces=arguments[0]==(IntPtr)750;
                return (IntPtr)736;
            }
            throw new Exception("bad generic arguments");
        }
        internal static string Text(IntPtr value)
        {
            if(value!=(IntPtr)726)throw new Exception("bad generic name");
            return "GetBuffer";
        }

        // The first overload is GetBuffer(SystemHandle,bool). Exercising the
        // production method search ensures it cannot be chosen by arity alone.
        static unsafe IntPtr BufferCall(int v,string name,IntPtr[] args)
        {
            string fault=Active.WallFault;
            if((!Active.LinkedRead && !Active.CrewAccess && !Active.OrderAccess && (!Active.Host || Active.ReadingBuilding==0)) || Active.CurrentBoundary!=RootBoundary.Simulation)
                throw new Exception("buffer outside host access");
            switch(name)
            {
                case "GetMethods":return (IntPtr)725;
                case "get_Length":return (IntPtr)(v==725 || v==728 || v==729?2:1);
                case "GetValueImpl":
                    int i=*(int*)args[0];
                    if(v==725)return (IntPtr)(727+i*3);
                    if(v==728)return (IntPtr)(i==1?733:731);
                    if(v==729)return (IntPtr)(i==1?733:732);
                    if(v==737)return (IntPtr)(Active.LinkedRead?744:Active.CrewAccess?743:Active.OrderAccess?742:fault=="walls-buffer-type"?722:readingPlaces?741:724);
                    throw new Exception("bad buffer array");
                case "get_Name":return (IntPtr)726;
                case "get_IsGenericMethodDefinition":return (IntPtr)1;
                case "get_IsStatic":return IntPtr.Zero;
                case "get_ParameterType":return (IntPtr)(v==733?723:v==732 || fault=="walls-buffer-ambiguous"?721:722);
                case "GetParameters":return (IntPtr)(v==727?728:729);
                case "GetGenericArguments":return (IntPtr)737;
                case "get_IsGenericType":return (IntPtr)1;
                case "GetGenericTypeDefinition":return (IntPtr)734;
                case "get_ReturnType":return (IntPtr)739;
                case "get_ContainsGenericParameters":return IntPtr.Zero;
                case "MakeGenericMethod":
                    if(v!=730 || args[0]!=(IntPtr)735)throw new Exception("selected wrong overload");
                    return (IntPtr)738;
                case "Invoke":
                    if(v!=738 || args[0]!=(IntPtr)2 || args[1]!=(IntPtr)736)throw new Exception("bad buffer invoke");
                    if(Active.LinkedRead)++Active.LinkedReads;else if(Active.CrewAccess)++Active.CrewReads;else if(Active.OrderAccess)++Active.OrderReads;else ++Active.BufferReads;
                    return (IntPtr)740;
                case "GetType":return (IntPtr)739;
            }
            throw new Exception(name);
        }

        static WallLinkRecord row;
        static unsafe IntPtr BufferValue(string name,IntPtr[] args)
        {
            if(Active.LinkedRead)
            {
                if(name=="get_IsCreated")return (IntPtr)1;
                if(name=="get_Length"){if(++Active.LinkedLengths%2==0)Active.LinkedRead=false;return (IntPtr)2;}
                if(name=="get_Item")return (IntPtr)(2967+*(int*)args[0]);
                throw new Exception("unexpected linked group write");
            }
            if(Active.CrewAccess)return CrewBuffer(name);
            if(Active.OrderAccess)return OrderBuffer(name,args);
            if(readingPlaces)return PlaceBufferValue(name,args);
            var fault=Active.WallFault;
            ulong id=Active.ReadingBuilding;
            var links=Active.Links.Values.Where(l=>l.A==id || l.B==id).ToArray();
            if(name=="get_IsCreated")return (IntPtr)(fault=="walls-buffer-closed"?0:1);
            if(name=="get_Length")return (IntPtr)(fault=="walls-buffer-large"?1025:
                fault=="walls-buffer-missing"?0:links.Length);
            if(name!="get_Item")throw new Exception("write to merge group");
            int i=*(int*)args[0];
            row=links[i];
            if(fault=="walls-buffer-world")++Active.Version;
            return (IntPtr)131;
        }
        static IntPtr BufferField(int v,string name)
        {
            bool first=Active.ReadingBuilding==row.A;
            if(v==131)
            {
                if(name=="TargetEntity")return (IntPtr)715;
                if(name=="MergeEntity")return (IntPtr)716;
                if(name=="AdditionalMergeEntity")return (IntPtr)717;
            }
            if(name!="m_RawData")throw new Exception(name);
            ulong token=v==715?Active.BuildingToken(first?row.B:row.A,0):
                Active.WallModelToken(v==716?row.PrimaryId:row.SecondaryId);
            if(!first && v==715 && Active.WallFault=="walls-buffer-target")token^=1UL<<32;
            if(!first && v==716 && Active.WallFault=="walls-buffer-model")token^=1UL<<32;
            if(v==717 && Active.WallFault=="walls-buffer-extra")token=0;
            return (IntPtr)(long)token;
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        internal string WallFault;
        internal bool OpeningWalls;

        internal void AddWallPair()
        {
            for(int i=0;i<2;i++)
            {
                var b=new BuildingRecord{ObjectId=332,Orientation=1,Children=new[]{new BuildingChildState()},
                    State=new StateRecord{Id=(ulong)(57+i),X=17+i,Z=22,RotationW=1,Health=250}};
                b.MinX=b.MaxX=17+i;b.MinZ=b.MaxZ=22;
                Buildings.Add(b.State.Id,b);
                if(Host)changes.Add(new Packet{Kind=MessageKind.BuildingSpawn,Building=b});
            }
            if(!Host || WallFault=="initial-missing")return;
            // The stream may list the opposite endpoint first. The secondary
            // is at the origin with a nonempty saved rotation.
            var main=Model(WallFault=="initial-main"?18f:17.5f,1);
            main.Z=22;main.Orientation=(byte)(WallFault=="initial-orientation"?2:1);
            var other=Model(0,1);other.Z=WallFault=="initial-second"?1:0;
            bool extra=WallFault!="initial-single" && WallFault!="initial-absent";
            var p=new Packet{Kind=MessageKind.WallLink,WallLink=new WallLinkRecord{Id=710,A=58,B=57,
                PrimaryId=901,Primary=main,SecondaryId=extra?902UL:0UL,Secondary=extra?other:null}};
            ShowWall(p);
            changes.Add(p);
        }
        internal int BufferReads;
        public ulong WallModelToken(ulong id)
        {
            if(!Host)throw new Exception("guest merge buffer");
            return !Models.ContainsKey(id)?0:(1UL<<44)+id;
        }
        internal readonly Dictionary<ulong,WallLinkRecord> Links=new Dictionary<ulong,WallLinkRecord>();
        internal readonly Dictionary<ulong,WallVisualRecord> Models=new Dictionary<ulong,WallVisualRecord>();
        public bool CanLinkWalls(int a,int b){return a==332 && b==332 && WallFault!="initial-catalog";}
        public bool KnownWallVisual(int prefab){return prefab==332 && WallFault!="walls-catalog";}
        public WallVisualRecord ReadWallVisual(ulong model)
        {
            if(CurrentBoundary!=RootBoundary.Simulation || !Host && (!Replica.IsolatedAtBoundary || LocalSteps!=0))
                throw new Exception("unsafe wall read");
            WallVisualRecord value;
            if(!Models.TryGetValue(model,out value))return null;
            var copy=value.Freeze();
            if(WallFault=="walls-host-view" || WallFault=="walls-guest-view" || WallFault=="initial-view")copy.X+=1;
            return copy;
        }

        // Independent visual fixture, deliberately not using WallModelLedger.
        internal void ShowWall(Packet p)
        {
            if(p.Kind==MessageKind.WallLinkDelete)Links.Remove(p.Id);
            else
            {
                var r=p.WallLink;
                Links[r.Id]=r;
                Models[r.PrimaryId]=r.Primary.Freeze();
                if(r.SecondaryId!=0)Models[r.SecondaryId]=r.Secondary.Freeze();
            }
            foreach(var id in Models.Keys.ToArray())
                if(!Links.Values.Any(l=>l.PrimaryId==id || l.SecondaryId==id) && WallFault!="walls-orphan")
                    Models.Remove(id);
        }

        static WallVisualRecord Model(float x,byte flags)
        {
            return new WallVisualRecord{ObjectId=332,X=x,Z=9,RootFlags=flags,Children=new[]{new WallVisualChild()}};
        }
        internal void Link(ulong key,ulong a,ulong b,byte flags,bool extra)
        {
            var p=new Packet{Kind=MessageKind.WallLink,WallLink=new WallLinkRecord{Id=key,A=a,B=b,
                PrimaryId=901,Primary=Model(3,flags),SecondaryId=extra?902UL:0UL,Secondary=extra?Model(2,1):null}};
            ShowWall(p);
            changes.Add(p);
        }
        internal void Unlink(ulong id)
        {
            var p=new Packet{Kind=MessageKind.WallLinkDelete,Id=id};
            ShowWall(p);
            changes.Add(p);
        }
        void RemoveWallLinks(ulong id)
        {
            foreach(var link in Links.Values.Where(l=>l.A==id || l.B==id).ToArray())Unlink(link.Id);
        }
        internal void LoseWall(ulong id)
        {
            Buildings.Remove(id);
            changes.Add(new Packet{Kind=MessageKind.Delete,Id=id});
        }
    }

    static void FrozenWallPlay(Driver[] d,CoopSession[] s,Action poll,string fault)
    {
        var h=d[0];var g=d[1];
        foreach(var peer in d)peer.OpeningWalls=peer.OpeningBuilding=peer.Released=peer.TownTest=true;
        int slot=fault=="initial-catalog" || fault=="initial-view"?1:0;
        d[slot].WallFault=fault;
        if(fault!="initial-single" && fault!="initial-extra")
        {
            Action start=()=>Wait(()=>s.All(x=>x.Running),poll);
            if(fault=="initial-catalog")
            {
                try {start();throw new Exception("accepted mismatched wall catalog");}
                catch(InvalidDataException error)
                {
                    Check(error.Message=="Invalid frozen wall" && g.Stopped==1 && g.Loads==0,
                        "guest rejects incompatible wall pair before native loading");
                }
            }
            else Abort(start,d[slot],fault);
            string log=File.ReadAllText(s[slot].TracePath);
            string phase=fault=="initial-catalog"?"map-wall":fault=="initial-view"?"readback":
                fault=="initial-missing"?"opening-count":fault=="initial-main" || fault=="initial-orientation"?
                "opening-primary":"opening-secondary";
            Check(log.Contains(phase) && !log.Contains("town-ready") && g.LocalSteps==0 &&
                d.All(p=>p.TownWrites==0 && p.Stock[1]==50) && (fault=="initial-view" || g.UiRevision==0),
                "invalid frozen link stops before gameplay "+fault);
            return;
        }
        Wait(()=>s.All(x=>x.Running),poll);
        Check(d.All(p=>p.Paused && p.Links.Count==1 && p.Models.Count==(fault=="initial-single"?1:2) &&
            p.Models[901].X==17.5f && p.Models[901].Orientation==1 && p.Stock[1]==50) &&
            h.BufferReads==2 && g.BufferReads==0,"first town revision retains reversed edge and poses "+fault);
        Click(g,g.Input("BuildingDestroyCommand",57),poll);
        Wait(()=>d.All(p=>p.Buildings.Count==1 && p.Stock[1]==56),poll);
        Check(d.All(p=>p.Links.Count==0 && p.Models.Count==0 && p.Buildings.ContainsKey(58)) &&
            g.LocalSteps==0 && g.TownWrites==0,"guest dismantles an original wall for one refund "+fault);
        foreach(var session in s)session.Dispose();
        Check(s.All(x=>File.ReadAllText(x.TracePath).Contains("frozen-walls-verified")),"both opening wall checks logged");
    }

    static void LinkPlay(Driver[] d,CoopSession[] s,Action poll,string fault)
    {
        var h=d[0];var g=d[1];
        foreach(var p in d)p.TownTest=true;
        var items=Click(g,Wall(g,2,3,4),poll).BuildItems;
        ulong a=items[0].Entity,b=items[1].Entity,c=items[2].Entity;
        Wait(()=>d.All(p=>p.Buildings.Count==3 && p.Stock[1]==14),poll);
        bool remote=fault=="walls-catalog" || fault=="walls-guest-view" || fault=="walls-orphan";
        int slot=remote?1:0;
        d[slot].WallFault=fault;
        h.Link(710,a,b,1,true);
        switch(fault)
        {
            case "walls-endpoints":h.Link(711,b,9999,1,false);break;
            case "walls-duplicate":h.Link(710,a,b,1,true);break;
            case "walls-edge":h.Link(711,b,a,1,false);break;
            case "walls-snapshot":h.Link(711,b,c,2,false);break;
            case "walls-unknown":h.Unlink(712);break;
            case "walls-dangling":
            case "walls-redirect":
            case "walls-reuse":
            case "walls-orphan":
                Wait(()=>g.Links.Count==1,poll);
                if(fault=="walls-dangling")h.LoseWall(a);
                else if(fault=="walls-redirect")h.Link(710,b,c,1,true);
                else
                {
                    h.Unlink(710);
                    if(fault=="walls-reuse")
                    {
                        Wait(()=>g.Links.Count==0,poll);
                        h.Link(710,a,b,1,true);
                    }
                }
                break;
        }
        if(fault!="walls")
        {
            Abort(()=>Wait(()=>d[slot].Stopped>0,poll),d[slot],fault);
            string log=File.ReadAllText(s[slot].TracePath);
            bool buffer=fault.StartsWith("walls-buffer-",StringComparison.Ordinal);
            Check((buffer?log.Contains("wall-buffer-failed") && h.ReadingBuilding==0:
                log.Contains("wall-failed") && log.Contains("wall-link")) && g.LocalSteps==0 &&
                g.TownWrites==0 && g.Stock[1]==14,"bad wall state cannot settle, spend or run locally "+fault);
            return;
        }

        h.Link(711,b,c,1,false);
        Wait(()=>d.All(p=>p.Links.Count==2 && p.Models.Count==2),poll);
        Check(d.All(p=>p.Models[901].RootFlags==1 && p.Models.ContainsKey(902)),
            "two links share the same primary and keep a separate secondary");
        h.Link(710,a,b,2,false);
        Wait(()=>d.All(p=>p.Models.Count==1 && p.Models[901].RootFlags==2),poll);
        Check(d.All(p=>p.Links.Count==2 && p.Stock[1]==14),"visual refresh does not change resource accounting");
        Click(d[2],d[2].Input("BuildingDestroyCommand",a),poll);
        Wait(()=>d.All(p=>p.Links.Count==1 && p.Stock[1]==26),poll);
        Check(d.All(p=>p.Models.Count==1 && p.Models[901].RootFlags==2 && p.Links.ContainsKey(711)),
            "teammate removes the refreshed segment and its neighbour retains the current shared model");
        Click(h,h.Input("BuildingDestroyCommand",b),poll);
        Wait(()=>d.All(p=>p.Models.Count==0 && p.Stock[1]==38),poll);
        Check(d.All(p=>p.Links.Count==0 && p.Buildings.Count==1 && p.Buildings.ContainsKey(c) && p.Paused)
            && d.Skip(1).All(p=>p.LocalSteps==0 && p.TownWrites==0),"last link releases once while paused");
        Check(h.BufferReads>=6 && d.Skip(1).All(p=>p.BufferReads==0),"only host reads live merge buffers");
        foreach(var session in s)session.Dispose();
        Check(File.ReadAllText(s[0].TracePath).Contains("wall-publish") &&
            File.ReadAllText(s[2].TracePath).Contains("wall-apply"),"wall model lifecycle logged on both sides");
    }
}
