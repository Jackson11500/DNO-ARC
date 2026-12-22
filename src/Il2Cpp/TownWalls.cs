using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class TownSession
    {
        List<WorldTransfer.Wall> initialWalls;
        readonly Dictionary<ulong,WallLinkRecord> walls=new Dictionary<ulong,WallLinkRecord>();
        readonly Dictionary<ulong,int> wallDegree=new Dictionary<ulong,int>();
        readonly Dictionary<Tuple<ulong,ulong>,ulong> wallEdges=new Dictionary<Tuple<ulong,ulong>,ulong>();
        readonly HashSet<ulong> wallOwners=new HashSet<ulong>();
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

        // Link and model ids are assigned after the map freezes. Match by
        // undirected endpoints before a replica presents the first revision.
        void MatchFrozenWalls()
        {
            WallCheck(initialWalls!=null && walls.Count==initialWalls.Count,"opening-count",0);
            foreach(var saved in initialWalls)
            {
                ulong id;
                var key=Tuple.Create((ulong)Math.Min(saved.A,saved.B),(ulong)Math.Max(saved.A,saved.B));
                WallCheck(wallEdges.TryGetValue(key,out id),"opening-edge",(ulong)saved.A);
                var current=walls[id];
                var main=current.Primary;
                WallCheck(main!=null && main.X==saved.X && main.Z==saved.Z &&
                    main.Orientation==saved.Orientation,"opening-primary",id);
                var other=current.Secondary;
                WallCheck(saved.Extra==(current.SecondaryId!=0) && saved.Extra==(other!=null) &&
                    (!saved.Extra || other.X==saved.ExtraX && other.Z==saved.ExtraZ &&
                    other.Orientation==saved.ExtraOrientation),"opening-secondary",id);
            }
            if(initialWalls.Count!=0)trace.Event("frozen-walls-verified",new {links=walls.Count,models=wallModels.ActiveCount});
            initialWalls=null;
        }

        // Walk only changed records. Retire old edges first, since the same
        // revision can replace a wall segment and reconnect both neighbours.
        HashSet<ulong> ValidateWalls(Packet[] changes,ulong next)
        {
            wallOwners.Clear();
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
                wallOwners.Add(old.A);
                wallOwners.Add(old.B);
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
                        wallHistory.Add(link.Id) && wallEdges.TryAdd(Edge(link),link.Id),"edge",link.Id);
                    Degree(link.A,1);
                    Degree(link.B,1);
                }
                ObserveWall(link.PrimaryId,link.Primary,old,next,touched);
                ObserveWall(link.SecondaryId,link.Secondary,old,next,touched);
                wallOwners.Add(link.A);
                wallOwners.Add(link.B);
                walls[link.Id]=link;
            }
            if(next==1)MatchFrozenWalls();
            return touched;
        }

        void VerifyWallGraph(ulong next)
        {
            if(!host)return;
            var visited=new HashSet<ulong>();
            foreach(ulong owner in wallOwners)
            {
                if(!buildings.ContainsKey(owner))continue;
                WallCheck(Live(owner),"owner",owner);
                visited.Clear();
                int degree;
                wallDegree.TryGetValue(owner,out degree);
                try
                {
                    units.VerifyWall(world,owner,tokens[owner],degree,(target,primary,secondary)=>{
                        ulong other=units.LocalId(target);
                        WallCheck(other!=0 && visited.Add(other) && Live(other),"neighbour",owner);
                        var pair=Tuple.Create(Math.Min(owner,other),Math.Max(owner,other));
                        ulong key;
                        WallCheck(wallEdges.TryGetValue(pair,out key),"native-edge",owner);
                        var link=walls[key];
                        WallCheck(units.LocalId(primary)==0 && units.LocalId(secondary)==0 &&
                            world.WallModelToken(link.PrimaryId)==primary &&
                            (link.SecondaryId==0 ? secondary==0 : secondary!=0 &&
                                world.WallModelToken(link.SecondaryId)==secondary),"native-model",key);
                    });
                    WallCheck(visited.Count==degree,"native-degree",owner);
                }
                catch
                {
                    trace.Event("wall-buffer-failed",new {revision=next,owner,degree,observed=visited.Count});
                    throw;
                }
            }
        }

        void VerifyWalls(Packet[] changes,HashSet<ulong> touched,ulong next)
        {
            if(touched==null)return;
            VerifyWallGraph(next);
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
