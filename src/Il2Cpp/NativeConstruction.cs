using System;
using System.Collections.Generic;
using System.Diagnostics;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class TownSession
    {
        struct PlacedSite
        {
            internal ulong Token;
            internal int Prefab;
            internal LinkedListNode<BuildingRecord> Sample;
        }
        readonly Dictionary<ulong,PlacedSite> placedSites=new Dictionary<ulong,PlacedSite>();
        // These are the host's owned, decoded snapshots. Never retain a borrowed
        // producer record, a send buffer or a box from the entity manager.
        readonly LinkedList<BuildingRecord> siteSamples=new LinkedList<BuildingRecord>();
        ulong sampledTick;
        double nextSites,siteDeadline;
        int pauseSites;
        ulong siteTick;

        // The unit pause snapshot is sent on Control, which can overtake
        // World. Hold it until this last building sweep and its receipts.
        internal void PauseConstructions(ulong tick,double now)
        {
            Require(host && pauseSites==0);
            siteTick=tick;
            pauseSites=siteSamples.Count;
            siteDeadline=now+60;
            if(pauseSites>0 && trace.Sample(45))trace.Event("construction-pause",new {tick,revision,count=pauseSites});
        }

        // Combat damage and repairs can change Health without a TownChanged
        // notification. Rotate through a bounded slice once per live interval.
        // A missing change event is never evidence of a birth or a deletion.
        void PollConstructions(ulong tick,double now)
        {
            bool final=pauseSites>0;
            if(final && (tick!=siteTick || now>siteDeadline))
            {
                trace.Event("construction-pause-failed",new {tick,revision,siteTick,pauseSites});
                throw new InvalidOperationException("Construction pause lost");
            }
            if(siteSamples.Count==0){sampledTick=tick;pauseSites=0;return;}
            if(!final && (tick==sampledTick || now<nextSites) || world.TownChanged)return;
            sampledTick=tick;
            const int budget=8;
            nextSites=now+Math.Max(.05,.5/Math.Ceiling((double)siteSamples.Count/budget));
            int count=Math.Min(budget,siteSamples.Count);
            if(final)count=Math.Min(count,pauseSites);
            int? fence=null;
            List<BuildingRecord> changed=null;
            var timer=Stopwatch.StartNew();
            for(int i=0;i<count;i++)
            {
                var node=siteSamples.First;
                siteSamples.RemoveFirst();
                siteSamples.AddLast(node);
                var site=node.Value;
                var known=placedSites[site.State.Id];
                Require(known.Sample==node && known.Prefab==site.ObjectId);
                var state=units.ReadConstruction(world,site,known.Token,false,true,ref fence);
                if(state.Health==site.State.Health)continue;
                if(changed==null)changed=new List<BuildingRecord>();
                changed.Add(site);
            }
            if(world.TownChanged)
            {
                if(final)pauseSites=siteSamples.Count;
                return;
            }
            if(changed!=null)
            {
                // Recheck the exact roots and stock in the ordinary transaction.
                // Never quote, execute, respawn or refund during a refresh.
                Publish(false,refresh:changed);
                if(changed.Count==0)
                {
                    if(final)pauseSites=siteSamples.Count;
                    return;
                }
                if(trace.Sample(44))trace.Event("construction-poll",new {tick,revision,count,final,
                    changed=changed.Count,ms=timer.ElapsedMilliseconds});
            }
            if(final)
            {
                pauseSites-=count;
                if(pauseSites==0 && trace.Sample(45))
                    trace.Event("construction-pause-sampled",new {tick,revision});
            }
        }

        // Only roots we instantiated can take the direct removal path.
        // The port still owns complex linked groups and opening entities.
        bool RemoveConstruction(ulong id,ulong version)
        {
            PlacedSite site;
            if(!placedSites.TryGetValue(id,out site))return false;
            return units.RemoveConstruction(world,id,site.Token,site.Prefab,version);
        }

        void CheckRemovedSite(ulong id,ulong version)
        {
            if(!placedSites.ContainsKey(id))return;
            if(world.BuildingToken(id,0)!=0)
            {
                trace.Event("construction-still-bound",new {id,version});
                throw new InvalidOperationException("Construction target still bound");
            }
            units.ReleaseConstruction(world,id,placedSites[id].Token,version);
            var node=placedSites[id].Sample;
            if(node!=null)siteSamples.Remove(node);
            placedSites.Remove(id);
        }

        bool OrdinarySite(BuildingRecord site)
        {
            int count;
            return site.Flags==1 && site.Gate.Flags==0 && !world.IsSection(site.ObjectId) &&
                world.FarmFieldPrefab(site.ObjectId,out count)==0 && count==0;
        }

        // CaptureTown supplies the change list, not the final display values.
        // Work on owned packet copies after its iterator has closed. Do not
        // enqueue any part of the batch until every root and stock rechecks.
        void SampleConstructions(ulong version,Packet[] updates,List<byte[]> frames)
        {
            int? fence=null;
            for(int i=0;i<updates.Length;++i)
            {
                var p=updates[i];
                bool fresh=p.Kind==MessageKind.BuildingSpawn;
                if(!fresh && p.Kind!=MessageKind.Building)continue;
                var site=p.Building;
                ulong id=site.State.Id;
                float height;
                if(openingHeights.TryGetValue(id,out height))
                {
                    // Preserve the verified native altitude across town
                    // refreshes, without mutating a borrowed producer record.
                    site.State.Y=height;
                    frames[i]=Protocol.Encode(p,6);
                    continue;
                }
                if(version==1)continue;
                PlacedSite known;
                if(fresh)
                {
                    if(!OrdinarySite(site))continue;
                    Require(!reserved.Contains(id) && !tokens.ContainsKey(id) && world.KnownBuilding(site.ObjectId));
                    known=new PlacedSite{Token=world.BuildingToken(id,site.ObjectId),Prefab=site.ObjectId};
                }
                else if(!placedSites.TryGetValue(id,out known))continue;
                Require(known.Prefab==site.ObjectId && site.State.Version==version);
                site.State=units.ReadConstruction(world,site,known.Token,fresh,false,ref fence);
                frames[i]=Protocol.Encode(p,6);
                if(fresh)
                {
                    tokens.Add(id,known.Token);
                    known.Sample=siteSamples.AddLast(site);
                    placedSites.Add(id,known);
                }
                else known.Sample.Value=site;
            }
        }

        // Only fresh, ordinary construction. The opening already has local
        // entities. Fields, sections and replacements use their own batches.
        bool PlaceConstruction(BuildingRecord site,ulong version)
        {
            if(!OrdinarySite(site))return false;
            ulong id=site.State.Id;
            if(host || !created.Contains(id) || site.State.Version!=version || tokens.ContainsKey(id) ||
                world.BuildingToken(id,0)!=0)throw new InvalidOperationException("Invalid construction registration");
            ulong local=units.PlaceConstruction(world,site);
            // PresentTown must keep this root. The regular town verification
            // then binds its local selection token and acknowledges the batch.
            tokens.Add(id,local);
            placedSites.Add(id,new PlacedSite{Token=local,Prefab=site.ObjectId});
            return true;
        }
    }

    internal sealed partial class BattleUnits
    {
        internal void ReleaseConstruction(ITownWorld map,ulong id,ulong token,ulong version)
        {
            try
            {
                check();
                if(token==0 || LocalId(token)!=id || map.BuildingToken(id,0)!=0)
                    throw new InvalidOperationException("Changed construction retirement");
                if(!host)SiteGuard(map)();
                battle.ReleaseSite(map,id,token);
                check();
            }
            catch(Exception ex)
            {
                if(Trace!=null)Trace.Event("construction-retire-failed",
                    new {id,version,error=ex.GetType().Name});
                throw;
            }
        }

        internal long PlacedBuildings;

        internal StateRecord ReadConstruction(ITownWorld map,BuildingRecord site,ulong token,bool fresh,bool poll,ref int? fence)
        {
            var timer=Stopwatch.StartNew();
            var state=site.State;
            string stage="binding";
            try
            {
                check();
                if(!host || token==0 || LocalId(token)!=(fresh?0UL:state.Id) ||
                    map.BuildingToken(state.Id,site.ObjectId)!=token)
                    throw new InvalidOperationException("Invalid host construction");
                var current=battle.CaptureConstruction(map,site,token,fresh,poll,ref fence,ref stage);
                check();
                if(!poll && Trace!=null && Trace.Sample(42))Trace.Event("construction-captured",
                    new {state.Id,state.Version,fresh,site.ObjectId,site.Orientation,current.Health,ms=timer.ElapsedMilliseconds});
                return current;
            }
            catch(Exception ex)
            {
                if(Trace!=null)Trace.Event("construction-capture-failed",
                    new {stage,state.Id,state.Version,fresh,poll,site.ObjectId,ms=timer.ElapsedMilliseconds,error=ex.GetType().Name});
                throw;
            }
        }

        Action SiteGuard(ITownWorld map)
        {
            var binding=map.WorldBinding;
            return ()=>{
                check();
                if(host || CanChangeReplicas==null || !CanChangeReplicas() || binding==null ||
                    binding!=map.WorldBinding || !binding.Matches() || currentWorld()!=binding.Root.Value)
                    throw new InvalidOperationException("Invalid local construction");
            };
        }

        internal bool RemoveConstruction(ITownWorld map,ulong id,ulong token,int prefab,ulong version)
        {
            var timer=Stopwatch.StartNew();
            string stage="boundary";
            try
            {
                var guard=SiteGuard(map);
                guard();
                if(token==0 || LocalId(token)!=id || map.BuildingToken(id,prefab)!=token)
                    throw new InvalidOperationException("Invalid construction target");
                stage="root";
                bool removed=battle.RemoveConstruction(map,id,token,prefab,guard,ref stage);
                if(Trace!=null && Trace.Sample(41))Trace.Event(removed?"construction-removed":"construction-linked",
                    new {id,version,prefab,ms=timer.ElapsedMilliseconds});
                return removed;
            }
            catch(Exception ex)
            {
                if(Trace!=null)Trace.Event("construction-remove-failed",
                    new {stage,id,version,prefab,ms=timer.ElapsedMilliseconds,error=ex.GetType().Name});
                throw;
            }
        }

        internal void UpdateConstruction(ITownWorld map,BuildingRecord site,ulong token)
        {
            var state=site.State;
            var timer=Stopwatch.StartNew();
            string stage="owner";
            try
            {
                var current=SiteGuard(map);
                Action guard=()=>{
                    current();
                    if(token==0 || LocalId(token)!=state.Id || map.BuildingToken(state.Id,site.ObjectId)!=token)
                        throw new InvalidOperationException("Lost construction target");
                };
                guard();
                stage="display";
                bool changed=battle.UpdateConstruction(map,site,token,guard);
                guard();
                if(changed && Trace!=null && Trace.Sample(43))Trace.Event("construction-health",
                    new {state.Id,state.Version,state.Health,ms=timer.ElapsedMilliseconds});
            }
            catch(Exception ex)
            {
                if(Trace!=null)Trace.Event("construction-health-failed",
                    new {stage,state.Id,state.Version,ms=timer.ElapsedMilliseconds,error=ex.GetType().Name});
                throw;
            }
        }

        internal ulong PlaceConstruction(ITownWorld map,BuildingRecord site)
        {
            var binding=map.WorldBinding;
            var state=site.State;
            int prefab=site.ObjectId;
            byte facing=site.Orientation;
            var timer=Stopwatch.StartNew();
            string stage="boundary";
            Action guard=SiteGuard(map);
            try
            {
                guard();
                stage="template";
                ulong local=NativePrefabs.CreateConstruction(binding,prefab,guard,entity=>{
                    stage="placement";
                    ulong token=N.ReadUInt64(N.Field(entity,"m_RawData"));
                    if(token==0 || localIds.ContainsKey(token) || map.BuildingToken(state.Id,0)!=0)
                        throw new InvalidOperationException("Invalid construction registration");
                    battle.DisplaySite(entity,token,site,guard,true);
                    stage="index";
                    guard();
                    battle.StoreSite(state.Id,token,entity);
                    guard();
                    stage="register";
                    map.RegisterConstruction(state.Id,prefab,entity);
                    guard();
                    if(map.BuildingToken(state.Id,prefab)!=token)
                        throw new InvalidOperationException("Invalid construction registration");
                },Trace);
                ++PlacedBuildings;
                if(Trace!=null && Trace.Sample(40))Trace.Event("construction-placed",
                    new {state.Id,state.Version,prefab,facing,ms=timer.ElapsedMilliseconds});
                return local;
            }
            catch(Exception ex)
            {
                if(Trace!=null)Trace.Event("construction-place-failed",
                    new {stage,state.Id,state.Version,prefab,facing,ms=timer.ElapsedMilliseconds,error=ex.GetType().Name});
                throw;
            }
        }
    }

    internal sealed partial class NativeBattle
    {
        const string SiteOrientation="Components.RawComponents.Orientation",
            SiteFacing="Utility.EnumsStorage.OrientationType";
        // A construction may be selected and damaged long after its placement
        // preview is gone. Keep actual local Entity values in managed IL2CPP
        // arrays. Only storage slots are reusable, never ids or generations.
        const int SitePageSize=128;
        readonly List<N.Ref> sitePages=new List<N.Ref>();
        readonly Dictionary<ulong,int> siteSlots=new Dictionary<ulong,int>();
        readonly Stack<int> freeSites=new Stack<int>();
        int siteCapacity;

        unsafe N.Ref SiteBox(int slot,ulong token)
        {
            int offset=slot%SitePageSize;
            P value=N.Call(sitePages[slot/SitePageSize].Value,"GetValueImpl",(P)(&offset));
            var copy=new N.Ref(N.ExactObject(value,N.Class(Entity)));
            try
            {
                if(token==0 || N.ReadUInt64(N.Field(copy.Value,"m_RawData"))!=token)
                    throw new InvalidOperationException("Construction index changed");
                return copy;
            }
            catch {copy.Dispose();throw;}
        }

        internal unsafe void StoreSite(ulong id,ulong token,P entity)
        {
            check();
            if(disposed || id==0 || token==0 || siteSlots.ContainsKey(id) || siteSlots.Count>=BuildingRecord.MaxBuildings ||
                N.ReadUInt64(N.Field(N.ExactObject(entity,N.Class(Entity)),"m_RawData"))!=token)
                throw new InvalidOperationException("Invalid construction index");
            int slot=freeSites.Count==0?siteCapacity++:freeSites.Pop();
            int offset=slot%SitePageSize;
            if(slot/SitePageSize==sitePages.Count)
            {
                var page=N.NewRecordArray(N.Class(Entity),SitePageSize);
                sitePages.Add(page);
                if(N.BoxShape(page.Value)!=Entity+"[]" || N.Int(N.Call(page.Value,"get_Length"))!=SitePageSize)
                    throw new InvalidOperationException("Invalid construction page");
            }
            N.Call(sitePages[slot/SitePageSize].Value,"SetValueImpl",entity,(P)(&offset));
            using(SiteBox(slot,token))check();
            siteSlots.Add(id,slot);
        }

        internal void ReleaseSite(ITownWorld map,ulong id,ulong token)
        {
            check();
            int slot;
            if(disposed || !siteSlots.TryGetValue(id,out slot))
                throw new InvalidOperationException("Construction index missing");
            // A forgotten UI binding alone must not hide a live host building
            // and grant a refund. Original destruction animations may linger.
            if(host)
            {
                P owner=currentWorld();
                using(var copy=SiteBox(slot,token))
                using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
                {
                    P m=manager.Value,e=copy.Value;
                    if(!map.WorldBinding.Matches() || map.WorldBinding.Root.Value!=owner || N.ValueCall(m,"get_World")!=owner)
                        throw new InvalidOperationException("Foreign construction world");
                    N.ValueCall(m,"CompleteAllTrackedJobs");
                    int revision=N.Int(N.ValueCall(m,"get_Version"));
                    check();
                    if(disposed || currentWorld()!=owner || !map.WorldBinding.Matches() ||
                        N.ValueCall(m,"get_World")!=owner || N.ReadUInt64(N.Field(e,"m_RawData"))!=token)
                        throw new InvalidOperationException("Changed construction retirement");
                    // BuildingDestroyRequest alone is only a request.
                    if(N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))) &&
                        (!siteTypes.Has(m,e,BuildingBase) || siteTypes.Has(m,e,Prefab) || siteTypes.Has(m,e,Unit) ||
                        !(siteTypes.Has(m,e,Dead) || siteTypes.Has(m,e,Dying))))
                        throw new InvalidOperationException("Construction still alive");
                    check();
                    if(disposed || currentWorld()!=owner || !map.WorldBinding.Matches() || map.BuildingToken(id,0)!=0 ||
                        N.ValueCall(m,"get_World")!=owner || N.Int(N.ValueCall(m,"get_Version"))!=revision ||
                        N.ReadUInt64(N.Field(e,"m_RawData"))!=token)
                        throw new InvalidOperationException("Changed construction retirement");
                }
            }
            siteSlots.Remove(id);
            freeSites.Push(slot);
        }

        NativeComponents siteTypes;
        N.Ref facingSetter;

        // The requested grid cell and orientation identify the order. Read
        // terrain elevation, quaternion and HP from this exact host building,
        // never from the click preview or the nominal catalog defaults.
        internal StateRecord CaptureConstruction(ITownWorld map,BuildingRecord site,ulong token,bool fresh,bool poll,
            ref int? batchVersion,ref string stage)
        {
            check();
            var state=site.State;
            P owner=currentWorld();
            if(!host || disposed || owner==P.Zero || map.WorldBinding.Root.Value!=owner ||
                !map.WorldBinding.Matches())throw new InvalidOperationException("Invalid host construction");
            stage="jobs";
            if(siteTypes==null)
            {
                N.ExactMethod(N.Class(Manager),"CompleteAllTrackedJobs",false,"System.Void");
                siteTypes=new NativeComponents(new[]{BuildingBase,BuildingId,Prefab,Unit,Parent,Enemy,
                    Transform,Health,SiteOrientation,Dead,Dying,Destroy});
            }
            var types=siteTypes;
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
            using(var box=BuildingBox(map,state.Id,token))
            {
                P m=manager.Value,e=N.ExactObject(box.Value,N.Class(Entity));
                if(N.ValueCall(m,"get_World")!=owner)throw new InvalidOperationException("Foreign construction world");
                if(!batchVersion.HasValue)
                {
                    N.ValueCall(m,"CompleteAllTrackedJobs");
                    batchVersion=N.Int(N.ValueCall(m,"get_Version"));
                }
                int revision=batchVersion.Value;
                Action fence=()=>{
                    check();
                    if(disposed || currentWorld()!=owner || !map.WorldBinding.Matches() ||
                        map.BuildingToken(state.Id,site.ObjectId)!=token || N.ValueCall(m,"get_World")!=owner ||
                        N.Int(N.ValueCall(m,"get_Version"))!=revision || N.ReadUInt64(N.Field(e,"m_RawData"))!=token ||
                        !N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))))
                        throw new InvalidOperationException("Changed construction root");
                };
                stage="root";
                fence();
                // Terminal components can precede the reliable delete. Leave
                // the previous presentation intact until that event arrives.
                bool retiring=types.Has(m,e,Dead) || types.Has(m,e,Dying) || types.Has(m,e,Destroy);
                if(retiring && poll){fence();return state;}
                if(retiring || !types.Has(m,e,BuildingBase) || !types.Has(m,e,BuildingId) ||
                    types.Has(m,e,Unit) || types.Has(m,e,Prefab) || types.Has(m,e,Parent) || types.Has(m,e,Enemy) ||
                    !types.Has(m,e,Transform) || !types.Has(m,e,SiteOrientation) || !types.Has(m,e,Health))
                    throw new InvalidOperationException("Invalid host construction");
                using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Debug))))
                using(var id=types.Read(debug.Value,e,BuildingId))
                using(var direction=types.Read(debug.Value,e,SiteOrientation))
                {
                    stage="recipe";
                    if(N.Int(N.ExactObject(N.Field(id.Value,"value"),N.Class("System.Int32")))!=site.ObjectId ||
                        ReadFacing(direction.Value)!=site.Orientation)throw new InvalidOperationException("Changed construction recipe");
                    stage="pose";
                    using(var transform=types.Read(debug.Value,e,Transform))
                    using(var position=Field(transform.Value,"Position",Vector))
                    using(var rotation=Field(transform.Value,"Rotation",Quaternion))
                    using(var v=Field(rotation.Value,"value",Rotation))
                    {
                        if(state.X!=Read(position.Value,"x") || state.Z!=Read(position.Value,"z"))
                            throw new InvalidOperationException("Changed construction position");
                        state.Y=Read(position.Value,"y");
                        state.RotationX=Read(v.Value,"x");
                        state.RotationY=Read(v.Value,"y");
                        state.RotationZ=Read(v.Value,"z");
                        state.RotationW=Read(v.Value,"w");
                    }
                    stage="health";
                    using(var hp=types.Read(debug.Value,e,Health))
                    {
                        state.Health=Read(hp.Value,"currentHealth");
                        if(state.Health<0)throw new InvalidOperationException("Invalid construction health");
                    }
                }
                stage="readback";
                fence();
                if(fresh)
                {
                    stage="index";
                    StoreSite(state.Id,token,e);
                    fence();
                }
                return state;
            }
        }

        // DestroyEntity can recursively remove linked children. Never send a
        // group or a bar through this single-root path. No demolition jobs,
        // damage or refunds run locally. The UI detaches without ECS writes.
        internal bool RemoveConstruction(ITownWorld map,ulong id,ulong token,int prefab,Action guard,ref string stage)
        {
            guard();
            if(host || disposed)throw new InvalidOperationException("Invalid construction removal");
            const string group="Unity.Entities.LinkedEntityGroup";
            P owner=currentWorld(),type=N.Class(Manager);
            N.ExactMethod(type,"CompleteAllTrackedJobs",false,"System.Void");
            P destroy=N.ExactMethod(type,"DestroyEntity",false,"System.Void",Entity);
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),type)))
            using(var types=new NativeComponents(new[]{BuildingBase,BuildingId,Unit,Enemy,Prefab,Parent,group,NativeHealthBar.Reference}))
            {
                P m=manager.Value;
                if(N.ValueCall(m,"get_World")!=owner)throw new InvalidOperationException("Foreign construction world");
                N.ValueCall(m,"CompleteAllTrackedJobs");
                guard();
                int version=N.Int(N.ValueCall(m,"get_Version"));
                using(var copy=BuildingBox(map,id,token))
                {
                    P e=N.ExactObject(copy.Value,N.Class(Entity));
                    Action current=()=>{
                        guard();
                        if(disposed || currentWorld()!=owner || N.ValueCall(m,"get_World")!=owner ||
                            N.ReadUInt64(N.Field(e,"m_RawData"))!=token)
                            throw new InvalidOperationException("Lost construction owner");
                    };
                    Func<bool> standalone=()=>{
                        current();
                        if(N.Int(N.ValueCall(m,"get_Version"))!=version || !N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))) ||
                            !types.Has(m,e,BuildingBase) || !types.Has(m,e,BuildingId) || types.Has(m,e,Unit) ||
                            types.Has(m,e,Enemy) || types.Has(m,e,Parent) || types.Has(m,e,Prefab))
                            throw new InvalidOperationException("Changed construction root");
                        using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Debug))))
                        using(var identity=types.Read(debug.Value,e,BuildingId))
                            if(N.Int(N.ExactObject(N.Field(identity.Value,"value"),N.Class("System.Int32")))!=prefab)
                                throw new InvalidOperationException("Changed construction prefab");
                        return !types.Has(m,e,group) && !types.Has(m,e,NativeHealthBar.Reference);
                    };
                    if(!standalone())return false;
                    stage="detach";
                    if(map.BuildingToken(id,prefab)!=token)throw new InvalidOperationException("Lost construction target");
                    map.UnregisterConstruction(id,token);
                    if(map.BuildingToken(id,0)!=0 || !standalone())
                        throw new InvalidOperationException("Construction target still bound");
                    stage="destroy";
                    current();
                    N.LoadInvoke(destroy,N.Unbox(m),N.Unbox(e));
                    current();
                    if(N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))) || map.BuildingToken(id,0)!=0)
                        throw new InvalidOperationException("Construction removal not confirmed");
                    return true;
                }
            }
        }

        static byte ReadFacing(P box)
        {
            using(var value=Field(box,"value",SiteFacing))
                return N.ComponentByte(N.Field(value.Value,"value__"));
        }

        internal bool UpdateConstruction(ITownWorld map,BuildingRecord site,ulong token,Action guard)
        {
            guard();
            P owner=currentWorld();
            if(host || disposed)throw new InvalidOperationException("Invalid construction display");
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
            {
                if(N.ValueCall(manager.Value,"get_World")!=owner)
                    throw new InvalidOperationException("Foreign construction world");
                // Creation verified this exact overload before any site was registered.
                N.ValueCall(manager.Value,"CompleteAllTrackedJobs");
            }
            guard();
            using(var copy=BuildingBox(map,site.State.Id,token))
                return DisplaySite(N.ExactObject(copy.Value,N.Class(Entity)),token,site,guard,false);
        }

        // Only the isolated local clone may be written. Preserve prefab scale,
        // the hit timer and all other fields. Do not simulate construction,
        // debit resources, or run any building or damage system on the guest.
        internal bool DisplaySite(P entity,ulong token,BuildingRecord site,Action guard,bool fresh)
        {
            var state=site.State;
            byte facing=site.Orientation;
            bool changed=false;
            guard();
            if(host || disposed || facing>3 || !(state.Health>=0) || float.IsInfinity(state.Health) ||
                N.FieldShape(SiteOrientation,"value")!=SiteFacing || N.FieldShape(SiteFacing,"value__")!="System.Byte")
                throw new InvalidOperationException("Invalid construction display");
            P owner=currentWorld();
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
            using(var types=new NativeComponents(new[]{BuildingBase,BuildingId,Enemy,Unit,Prefab,Parent,Transform,Health,SiteOrientation}))
            using(var debug=new N.Ref(N.ExactObject(N.ValueCall(manager.Value,"get_Debug"),N.Class(Debug))))
            {
                P m=manager.Value;
                int version=N.Int(N.ValueCall(m,"get_Version"));
                Action fence=()=>{
                    guard();
                    if(disposed || currentWorld()!=owner || N.ValueCall(m,"get_World")!=owner ||
                        N.Int(N.ValueCall(m,"get_Version"))!=version || N.ReadUInt64(N.Field(entity,"m_RawData"))!=token ||
                        !N.Bool(N.ValueCall(m,"Exists",N.Unbox(entity))) || !types.Has(m,entity,BuildingBase) ||
                        types.Has(m,entity,Unit) || types.Has(m,entity,Prefab) || types.Has(m,entity,Parent) ||
                        !types.Has(m,entity,BuildingId) || types.Has(m,entity,Enemy) ||
                        !types.Has(m,entity,Transform) || !types.Has(m,entity,Health) || !types.Has(m,entity,SiteOrientation))
                        throw new InvalidOperationException("Invalid local construction");
                };
                fence();
                float scale,timer;
                using(var identity=types.Read(debug.Value,entity,BuildingId))
                    if(N.Int(N.ExactObject(N.Field(identity.Value,"value"),N.Class("System.Int32")))!=site.ObjectId)
                        throw new InvalidOperationException("Changed construction prefab");
                using(var pose=types.Read(debug.Value,entity,Transform))
                {
                    if(fresh)
                    {
                        scale=SetPose(pose.Value,state);
                        if(transformSetter==null)transformSetter=NativeLoad.TransformSetter();
                        NativeLoad.WriteTransform(transformSetter,m,entity,pose.Value,fence);
                    }
                    else
                    {
                        scale=Read(pose.Value,"Scale");
                        VerifyTransform(pose.Value,state,scale);
                    }
                }
                using(var rotation=types.Read(debug.Value,entity,SiteOrientation))
                    if(ReadFacing(rotation.Value)!=facing)
                    {
                        if(!fresh)throw new InvalidOperationException("Changed construction orientation");
                        using(var value=N.AtomInteger(SiteFacing,facing))N.PutValue(rotation.Value,"value",value.Value);
                        if(facingSetter==null)facingSetter=NativeLoad.OrientationSetter();
                        NativeLoad.WriteOrientation(facingSetter,m,entity,rotation.Value,fence);
                    }
                using(var hp=types.Read(debug.Value,entity,Health))
                {
                    timer=Read(hp.Value,"underAttackTimerEnd");
                    if(Read(hp.Value,"currentHealth")!=state.Health)
                    {
                        N.PutFloat(hp.Value,"currentHealth",state.Health);
                        if(healthSetter==null)healthSetter=NativeLoad.HealthSetter();
                        NativeLoad.WriteHealth(healthSetter,m,entity,hp.Value,fence);
                        changed=true;
                    }
                }
                fence();
                using(var pose=types.Read(debug.Value,entity,Transform))VerifyTransform(pose.Value,state,scale);
                using(var direction=types.Read(debug.Value,entity,SiteOrientation))
                using(var health=types.Read(debug.Value,entity,Health))
                    if(ReadFacing(direction.Value)!=facing || Read(health.Value,"currentHealth")!=state.Health ||
                        Read(health.Value,"underAttackTimerEnd")!=timer)
                        throw new InvalidOperationException("Invalid construction display");
                fence();
                return changed;
            }
        }
    }
}
