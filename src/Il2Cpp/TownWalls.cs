using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class TownSession
    {
        readonly Dictionary<ulong,WallLinkRecord> walls=new Dictionary<ulong,WallLinkRecord>();
        readonly Dictionary<ulong,int> wallDegree=new Dictionary<ulong,int>();
        readonly HashSet<Tuple<ulong,ulong>> wallEdges=new HashSet<Tuple<ulong,ulong>>();
        readonly WallModelLedger wallModels=new WallModelLedger();
        readonly HashSet<ulong> wallHistory=new HashSet<ulong>();

        static Tuple<ulong,ulong> Edge(WallLinkRecord link)
        {
            return Tuple.Create(Math.Min(link.A,link.B),Math.Max(link.A,link.B));
        }

        void WallCheck(bool ok,string phase,ulong id)
        {
            if(ok)return;
            trace.Event("wall-failed",new {revision=revision+1,phase,id});
            throw new InvalidOperationException("Wall link mismatch");
        }

        void Degree(ulong id,int delta)
        {
            int n;
            wallDegree.TryGetValue(id,out n);
            n+=delta;
            WallCheck(n>=0 && n<=WallLinkRecord.MaxLinksPerBuilding,"degree",id);
            if(n==0)wallDegree.Remove(id);
            else wallDegree[id]=n;
        }

        void ObserveWall(ulong id,WallVisualRecord visual,WallLinkRecord old,ulong version,HashSet<ulong> changed)
        {
            if(id==0)return;
            WallCheck(visual!=null && world.KnownWallVisual(visual.ObjectId),"model",id);
            bool acquire=old==null || (old.PrimaryId!=id && old.SecondaryId!=id);
            try { wallModels.Observe(id,version,visual,acquire); }
            catch(InvalidDataException){WallCheck(false,"snapshot",id);throw;}
            changed.Add(id);
        }

        void DropWall(ulong id,WallLinkRecord current,HashSet<ulong> changed)
        {
            if(id==0 || (current!=null && (current.PrimaryId==id || current.SecondaryId==id)))return;
            WallCheck(wallModels.Contains(id) && wallModels[id].References>0,"reference",id);
            wallModels.Release(id);
            changed.Add(id);
        }

        // Walk only changed records. Retire old edges first, since the same
        // revision can replace a wall segment and reconnect both neighbours.
        HashSet<ulong> ValidateWalls(Packet[] changes,ulong next)
        {
            HashSet<ulong> touched=null,seen=null;
            foreach(var p in changes)
            {
                if(p.Kind!=MessageKind.WallLink && p.Kind!=MessageKind.WallLinkDelete)continue;
                if(touched==null){touched=new HashSet<ulong>();seen=new HashSet<ulong>();}
                bool remove=p.Kind==MessageKind.WallLinkDelete;
                ulong id=remove?p.Id:p.WallLink.Id;
                WallCheck(seen.Add(id),"duplicate",id);
                if(!remove)continue;
                WallCheck(next>1 && walls.ContainsKey(id),"unknown",id);
                var old=walls[id];
                walls.Remove(id);
                WallCheck(wallEdges.Remove(Edge(old)),"retire",id);
                Degree(old.A,-1);
                Degree(old.B,-1);
                DropWall(old.PrimaryId,null,touched);
                DropWall(old.SecondaryId,null,touched);
            }
            foreach(var p in changes)
            {
                if(p.Kind==MessageKind.Delete)
                    WallCheck(!wallDegree.ContainsKey(p.Id),"dangling",p.Id);
                if(p.Kind!=MessageKind.WallLink)continue;
                var link=p.WallLink;
                WallCheck(buildings.ContainsKey(link.A) && buildings.ContainsKey(link.B) &&
                    world.CanLinkWalls(buildings[link.A],buildings[link.B]),"endpoints",link.Id);
                WallLinkRecord old;
                if(walls.TryGetValue(link.Id,out old))
                {
                    WallCheck(old.A==link.A && old.B==link.B,"redirect",link.Id);
                    DropWall(old.PrimaryId,link,touched);
                    DropWall(old.SecondaryId,link,touched);
                }
                else
                {
                    WallCheck(walls.Count<WallLinkRecord.MaxLinks && wallHistory.Count<WallModelLedger.MaxHistory &&
                        wallHistory.Add(link.Id) && wallEdges.Add(Edge(link)),"edge",link.Id);
                    Degree(link.A,1);
                    Degree(link.B,1);
                }
                ObserveWall(link.PrimaryId,link.Primary,old,next,touched);
                ObserveWall(link.SecondaryId,link.Secondary,old,next,touched);
                walls[link.Id]=link;
            }
            return touched;
        }

        void VerifyWalls(Packet[] changes,HashSet<ulong> touched,ulong next)
        {
            if(touched==null)return;
            int updated=0,removed=0;
            foreach(var p in changes)
            {
                if(p.Kind==MessageKind.WallLink)
                {
                    var link=p.WallLink;
                    WallCheck(Live(link.A) && Live(link.B),"binding",link.Id);
                    ++updated;
                }
                if(p.Kind==MessageKind.WallLinkDelete)++removed;
            }
            foreach(var id in touched)
            {
                var actual=world.ReadWallVisual(id);
                WallCheck(wallModels[id].References>0?actual!=null && wallModels[id].State.Same(actual):actual==null,
                    "readback",id);
            }
            if(trace.Sample(21))trace.Event(host?"wall-publish":"wall-apply",new {revision=next,
                updated,removed,links=walls.Count,models=wallModels.ActiveCount,verified=touched.Count});
        }
    }
}
