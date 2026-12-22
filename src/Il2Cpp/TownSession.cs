using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using DnoCoop.Transport;

namespace DnoCoop.Il2Cpp
{
    // Consecutive World records form a revision. Resources is its final
    // record, even if only the buildings changed. No ECS access during Poll.
    internal sealed partial class TownSession : IDisposable
    {
        public void Dispose(){native.Dispose();}

        const int Limit=32768, Window=128;
        readonly bool host;
        readonly uint epoch;
        readonly ITownWorld world;
        readonly Action check;
        readonly NativeTown native;
        readonly SessionTrace trace;
        readonly HashSet<ulong> reserved;
        readonly BattleUnits units;
        readonly Dictionary<ulong,int> buildings=new Dictionary<ulong,int>();
        readonly Dictionary<ulong,SectionCell> cells=new Dictionary<ulong,SectionCell>();
        readonly Dictionary<ulong,byte> buildingFlags=new Dictionary<ulong,byte>();
        readonly HashSet<ulong> created=new HashSet<ulong>();
        readonly Dictionary<ulong,byte> facing=new Dictionary<ulong,byte>();
        readonly Dictionary<ulong,ulong> tokens=new Dictionary<ulong,ulong>();
        // New worlds already contain their opening buildings. Their local
        // transform Y is part of the frozen visual, not the 2D save record.
        readonly Dictionary<ulong,float> openingHeights=new Dictionary<ulong,float>();
        Dictionary<ulong,WorldTransfer.Building> initial;
        NativeOpening opening;
        readonly Queue<byte[]> outbound=new Queue<byte[]>();
        struct Incoming
        {
            internal Packet Packet;
            internal NativeTown.Population Population;
        }
        readonly Queue<Incoming> inbound=new Queue<Incoming>();
        readonly List<Packet> batch=new List<Packet>();
        readonly ulong[] receipts=new ulong[6];
        int mask;
        int sectionBudget;
        ulong revision,delivered,acknowledged;
        double deadline,nextCounters;
        int[] publishedStock;
        NativeTown.Population lastPopulation;
        bool granted;
        internal bool Ready {get{return granted;}}
        internal bool Pending {get{return !granted || AwaitingCrew || (host && (pauseSites!=0 || acknowledged!=revision));}}
        internal bool AwaitingCrew {get{return pendingCrew!=null;}}
        sealed class CrewBatch
        {
            internal Packet[] Updates;
            internal List<byte[]> Frames;
            internal HashSet<ulong> Holders;
            internal double Deadline;
        }
        CrewBatch pendingCrew;
        internal ulong Revision {get{return revision;}}
        internal ulong Acknowledged {get{return acknowledged;}}

        internal TownSession(bool host,uint epoch,NativeSaveFacts facts,ITownWorld world,Action check,
            SessionTrace trace,BattleUnits units,Dictionary<ulong,WorldTransfer.Building> initial,NativeOpening opening,
            List<WorldTransfer.Wall> initialWalls,Dictionary<ulong,ulong> initialCrew)
        {
            this.host=host;
            this.epoch=epoch;
            this.world=world;
            this.check=check;
            this.trace=trace;
            this.units=units;
            this.reserved=units.Reserved;
            this.initial=initial;
            this.opening=opening;
            Require(initialWalls!=null && initialWalls.Count<=WallLinkRecord.MaxLinks);
            this.initialWalls=initialWalls;
            Require(initialCrew!=null);
            frozenCrew=initialCrew;
            Require(initial.Count==0 || opening!=null);
            int count=0;
            native=new NativeTown(world,check,host,trace);
            foreach(var item in facts.References.Values)
            {
                if(item.Kind=="citizens" && frozenCrew.ContainsKey((ulong)item.ReferenceId))
                {
                    Require(item.IsGhostCitizen==true && item.ObjectId.HasValue);
                    crewPrefabs.Add((ulong)item.ReferenceId,item.ObjectId.Value);
                }
                if(item.Kind=="farms")
                {
                    Require(item.ObjectId.HasValue && initialFields.Count<FarmFieldRecord.MaxFields);
                    initialFields.Add((ulong)item.ReferenceId,item);
                }
                if(item.Kind=="citizens" || item.Kind=="resourcesSourcesSaveData" || item.Kind=="farms")
                    saved.Add((ulong)item.ReferenceId,item.Kind);
                if(item.Kind=="buildings")
                {
                    WorldTransfer.Building b;
                    Require(initial.TryGetValue((ulong)item.ReferenceId,out b) && b.Id==item.ReferenceId &&
                        b.Prefab==item.ObjectId);
                    ++count;
                }
            }
            Require(crewPrefabs.Count==frozenCrew.Count && count==initial.Count && count<=BuildingRecord.MaxBuildings);
        }

        void Drift(string phase,ulong id,string field)
        {
            trace.Event("frozen-building-failed",new {phase,id,field});
            throw new InvalidOperationException("Opening building changed");
        }

        void CompareBuilding(string phase,ulong id,BuildingRecord value)
        {
            WorldTransfer.Building expected;
            if(!initial.TryGetValue(id,out expected) || value==null || value.State.Id!=id ||
                value.ObjectId!=expected.Prefab)Drift(phase,id,"identity");
            if(value.State.X!=expected.X || value.State.Z!=expected.Z)Drift(phase,id,"position");
            if(value.Orientation!=expected.Orientation)Drift(phase,id,"orientation");
            if(value.State.Health!=expected.Health)Drift(phase,id,"health");
        }

        // Bind the local instance before Hello. A replacement at the same
        // network id must not be accepted during Ready or in revision one.
        internal void CheckFrozenBuildings(string phase)
        {
            check();
            Require(revision==0 && initial!=null);
            var known=new HashSet<int>();
            foreach(var pair in initial)
            {
                ulong id=pair.Key,old;
                int prefab=pair.Value.Prefab;
                ulong token=world.BuildingToken(id,prefab);
                if(token==0 || (known.Add(prefab) && !world.KnownBuilding(prefab)) ||
                    (tokens.TryGetValue(id,out old)?old!=token:phase!="hello"))Drift(phase,id,"binding");
                BuildingRecord current;
                try { current=opening.ReadBuilding(id,token,prefab); }
                catch
                {
                    trace.Event("frozen-building-failed",new {phase,id,field="component"});
                    throw;
                }
                CompareBuilding(phase,id,current);
                if(phase=="hello")openingHeights.Add(id,current.State.Y);
                else if(openingHeights[id]!=current.State.Y)Drift(phase,id,"height");
                if(token!=world.BuildingToken(id,prefab))Drift(phase,id,"replaced");
                tokens[id]=token;
            }
            CheckFrozenFields(phase);
            check();
            trace.Event("frozen-buildings-verified",new {phase,count=initial.Count});
        }

        static void Require(bool value)
        {
            if(!value)throw new InvalidDataException("Invalid town revision");
        }

        internal static bool Handles(Operation op)
        {
            return op==Operation.GlobalSpell || op==Operation.Pickup || op==Operation.Trade || op==Operation.SetMarketRepeat ||
                op==Operation.Build || op==Operation.Disband || op==Operation.ManageBuilding || Protocol.IsTraining(op) ||
                Protocol.IsResearch(op) || op==Operation.SetRally || Protocol.IsGarrison(op) || op==Operation.SwapTowerSlots;
        }

        // Local command targets and selected objects use the complete raw
        // Entity (index and generation). Only stable map ids leave this scope.
        internal ulong ResolveInput(ulong token)
        {
            ulong id=units.LocalId(token);
            if(id==0)return 0;
            if(buildings.ContainsKey(id))return Live(id)?id:0;
            FarmFieldRecord field;
            if(plots.TryGetValue(id,out field))
                return world.BuildingToken(id,field.Building.ObjectId)==token && Live(field.Farm)?field.Farm:0;
            if(drops.ContainsKey(id))return GroundItem(id) && tokens[id]==token?id:0;
            ResourceSourceRecord source;
            if(sources.TryGetValue(id,out source))
                return !source.Empty && world.ResourceToken(id)==token?id:0;
            return units.UnitGeneration(id)==token?id:0;
        }

        bool Live(ulong id)
        {
            int prefab;
            ulong token;
            return buildings.TryGetValue(id,out prefab) && tokens.TryGetValue(id,out token) && token!=0 &&
                world.BuildingToken(id,prefab)==token;
        }

        static CommandResult Reject(ResultCode code)
        {
            return new CommandResult{Code=code};
        }

        internal CommandResult Commit(CommandEnvelope order,byte slot)
        {
            if(!host || !Ready)throw new InvalidOperationException("Unauthorized town mutation");
            check();
            if(revision-acknowledged>=Window || outbound.Count>=Limit-256)return Reject(ResultCode.QueueFull);
            if(order.Operation==Operation.ManageBuilding && UpgradeAction(order.Management.Action))
                return UpgradeOrder(order,slot);
            if(order.Operation==Operation.ManageBuilding && MaintenanceAction(order.Management.Action))
                return MaintenanceOrder(order,slot);
            if(order.Operation==Operation.GlobalSpell)return SpellOrder(order,slot);
            if(order.Operation==Operation.Pickup)return Pickup(order,slot);
            if(order.Operation==Operation.Trade || order.Operation==Operation.SetMarketRepeat)return MarketOrder(order,slot);
            if(order.Operation==Operation.Disband)return Disband(order,slot);
            bool build=order.Operation==Operation.Build;
            if(Protocol.IsGarrison(order.Operation) || order.Operation==Operation.SwapTowerSlots)
                return Garrison(order,slot);
            if(!build && (order.Operation!=Operation.ManageBuilding || order.Management.Action!=BuildingAction.Demolish))
                return Production(order,slot);
            if(build)
            {
                if(order.Build.FreeGrant || !world.KnownBuilding(order.Build.ObjectId) ||
                    !FarmPlan(order))return Reject(ResultCode.InvalidTarget);
                bool sections=order.Build.Sections.Length!=0;
                if(world.IsSection(order.Build.ObjectId)!=sections)return Reject(ResultCode.InvalidTarget);
                if(sections)return Sections(order,slot);
            }
            else
            {
                // Validate the entire selection before requesting one capped
                // refund. Never recycle the first building's price for a batch.
                foreach(ulong id in order.Targets)if(!Live(id))return Reject(ResultCode.InvalidTarget);
            }
            CommandResult result=native.Settle(order,slot,!build,true);
            if(result.Code!=ResultCode.Committed)return result;
            if(result.Applied!=(build?1:order.Targets.Length) || result.Created==null ||
                result.Created.Length!=(build?1:0) || result.BuildItems.Length!=0)
                throw new InvalidOperationException("Ambiguous town settlement");
            // Executed player orders must never enter the deferred birth queue.
            // Validate the exact result before committing a revision or reply.
            Publish(false,order,slot,null,build?result.Created[0]:0);
            if(trace.Sample(3))trace.Event("construction",new { revision,slot,order.Sequence,build,
                recipe=build?order.Build.ObjectId:0,orientation=build?order.Build.Orientation:0,result.Applied });
            return result;
        }

        // Only the driver becomes a new resident. Other passengers retain
        // their identities and must all return in this same town revision.
        CommandResult Disband(CommandEnvelope order,byte slot)
        {
            if(!units.CanRetire(order.Targets.Length))return Reject(ResultCode.QueueFull);
            var residentsCreated=new HashSet<ulong>();
            var retired=new List<ulong>();
            releasing.Clear();
            var refused=ResultCode.InvalidTarget;
            foreach(ulong id in order.Targets)
            {
                List<SpawnRecord> members;
                GarrisonUnit place;
                if((placements.TryGetValue(id,out place) && (place.Tower!=0 || place.Approach!=0)) ||
                    !units.CanDisband(id,out members))continue;
                var one=new CommandEnvelope{Operation=Operation.Disband,Epoch=order.Epoch,
                    Sequence=order.Sequence,Targets=new[]{id}};
                int people=1+(members==null?0:members.Count);
                var reply=native.Settle(one,slot,true,true,disbandPeople:people);
                if(members!=null && trace.Sample(3))
                    trace.Event("crew-disband",new {id,slot,order.Sequence,revision,people,reply.Code});
                if(reply.Code!=ResultCode.Committed){refused=reply.Code;continue;}
                if(reply.Applied!=1 || reply.Created==null || reply.Created.Length!=1 ||
                    reply.Created[0]==0 || reserved.Contains(reply.Created[0]) ||
                    !residentsCreated.Add(reply.Created[0]))
                    throw new InvalidOperationException("Missing disband resident");
                units.VerifyRelease(id,members);
                if(members!=null)foreach(var person in members)Require(releasing.Add(person.State.Id));
                retired.Add(id);
            }
            int applied=residentsCreated.Count;
            if(applied==0)return Reject(refused);
            Publish(false);
            foreach(ulong id in residentsCreated)
                if(!residents.ContainsKey(id) || !residents[id].Citizen || residents[id].CrewOwner!=0)
                    throw new InvalidOperationException("Missing disband resident");
            int passengers=releasing.Count;
            releasing.Clear();
            foreach(ulong id in retired)units.ConfirmDisband(id,passengers==0?0:revision);
            if(trace.Sample(3))trace.Event("disband",new {slot,order.Sequence,revision,requested=order.Targets.Length,
                applied,passengers,residents=residents.Count});
            return new CommandResult{Applied=applied,
                Code=applied==order.Targets.Length?ResultCode.Committed:ResultCode.Partial};
        }

        // The original wall route can have independent failures. Requote each
        // cell against the now current inventory and publish one final batch.
        // ExecuteTown returns the newly registered id in Created for one cell.
        CommandResult Sections(CommandEnvelope order,byte slot)
        {
            var route=order.Build.Sections;
            if(route.Length>sectionBudget)return Reject(ResultCode.QueueFull);
            sectionBudget-=route.Length;
            var reply=new CommandResult{BuildItems=new BuildItemResult[route.Length]};
            var seen=new HashSet<ulong>();
            for(int i=0;i<route.Length;i++)
            {
                var cell=new CommandEnvelope{Operation=Operation.Build,Epoch=order.Epoch,Sequence=order.Sequence,
                    Build=new BuildRequest{ObjectId=order.Build.ObjectId,Sections=new[]{route[i]}}};
                var result=native.Settle(cell,slot,false,true);
                var item=new BuildItemResult{Code=result.Code};
                if(result.Code==ResultCode.Committed)
                {
                    Require(result.Applied==1 && result.Created.Length==1 && result.Created[0]!=0 &&
                        seen.Add(result.Created[0]));
                    item.Entity=result.Created[0];
                    ++reply.Applied;
                }
                reply.BuildItems[i]=item;
            }
            reply.Code=reply.Applied==0?reply.BuildItems[0].Code:
                reply.Applied==route.Length?ResultCode.Committed:ResultCode.Partial;
            if(reply.Applied!=0)
            {
                Publish(false);
                for(int i=0;i<route.Length;i++)
                {
                    ulong id=reply.BuildItems[i].Entity;
                    if(id==0)continue;
                    SectionCell actual;
                    Require(created.Contains(id) && Live(id) && buildings[id]==order.Build.ObjectId &&
                        cells.TryGetValue(id,out actual) && actual.X==route[i].X && actual.Z==route[i].Z);
                }
            }
            if(trace.Sample(3))trace.Event("wall-route",new { revision,slot,order.Sequence,
                count=route.Length,reply.Applied,code=(int)reply.Code });
            return reply;
        }

        static bool IsTown(Packet p)
        {
            return p.Kind==MessageKind.WallLink || p.Kind==MessageKind.WallLinkDelete ||
                p.Kind==MessageKind.EntityReplacement || ProductionKind(p.Kind) || p.Kind==MessageKind.Garrison || p.Kind==MessageKind.Resources || p.Kind==MessageKind.BuildingSpawn ||
                p.Kind==MessageKind.Building || (p.Kind==MessageKind.Delete && p.Version!=ulong.MaxValue);
        }

        static ulong Version(Packet p)
        {
            if(p.Kind==MessageKind.WallLink)return p.WallLink.Version;
            if(p.Kind==MessageKind.WallLinkDelete)return p.Version;
            if(p.Kind==MessageKind.EntityReplacement)return p.Replacement.Version;
            if(p.Kind==MessageKind.Resources)return p.Resources.Version;
            if(p.Kind==MessageKind.Delete)return p.Version;
            if(p.Kind==MessageKind.Garrison)return p.Garrison.Version;
            if(ProductionKind(p.Kind))return ProductionVersion(p);
            return p.Building.State.Version;
        }

        // DNTS keeps the original resource record intact. The three HUD
        // values share its epoch, revision, delivery order and one receipt.
        const uint StockMagic=0x53544E44u;
        const byte StockEnd=252;
        internal static byte[] StockFrame(uint epoch,ResourcesRecord stock,NativeTown.Population population)
        {
            var packet=Protocol.Encode(new Packet{Kind=MessageKind.Resources,Epoch=epoch,Resources=stock},6);
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream))
            {
                writer.Write(StockMagic);
                writer.Write((ushort)1);
                writer.Write(StockEnd);
                writer.Write(population.Total);
                writer.Write(population.Capacity);
                writer.Write(population.Free);
                writer.Write(packet);
                return stream.ToArray();
            }
        }

        internal bool ReceiveStock(Channel channel,byte[] data)
        {
            if(data.Length<4 || data[0]!='D' || data[1]!='N' || data[2]!='T' || data[3]!='S')return false;
            Require(!host && channel==Channel.World && data.Length>19 && data.Length<=256 && inbound.Count<Limit);
            using(var reader=new BinaryReader(new MemoryStream(data,false)))
            {
                Require(reader.ReadUInt32()==StockMagic && reader.ReadUInt16()==1 && reader.ReadByte()==StockEnd);
                var population=new NativeTown.Population(reader.ReadInt32(),reader.ReadInt32(),reader.ReadInt32());
                var packet=Protocol.Decode(reader.ReadBytes(data.Length-19),6);
                Require(packet.Kind==MessageKind.Resources && packet.Epoch==epoch);
                inbound.Enqueue(new Incoming{Packet=packet,Population=population});
            }
            return true;
        }

        internal bool Receive(Channel channel,Packet packet)
        {
            if(!IsTown(packet))return false;
            Require(!host && channel==Channel.World && packet.Epoch==epoch && inbound.Count<Limit);
            Require(packet.Kind!=MessageKind.Resources);
            inbound.Enqueue(new Incoming{Packet=packet});
            return true;
        }

        // Distinct Control receipts, authenticated by the actual sending
        // slot. Byte six is outside the p103 transport's party reductions.
        internal static byte[] Receipt(uint epoch,ulong version,bool grant)
        {
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream))
            {
                writer.Write(0x41544E44u);
                writer.Write((ushort)1);
                writer.Write((byte)(grant?254:253));
                writer.Write(epoch);
                writer.Write(version);
                return stream.ToArray();
            }
        }

        internal bool ReceiveControl(Channel channel,int slot,byte[] data)
        {
            if(data.Length<4 || data[0]!='D' || data[1]!='N' || data[2]!='T' || data[3]!='A')return false;
            Require(channel==Channel.Control && data.Length==19 && slot>=0 && slot<6 && (mask & (1<<slot))!=0);
            using(var reader=new BinaryReader(new MemoryStream(data,false)))
            {
                Require(reader.ReadUInt32()==0x41544E44u && reader.ReadUInt16()==1 &&
                    reader.ReadByte()==(host?253:254) && reader.ReadUInt32()==epoch);
                ulong value=reader.ReadUInt64();
                if(!host)
                {
                    Require(value==1 && revision>=1);
                    if(granted)return true;
                    granted=true;
                    trace.Mark("town-ready");
                }
                else
                {
                    Require(value!=0 && value<=delivered);
                    if(value<=receipts[slot])return true;
                    Require(value==receipts[slot]+1);
                    receipts[slot]=value;
                }
            }
            return true;
        }

        void Validate(Packet[] changes,ulong next)
        {
            var seen=new HashSet<ulong>();
            created.Clear();
            stageChanges.Clear();
            foreach(var p in changes)
            {
                Require(p.Epoch==epoch && IsTown(p) && Version(p)==next && p.Kind!=MessageKind.Resources);
                if(p.Kind==MessageKind.WallLink || p.Kind==MessageKind.WallLinkDelete ||
                    p.Kind==MessageKind.EntityReplacement || ProductionKind(p.Kind) || p.Kind==MessageKind.Garrison)continue;
                bool removal=p.Kind==MessageKind.Delete;
                ulong id=removal?p.Id:p.Building.State.Id;
                Require(id!=0 && seen.Add(id));
                if(removal)
                {
                    if(residents.Remove(id))continue;
                    Require(next>1 && buildings.Remove(id));
                    tokens.Remove(id);
                    cells.Remove(id);
                    buildingFlags.Remove(id);
                    openingHeights.Remove(id);
                    upgradeChanges.Remove(id);
                    upgradeSites.Remove(id);
                    gates.Remove(id);
                    facing.Remove(id);
                    trainers.Remove(id);
                    management.Remove(id);
                    continue;
                }
                int prefab=p.Building.ObjectId;
                Require(world.KnownBuilding(prefab));
                if(p.Kind==MessageKind.BuildingSpawn)
                {
                    Require(!buildings.ContainsKey(id) && buildings.Count<BuildingRecord.MaxBuildings);
                    if(next==1)CompareBuilding("town",id,p.Building);
                    else Require(reserved.Add(id));
                    buildings.Add(id,prefab);
                    created.Add(id);
                    facing.Add(id,p.Building.Orientation);
                }
                else Require(buildings.ContainsKey(id) && buildings[id]==prefab && Live(id) &&
                    facing[id]==p.Building.Orientation);
                float height;
                if(openingHeights.TryGetValue(id,out height) && p.Building.State.Y!=height)
                    Drift("town",id,"height");
                UpgradeStage(id,p.Building,next);
                buildingFlags[id]=p.Building.Flags;
                if((p.Building.Gate.Flags&GatePresent)!=0)gates[id]=p.Building.Gate;
                else gates.Remove(id);
                if(world.IsSection(prefab))
                {
                    var b=p.Building;
                    SectionCell old;
                    Require(b.MinX==b.MaxX && b.MinZ==b.MaxZ && (!cells.TryGetValue(id,out old) ||
                        (old.X==b.MinX && old.Z==b.MinZ)));
                    var cell=new SectionCell{X=b.MinX,Z=b.MinZ};
                    cell.Validate();
                    cells[id]=cell;
                }
            }
            if(next==1)Require(buildings.Count==initial.Count);
            ulong previousRay=spells==null?0:spells.Ray;
            ValidateFarmChanges(changes,next);
            ValidateProduction(changes,next);
            CheckEffects(changes,previousRay);
            ValidateGarrison(changes,next);
        }

        void Accept(Packet[] changes,ResourcesRecord stock,NativeTown.Population population,CommandEnvelope siteOrder=null,ulong buildingId=0)
        {
            check();
            Require(stock.Version==revision+1 && stock.Version!=ulong.MaxValue);
            if(stock.Version==1)CheckFrozenBuildings("baseline");
            var replacements=ReadReplacements(changes,stock.Version);
            Validate(changes,stock.Version);
            var wallChanges=ValidateWalls(changes,stock.Version);
            if(siteOrder!=null && siteOrder.Operation==Operation.Build && siteOrder.Build.Fields.Length!=0)
                FarmSettlement(siteOrder,buildingId,stock.Version,changes);
            if(!host)
            {
                var display=new Packet[changes.Length-(replacements==null?0:replacements.Count)];
                int index=0;
                foreach(var change in changes)
                    if(change.Kind!=MessageKind.EntityReplacement)
                    {
                        if(change.Kind==MessageKind.Delete && RemoveConstruction(change.Id,stock.Version))continue;
                        var view=Protocol.Decode(Protocol.Encode(change,6),6);
                        // The loader (revision one) or our construction code
                        // already owns this root. Never ask the presenter to
                        // spawn it a second time.
                        if(change.Kind==MessageKind.BuildingSpawn &&
                            (stock.Version==1 || PlaceConstruction(change.Building,stock.Version)))
                            view.Kind=MessageKind.Building;
                        display[index++]=view;
                    }
                if(index!=display.Length)Array.Resize(ref display,index);
                world.PresentTown(display,new ResourcesRecord{Version=stock.Version,Values=(int[])stock.Values.Clone()});
            }
            check();
            foreach(var p in changes)
                if(p.Kind==MessageKind.BuildingSpawn || p.Kind==MessageKind.Building)
                {
                    ulong id=p.Building.State.Id;
                    ulong token=world.BuildingToken(id,buildings[id]);
                    if(openingHeights.ContainsKey(id) && (token==0 || tokens[id]!=token))
                        Drift("display",id,"binding");
                    Require(token!=0 && (!tokens.ContainsKey(id) || tokens[id]==token));
                    if(p.Kind==MessageKind.BuildingSpawn)units.BindTownToken(token,id);
                    else if(!host && placedSites.ContainsKey(id))units.UpdateConstruction(world,p.Building,token);
                    tokens[id]=token;
                }
                else if(p.Kind==MessageKind.Delete)CheckRemovedSite(p.Id,stock.Version);
                else if(SpellVisualKind(p.Kind))VerifyEffect(p);
                else if(p.Kind==MessageKind.Pickable || p.Kind==MessageKind.PickableDelete)VerifyDrop(p);
                else if(p.Kind==MessageKind.ResourceSource)
                {
                    ulong id=p.ResourceSource.Id,old;
                    if(p.ResourceSource.Deleted){tokens.Remove(id);continue;}
                    ulong token=world.ResourceToken(id);
                    if(tokens.TryGetValue(id,out old))Require(token==old);
                    else
                    {
                        units.BindTownToken(token,id);
                        tokens.Add(id,token);
                    }
                }
            VerifyGarrison(stock.Version);
            VerifyWalls(changes,wallChanges,stock.Version);
            VerifyFields(changes,stock.Version);
            VerifyControls(changes,stock.Version);
            VerifyUpgradeChanges(stock.Version);
            if(spells!=null && spells.Ray!=0 && (spells.Version==stock.Version || effects[spells.Ray].Version==stock.Version))
            {
                try {units.VerifyRay(world,effects[spells.Ray],spells,tokens[spells.Ray]);}
                catch
                {
                    trace.Event("ray-readback-failed",new {revision=stock.Version,spells.Ray,spells.Fixed});
                    throw;
                }
            }
            ApplyReplacements(replacements,stock.Version);
            if(siteOrder!=null)
            {
                Require(host);
                if(siteOrder.Operation==Operation.Build)
                {
                    if(!created.Contains(buildingId) || !Live(buildingId) ||
                        buildings[buildingId]!=siteOrder.Build.ObjectId || facing[buildingId]!=siteOrder.Build.Orientation)
                        throw new InvalidOperationException("Unbound construction");
                }
                else foreach(ulong id in siteOrder.Targets)
                    if(buildings.ContainsKey(id) || world.BuildingToken(id,0)!=0)
                        throw new InvalidOperationException("Removal not confirmed");
            }
            if(!host)
            {
                native.PresentStock(stock);
                native.PresentPopulation(population);
            }
            check();
            revision=stock.Version;
            SpellTrace(changes);
            ControlTrace(changes);
            TraceUpgrades();
            TraceFields(changes);
            if(revision==1)
            {
                trace.Event("opening-buildings-bound",new {count=openingHeights.Count,revision});
                initial=null;opening=null;frozenCrew=null;crewPrefabs=null;
            }
            ++trace.TownBatches;
            trace.TownRecords+=changes.Length;
            if(revision==1 || trace.Sample(3))
                trace.Event(host?"town-publish":"town-apply",new { revision, count=changes.Length,
                    buildings=buildings.Count, residents=residents.Count,crew=crewSize,sources=sources.Count, research=research.Current,
                    trainers=trainers.Count,population.Total,population.Capacity,population.Free,food=stock.Values[1], wood=stock.Values[5], stone=stock.Values[9],
                    iron=stock.Values[13], money=stock.Values[17], souls=stock.Values[21] });
        }

        void Publish(bool baseline,CommandEnvelope settlement=null,byte slot=0,HashSet<ulong> controlChanges=null,
            ulong buildingId=0,List<BuildingRecord> refresh=null)
        {
            check();
            ulong next=checked(revision+1);
            Require(!AwaitingCrew);
            var changes=new List<Packet>();
            var frames=new List<byte[]>();
            HashSet<ulong> holders=null;
            foreach(var p in world.CaptureTown(baseline,next))
            {
                Require(p!=null && IsTown(p) && p.Kind!=MessageKind.Resources && outbound.Count+frames.Count<Limit-1);
                if(p.Kind==MessageKind.BuildingManagement && p.Management!=null && p.Management.Building==0 &&
                    NativeTown.GlobalRepair()!=((p.Management.Flags&GlobalRepairOn)!=0))
                    throw new InvalidOperationException("Building control mismatch");
                if(p.Kind==MessageKind.GlobalSpellState)
                {
                    Require(p.GlobalSpell!=null);
                    NativeTown.ReadSpellSettings(p.GlobalSpell);
                }
                p.Epoch=epoch;
                var bytes=Protocol.Encode(p,6);
                var copy=Protocol.Decode(bytes,6);
                if(!baseline && copy.Kind==MessageKind.Resident && copy.Spawn.CrewOwner!=0 &&
                    units.AwaitBirth(copy.Spawn.CrewOwner,true))
                {
                    // Only an asynchronous training completion can precede
                    // its birth callback. Never park an executed order.
                    if(settlement!=null || controlChanges!=null)throw new InvalidDataException("Missing crew holder birth");
                    if(holders==null)holders=new HashSet<ulong>();
                    holders.Add(copy.Spawn.CrewOwner);
                }
                changes.Add(copy);
                frames.Add(bytes);
            }
            // Prefer any real events surfaced by the producer, especially
            // replacements or removals, to an earlier sample.
            if(refresh!=null && changes.Count!=0)refresh.Clear();
            if(refresh!=null && refresh.Count!=0)
            {
                foreach(var site in refresh)
                {
                    Require(outbound.Count+frames.Count<Limit-1 && placedSites.ContainsKey(site.State.Id));
                    var p=new Packet{Kind=MessageKind.Building,Epoch=epoch,Building=site};
                    var copy=Protocol.Decode(Protocol.Encode(p,6),6);
                    copy.Building.State.Version=next;
                    changes.Add(copy);
                    frames.Add(null); // replaced by the fenced read in SampleConstructions
                }
            }
            var updates=changes.ToArray();
            if(holders!=null)
            {
                pendingCrew=new CrewBatch{Updates=updates,Frames=frames,Holders=holders};
                if(trace.Sample(3))trace.Event("crew-birth-wait",new {next,holders=holders.Count,records=updates.Length});
                return;
            }
            FinishBatch(next,updates,frames,settlement,slot,controlChanges,buildingId);
        }

        void FinishBatch(ulong next,Packet[] updates,List<byte[]> frames,CommandEnvelope settlement=null,
            byte slot=0,HashSet<ulong> controlChanges=null,ulong buildingId=0)
        {
            SampleConstructions(next,updates,frames);
            Require(!frames.Contains(null));
            var stock=native.Stock(next,null);
            var population=native.ReadPopulation();
            var end=StockFrame(epoch,stock,population);
            bool construction=settlement!=null && (settlement.Operation==Operation.Build ||
                settlement.Operation==Operation.ManageBuilding && settlement.Management.Action==BuildingAction.Demolish);
            if(controlChanges!=null)MaintenanceSettlement(settlement,updates,controlChanges);
            else if(settlement!=null && settlement.Operation==Operation.GlobalSpell)SpellSettlement(settlement,updates,slot);
            else if(settlement!=null && settlement.Operation==Operation.ManageBuilding &&
                UpgradeAction(settlement.Management.Action))UpgradeSettlement(settlement,updates);
            else if(settlement!=null && !construction)CheckSettlement(settlement,updates);
            Accept(updates,stock,population,construction?settlement:null,buildingId);
            publishedStock=stock.Values;
            lastPopulation=population;
            foreach(var frame in frames)outbound.Enqueue(frame);
            outbound.Enqueue(end);
        }

        // A harvest, consumption or tax tick can update only the game's
        // resource counters. No construction event is guaranteed to follow.
        // Treat this as a change detector only. The committed sample still
        // comes from FinishBatch, after all queued town records are copied.
        void PollCounters()
        {
            bool people=!native.ReadPopulation().Same(lastPopulation);
            var stock=native.Stock(revision,null,"poll");
            Require(publishedStock!=null && publishedStock.Length==stock.Values.Length);
            int changed=0;
            for(int i=0;i<publishedStock.Length;i++)
                if(publishedStock[i]!=stock.Values[i])changed|=1<<(i/4);
            if(changed==0 && !people)return;
            if(trace.Sample(35))trace.Event("town-counters",new {revision,people,resources=changed});
            Publish(false);
        }

        internal void Begin(int members,double now)
        {
            mask=members;
            deadline=now+60;
            nextCounters=now+.5;
            trace.Mark("town-baseline");
        }

        internal void Boundary(UdpTransport transport,double now,ulong tick)
        {
            check();
            if(host)
            {
                sectionBudget=BuildRequest.MaxSections;
                if(revision==0){sampledTick=tick;Publish(true);}
                ulong complete=revision;
                for(int i=1;i<6;i++)if((mask & (1<<i))!=0)complete=Math.Min(complete,receipts[i]);
                if(complete>acknowledged)
                {
                    acknowledged=complete;
                    deadline=now+60;
                    if(!granted)
                    {
                        granted=true;
                        transport.Send(Channel.Control,Receipt(epoch,1,true));
                        trace.Mark("town-ready",new {mask});
                    }
                }
                if(AwaitingCrew)
                {
                    var waiting=pendingCrew;
                    if(now>waiting.Deadline)throw new TimeoutException("Crew birth timeout");
                    waiting.Holders.RemoveWhere(id=>!units.AwaitBirth(id,false));
                    if(waiting.Holders.Count==0)
                    {
                        pendingCrew=null;
                        FinishBatch(checked(revision+1),waiting.Updates,waiting.Frames);
                        if(trace.Sample(3))trace.Event("crew-birth-ready",new {revision,records=waiting.Updates.Length});
                    }
                }
                else if(granted && revision-acknowledged<Window && outbound.Count<Limit/2)
                {
                    if(world.TownChanged)
                    {
                        Publish(false);
                        nextCounters=now+.5;
                    }
                    else if(now>=nextCounters)
                    {
                        nextCounters=now+.5;
                        PollCounters();
                    }
                    if(!AwaitingCrew && revision-acknowledged<Window && outbound.Count<Limit/2)
                        PollConstructions(tick,now);
                }
                if(AwaitingCrew && pendingCrew.Deadline==0)pendingCrew.Deadline=now+30;
                int budget=Math.Min(64,128-transport.ReliableQueued(Channel.World));
                while(budget-- > 0 && outbound.Count!=0)
                {
                    byte[] bytes=outbound.Dequeue();
                    transport.Send(Channel.World,bytes);
                    if(bytes[6]==StockEnd)++delivered;
                }
            }
            else
            {
                int budget=256;
                // A later World revision may overtake the initial Control
                // grant. Keep it queued until everyone has the baseline.
                while(budget-- > 0 && inbound.Count!=0 && (granted || revision==0))
                {
                    var entry=inbound.Dequeue();
                    var p=entry.Packet;
                    ulong value=Version(p);
                    if(value<=revision)continue;
                    Require(value==revision+1 && batch.Count<Limit);
                    if(batch.Count==0)deadline=now+60;
                    if(p.Kind!=MessageKind.Resources)batch.Add(p);
                    else
                    {
                        Accept(batch.ToArray(),p.Resources,entry.Population);
                        batch.Clear();
                        transport.Send(Channel.Control,Receipt(epoch,revision,false));
                    }
                }
            }
            if(!Pending && batch.Count==0)deadline=now+60;
            if(now>deadline)throw new TimeoutException("Town delivery timeout");
            check();
        }
    }
}
