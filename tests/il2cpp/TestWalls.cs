using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        internal string WallFault;
        internal readonly Dictionary<ulong,WallLinkRecord> Links=new Dictionary<ulong,WallLinkRecord>();
        internal readonly Dictionary<ulong,WallVisualRecord> Models=new Dictionary<ulong,WallVisualRecord>();
        public bool CanLinkWalls(int a,int b){return a==332 && b==332;}
        public bool KnownWallVisual(int prefab){return prefab==332 && WallFault!="walls-catalog";}
        public WallVisualRecord ReadWallVisual(ulong model)
        {
            if(CurrentBoundary!=RootBoundary.Simulation || !Host && (!Replica.IsolatedAtBoundary || LocalSteps!=0))
                throw new Exception("unsafe wall read");
            WallVisualRecord value;
            if(!Models.TryGetValue(model,out value))return null;
            var copy=value.Freeze();
            if(WallFault=="walls-host-view" || WallFault=="walls-guest-view")copy.X+=1;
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
            Check(log.Contains("wall-failed") && log.Contains("wall-link") && g.LocalSteps==0 &&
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
        foreach(var session in s)session.Dispose();
        Check(File.ReadAllText(s[0].TracePath).Contains("wall-publish") &&
            File.ReadAllText(s[2].TracePath).Contains("wall-apply"),"wall model lifecycle logged on both sides");
    }
}
