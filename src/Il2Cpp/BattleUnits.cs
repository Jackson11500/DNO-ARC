using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using DnoCoop.Transport;

namespace DnoCoop.Il2Cpp
{
    internal interface IBattleWorld
    {
        ulong UnitGeneration(ulong id);
        // Host births only. Transfer an owned box of the local Entity. The session
        // verifies the token and reads components with this world's manager.
        Native.Ref ReadUnitEntity(ulong id,ulong generation);
        // Host only. Return the registered local citizen box, never the
        // holder itself or a box reconstructed from a remote id.
        Native.Ref ReadCrewCitizen(ulong id);
        // Remaining presentation only. Position, fog, health and bar have already been applied.
        void DisplayUnit(StateRecord state,ulong generation);
        // Presentation only. Never run the guest's target search or damage jobs.
        void DisplayDefense(DefensePreferenceRecord state,ulong generation);
        void DisplaySkills(SkillRecord state,ulong generation);
        bool Targetable(ulong id,ulong generation);
        bool CanAttackPoint(ulong id,ulong generation,float x,float z);
        // Check capacity, navigation and mode without changing any unit
        // or advancing the native order counter.
        ResultCode PrepareMovement(CommandEnvelope order,byte slot);
        ResultCode PrepareAttack(CommandEnvelope order,byte slot);
        // Check target, skill rules, cooldown, garrison range and queue space
        // without casting. Only Commit may enqueue the validated copy.
        ResultCode PrepareHeal(CommandEnvelope order,byte slot,out int group);
        // Replace and append for ground orders and enemy attacks run
        // inside NativeBattle, including formation and queue readback.
        // For other orders Selected is already scoped. Establish the original
        // navigation and ray scope, preserve the reserved group, call schedule()
        // once inside it and verify the result.
        CommandResult CommitQueued(CommandEnvelope order,byte slot,IntPtr unitCommand,Action schedule);
        // Borrow UnitQueueCommand for heal and InAttackPoint for AttackPoint.
        // Never retain the boxed pointer.
        CommandResult Commit(CommandEnvelope order,byte slot,IntPtr attack);
        // Use complete local tokens and the local prefab catalog. Never infer
        // ownership or visibility from a client command or an arbitrary ID.
        bool MatchesUnit(ulong id, ulong generation, int objectId, bool enemy);
        bool InfantryPrefab(int objectId, out bool enemy);
        // Register a borrowed, newly discovered local root using the same
        // ID allocator as town events. Do not instantiate or run gameplay.
        ulong RegisterHostUnit(IntPtr local,int prefab,bool enemy,ulong after);
        void CollectChanges(Action<SpawnRecord> birth, Action<ulong,ulong> retire);
        // Borrow an already instantiated local entity. Only register its
        // identity here. The caller owns all initial presentation writes.
        void RegisterInfantry(SpawnRecord spawn,IntPtr local);
        // Drop selection and the UI binding. With detachOnly, the session
        // destroys the replica and any verified bar. Otherwise retire the root here.
        // The box is borrowed for the duration of this call.
        void RemoveVisual(ulong id,ulong generation,IntPtr local,bool detachOnly);
    }

    // Reliable p103 lifetimes around replaceable motion. One instance per
    // sealed generation. Receive only queues decoded values, never ECS writes.
    internal sealed partial class BattleUnits : IUnitMotionWorld, IDisposable
    {
        internal const int Limit = 100000;
        const int Backlog = 4096, Burst = 64;
        sealed class Binding
        {
            internal ulong Id, Token;
            internal int ObjectId;
            internal bool Enemy, Published, Retired, Waiting, Summoned;
            internal double Sent;
            internal float BornAt;
            internal float? LastHealth;
            internal SkillRecord Skills;
            internal float SkillSample;
            internal bool SkillPending;
            internal byte Preference;
            internal ulong PreferenceVersion;
            internal bool PreferencePending,RemovalRecorded;
        }

        struct Outgoing
        {
            internal byte[] Bytes;
            internal Binding Birth;
            internal ulong AfterTown,RetirementId;
        }

        readonly Dictionary<ulong,Binding> units = new Dictionary<ulong,Binding>();
        // The same local token must never identify two actors, including across
        // town and battle. Retain retired entries for the lifetime of this map.
        readonly Dictionary<ulong,ulong> localIds=new Dictionary<ulong,ulong>();
        internal readonly HashSet<ulong> Reserved=new HashSet<ulong>();
        readonly Queue<Packet> inbound = new Queue<Packet>();
        readonly Queue<Outgoing> outbound = new Queue<Outgoing>();
        readonly Queue<Binding> preferences=new Queue<Binding>();
        readonly Queue<Binding> awaiting = new Queue<Binding>();
        readonly IBattleWorld world;
        readonly NativeBattle battle;
        readonly Action check;
        readonly bool host;
        readonly uint epoch;
        readonly Func<IntPtr> currentWorld;
        ulong high;
        bool collecting;
        internal long Births, Retirements, Acks, Captured, Displayed, BarUpdates, HealthDrops, HealthGains;
        internal SessionTrace Trace;
        internal Func<bool> CanChangeReplicas;
        bool loggedFog;
        void AppliedFog(StateRecord state,bool birth)
        {
            if(loggedFog || Trace==null)return;
            loggedFog=true;
            Trace.Event("unit-fog-applied",new {state.Id,state.Version,birth});
        }
        internal int LiveCount { get { return checked(units.Count-(int)Retirements); } }
        internal bool Settled
        {
            get { return inbound.Count==0 && outbound.Count==0 && awaiting.Count==0 && preferences.Count==0; }
        }

        internal void ValidatePause(StateRecord[] states)
        {
            if(!Settled || states.Length!=LiveCount) throw new InvalidDataException("Incomplete pause roster");
            var seen=new HashSet<ulong>();
            foreach(var state in states)
            {
                if(!seen.Add(state.Id) || !Admits(state) || !Live(state.Id,units[state.Id].Enemy) ||
                    (units[state.Id].Enemy && (state.Flags & 4)==0))
                    throw new InvalidDataException("Invalid paused actor");
            }
        }

        void Changed(string action,Binding item)
        {
            if(Trace!=null && Trace.Sample(2))
                Trace.Event(action,new { id=item.Id, prefab=item.ObjectId, enemy=item.Enemy, retired=item.Retired });
        }

        void RecordHealth(Binding item,float health)
        {
            if(item.LastHealth.HasValue && health<item.LastHealth.Value)
            {
                ++HealthDrops;
                if(Trace!=null && Trace.Sample(7)) Trace.Event("health-drop",
                    new { id=item.Id, before=item.LastHealth.Value, after=health });
            }
            else if(item.LastHealth.HasValue && health>item.LastHealth.Value)
            {
                ++HealthGains;
                if(Trace!=null && Trace.Sample(7))Trace.Event("health-gain",
                    new { id=item.Id, before=item.LastHealth.Value, after=health });
            }
            item.LastHealth=health;
        }

        internal BattleUnits(bool host, uint epoch, NativeSaveFacts facts, IBattleWorld world, Action check,
            Func<IntPtr> currentWorld, NativeOpening.Index opening=null)
        {
            this.host=host;
            this.epoch=epoch;
            this.currentWorld=currentWorld;
            this.world=world;
            this.check=check;
            check();
            battle=new NativeBattle(host,world,check,currentWorld,opening);
            foreach (var item in facts.References.Values)
            {
                ulong id=(ulong)item.ReferenceId;
                Reserved.Add(id);
                high=Math.Max(high,id);
                if(opening!=null && item.Kind=="citizens" && item.IsGhostCitizen==true)
                    RegisterCrewToken(id,opening.CitizenToken(id));
                if (item.Kind!="units") continue;
                if (!item.ObjectId.HasValue || !item.IsEnemy.HasValue)
                    throw new InvalidDataException("Missing saved unit metadata");
                Bind(id,item.ObjectId.Value,item.IsEnemy.Value,true);
            }
            check();
        }

        Binding Bind(ulong id, int objectId, bool enemy, bool published)
        {
            ulong token=world.UnitGeneration(id);
            if (token==0 || units.Count>=Limit || units.ContainsKey(id) || !localIds.TryAdd(token,id) ||
                !world.MatchesUnit(id,token,objectId,enemy) || token!=world.UnitGeneration(id))
                throw new InvalidDataException("Missing, mismatched or recycled unit binding");
            var item=new Binding { Id=id, Token=token, ObjectId=objectId, Enemy=enemy, Published=published };
            units.Add(id,item);
            if(host){QueuePreference(item);QueueSkills(item);}
            return item;
        }

        internal bool OpeningPauseHeld() { return battle.OpeningPauseHeld(); }
        internal void ApplyTime(SessionTimeState state) { battle.ApplyTime(state); }
        public void Dispose() { battle.Dispose(); }

        internal void BindTownToken(ulong token,ulong id)
        {
            if(token==0 || !Reserved.Contains(id) || !localIds.TryAdd(token,id))
                throw new InvalidOperationException("Conflicting local entity token");
        }

        internal ulong LocalId(ulong token)
        {
            ulong id;
            return localIds.TryGetValue(token,out id)?id:0;
        }

        // Coalesce unsent preferences per actor. They travel on the same
        // reliable stream as birth and retirement, never in motion datagrams.
        void QueuePreference(Binding item)
        {
            if(item.PreferencePending || item.Enemy || item.Retired)return;
            item.PreferencePending=true;
            preferences.Enqueue(item);
        }

        void PublishPreferences()
        {
            int left=Math.Min(Burst,preferences.Count);
            while(left-- > 0 && outbound.Count<Backlog)
            {
                var item=preferences.Dequeue();
                item.PreferencePending=false;
                if(item.Retired)continue;
                if(!item.Published){QueuePreference(item);continue;}
                byte filter=battle.Preference(item.Id,UnitGeneration(item.Id));
                if(item.PreferenceVersion!=0 && item.Preference==filter)continue;
                item.Preference=filter;
                item.PreferenceVersion=checked(item.PreferenceVersion+1);
                Enqueue(new Packet{Kind=MessageKind.Defense,Epoch=epoch,Defense=new DefensePreferenceRecord{
                    Id=item.Id,Version=item.PreferenceVersion,Filter=filter}});
                if(Trace!=null && Trace.Sample(2))Trace.Event("defense-publish",
                    new {id=item.Id,version=item.PreferenceVersion,filter});
            }
        }

        void ApplyPreference(DefensePreferenceRecord state)
        {
            state.Validate();
            Binding item;
            if(!units.TryGetValue(state.Id,out item) || item.Enemy || item.Retired || !item.Published ||
                state.Version!=item.PreferenceVersion+1 || !Live(item.Id,false))
                throw new InvalidDataException("Invalid defense revision");
            check();
            world.DisplayDefense(state,item.Token);
            check();
            if(!Live(item.Id,false))throw new InvalidOperationException("Stale combat component");
            item.Preference=state.Filter;
            item.PreferenceVersion=state.Version;
            if(Trace!=null && Trace.Sample(2))Trace.Event("defense-apply",
                new {id=state.Id,version=state.Version,filter=state.Filter});
        }

        CommandResult Heal(CommandEnvelope order,byte player)
        {
            if(!Live(order.Target,false) || !battle.CanHeal(order.Target,UnitGeneration(order.Target),false))
                return new CommandResult{Code=ResultCode.InvalidTarget};
            var eligible=new List<ulong>();
            foreach(ulong id in order.Targets)
                if(Live(id,false) && battle.CanHeal(id,UnitGeneration(id),true))eligible.Add(id);
            if(eligible.Count==0)return new CommandResult{Code=ResultCode.InvalidTarget};
            var request=order.Freeze();
            request.Targets=eligible.ToArray();
            check();
            var result=battle.Heal(request,player,this);
            check();
            if(result==null || result.Applied<0 || result.Applied>eligible.Count ||
                (result.Code==ResultCode.Committed ? result.Applied!=eligible.Count :
                result.Code==ResultCode.Partial ? result.Applied==0 || result.Applied==eligible.Count :
                result.Applied!=0))throw new InvalidOperationException("Invalid heal receipt");
            if(result.Code==ResultCode.Committed && eligible.Count<order.Targets.Length)result.Code=ResultCode.Partial;
            if(Trace!=null && Trace.Sample(8))Trace.Event("heal-queue",new {player,order.Sequence,target=order.Target,
                selected=order.Targets.Length,eligible=eligible.Count,queued=result.Applied,mode=(int)order.Mode});
            return result;
        }

        CommandResult Defense(CommandEnvelope order,byte player)
        {
            var keep=new List<ulong>();
            foreach(ulong id in order.Targets)
                if(Live(id,false) && battle.Preference(id,UnitGeneration(id))!=DefensePreferenceRecord.Absent)
                    keep.Add(id);
            if(keep.Count==0)return new CommandResult{Code=ResultCode.InvalidTarget};
            var request=order.Freeze();
            request.Targets=keep.ToArray();
            check();
            var result=world.Commit(request,player,IntPtr.Zero);
            check();
            if(result==null)throw new InvalidOperationException("Defense readback mismatch");
            if(result.Code!=ResultCode.Committed && result.Code!=ResultCode.Partial)return result;
            byte expected=order.Operation==Operation.Defend?(byte)1:(byte)2;
            int confirmed=0;
            foreach(ulong id in keep)
            {
                if(battle.Preference(id,UnitGeneration(id))==expected)++confirmed;
                QueuePreference(units[id]);
            }
            if(result.Applied<=0 || result.Applied>confirmed ||
                (result.Code==ResultCode.Committed && result.Applied!=keep.Count))
                throw new InvalidOperationException("Defense readback mismatch");
            if(keep.Count!=order.Targets.Length)result.Code=ResultCode.Partial;
            if(Trace!=null && Trace.Sample(2))Trace.Event("defense-commit",
                new {player,order.Sequence,selected=order.Targets.Length,confirmed,filter=expected});
            return result;
        }

        Binding Spawn(SpawnRecord value,bool summoned=false)
        {
            bool enemy;
            if (value==null || value.Kind!=ReplicaEntityKind.Infantry || value.Citizen ||
                value.Parent!=0 || value.CrewCount!=0 || value.CrewOwner!=0 ||
                value.State.Id<=high || value.State.Id==ulong.MaxValue || value.State.Version!=1 ||
                value.State.Health<=0 || units.Count>=Limit ||
                !world.InfantryPrefab(value.ObjectId,out enemy) ||
                (enemy && (value.State.Flags & 4)==0))
                throw new InvalidDataException("Unsupported or out-of-order infantry spawn");
            if(!Reserved.Add(value.State.Id))throw new InvalidDataException("Actor ID already used");
            high=value.State.Id;
            int prefab=value.ObjectId;
            check();
            float bornAt=value.State.HostTime;
            // Preserve the authenticated state across prefab creation.
            var initial=value.State;
            if(!host)
            {
                var map=world as ITownWorld;
                if(map==null || world.UnitGeneration(high)!=0)throw new InvalidOperationException("Invalid new unit binding");
                var owner=map.WorldBinding;
                Action guard=()=>{
                    check();
                    if(CanChangeReplicas==null || !CanChangeReplicas() || owner==null || owner!=map.WorldBinding || !owner.Matches() || currentWorld()!=owner.Root.Value)
                        throw new InvalidOperationException("Lost replica spawn boundary");
                };
                ulong local=NativePrefabs.CreateUnit(owner,prefab,enemy,guard,(entity,bar)=>{
                    ulong candidate=Native.ReadUInt64(Native.Field(entity,"m_RawData"));
                    if(localIds.ContainsKey(candidate) || world.UnitGeneration(high)!=0)
                        throw new InvalidOperationException("Duplicate spawn binding");
                    // A local bar can never be issued as a command target or
                    // owned by a second infantry root during this match.
                    if(bar.HasValue && bar.Value!=0 && !localIds.TryAdd(bar.Value,0))
                        throw new InvalidOperationException("Duplicate spawn binding");
                    battle.RememberSpawn(high,entity,bar);
                    guard();
                    world.RegisterInfantry(value,entity);
                },Trace);
                if(world.UnitGeneration(high)!=local)throw new InvalidOperationException("Unregistered replica unit");
            }
            check();
            var binding=Bind(high,prefab,enemy,!host);
            try {battle.VerifySpawn(high,binding.Token,prefab,enemy);}
            catch(Exception ex)
            {
                if(Trace!=null)Trace.Event("spawn-native-mismatch",new {id=high,prefab,enemy,error=ex.GetType().Name});
                throw;
            }
            binding.BornAt=bornAt;
            binding.Summoned=summoned;
            binding.LastHealth=initial.Health;
            // The host withholds normal motion until every peer confirms.
            // Apply the reliable pose even for a paused or short-lived unit.
            if(!host)DisplaySample(initial,binding.Token,true);
            ++Births;
            Changed("spawn",binding);
            if(summoned && Trace!=null && Trace.Sample(15))
                Trace.Event("summon-born",new {id=binding.Id,prefab,enemy,bornAt});
            return binding;
        }

        void Enqueue(Packet packet,ulong afterTown=0)
        {
            if (outbound.Count>=Backlog) throw new InvalidDataException("Unit send backlog");
            outbound.Enqueue(new Outgoing { Bytes=Protocol.Encode(packet,6),AfterTown=afterTown,RetirementId=packet.Id });
        }

        void Born(SpawnRecord value)
        {
            if (!collecting) throw new InvalidOperationException("Outside host unit collection");
            check();
            if(value==null) throw new InvalidDataException("Missing unit spawn");
            bool summoned;
            if(!timeBound)throw new InvalidOperationException("Unbound actor clock");
            var identity=new StateRecord {Id=value.State.Id,Version=value.State.Version,HostTime=sampleSeconds};
            value.State=battle.Capture(identity,world.UnitGeneration(identity.Id),true,out summoned);
            var packet=new Packet { Epoch=epoch,Kind=MessageKind.Spawn,Spawn=value };
            // Validate the complete p103 record before any native lookup.
            var bytes=Protocol.Encode(packet,6);
            if (outbound.Count>=Backlog) throw new InvalidDataException("Unit send backlog");
            outbound.Enqueue(new Outgoing { Bytes=bytes, Birth=Spawn(Protocol.Decode(bytes,6).Spawn,summoned) });
        }

        internal bool CanRetire(int count) { return count>0 && count<=Backlog-outbound.Count; }

        Dictionary<ulong,List<SpawnRecord>> crewOwners=new Dictionary<ulong,List<SpawnRecord>>();

        internal bool AwaitBirth(ulong id,bool collectingThisBoundary)
        {
            Binding item;
            if(units.TryGetValue(id,out item))
            {
                if(!host || item.Retired || item.Enemy || item.Summoned || item.Token!=world.UnitGeneration(id))
                    throw new InvalidDataException("Missing crew holder birth");
                return !item.Published;
            }
            if(!host || !collectingThisBoundary || id<=high || id==ulong.MaxValue || Reserved.Contains(id))
                throw new InvalidDataException("Missing crew holder birth");
            return true;
        }

        internal bool CrewHolder(ulong id)
        {
            return Live(id,false) && !units[id].Summoned;
        }

        readonly Dictionary<ulong,ulong> knownCrewTokens=new Dictionary<ulong,ulong>();

        void RegisterCrewToken(ulong id,ulong token)
        {
            ulong old;
            if(knownCrewTokens.TryGetValue(id,out old))
            {
                if(token!=old || LocalId(token)!=id)throw new InvalidOperationException("Native crew changed");
                return;
            }
            BindTownToken(token,id);
            knownCrewTokens.Add(id,token);
        }

        // Crew loss is a result of the host simulation, never a second
        // disband. Require the fate of every passenger in the same revision
        // and an independent read of the original local entities.
        internal void SetCrew(Dictionary<ulong,List<SpawnRecord>> owners,Dictionary<ulong,SpawnRecord> residents,
            HashSet<ulong> assigned,HashSet<ulong> releasing,ulong revision)
        {
            List<Binding> removed=null;
            foreach(var previous in crewOwners)
            {
                ulong id=previous.Key;
                List<SpawnRecord> active;
                if(owners.TryGetValue(id,out active))
                {
                    if(active.Count!=previous.Value.Count)throw new InvalidDataException("Incomplete crew outcome");
                    foreach(var member in previous.Value)
                        if(!active.Exists(p=>p.State.Id==member.State.Id))
                            throw new InvalidDataException("Incomplete crew outcome");
                    continue;
                }
                var dead=new HashSet<ulong>();
                int disbanded=0;
                foreach(var old in previous.Value)
                {
                    ulong member=old.State.Id;
                    SpawnRecord survivor;
                    if(releasing.Contains(member))++disbanded;
                    if(!residents.TryGetValue(member,out survivor))dead.Add(member);
                    else if(!survivor.Citizen || survivor.CrewOwner!=0 || survivor.State.Version!=revision ||
                        assigned.Contains(member))throw new InvalidDataException("Incomplete crew outcome");
                }
                if(disbanded!=0)
                {
                    if(disbanded!=previous.Value.Count || dead.Count!=0)
                        throw new InvalidDataException("Incomplete crew outcome");
                    continue;
                }
                if(host)
                {
                    var binding=units[id];
                    try
                    {
                        if(binding.Retired || !binding.Published || world.UnitGeneration(id)!=0)
                            throw new InvalidDataException("Incomplete crew outcome");
                        battle.VerifyReleased(previous.Value,binding.Token,dead);
                    }
                    catch
                    {
                        if(Trace!=null)Trace.Event("crew-loss-failed",new {id,revision,dead=dead.Count});
                        throw;
                    }
                    if(removed==null)removed=new List<Binding>();
                    removed.Add(binding);
                }
                if(Trace!=null && Trace.Sample(3))
                    Trace.Event(host?"crew-loss":"crew-detached",new {id,revision,dead=dead.Count,
                        survivors=previous.Value.Count-dead.Count});
            }
            if(host)
            {
                foreach(var old in crewOwners)
                    if(!owners.ContainsKey(old.Key))battle.ForgetCrew(old.Key,old.Value);
                if(revision>1)foreach(var entry in owners)
                {
                    if(crewOwners.ContainsKey(entry.Key))continue;
                    try
                    {
                        battle.RegisterCrew(entry.Key,UnitGeneration(entry.Key),entry.Value,RegisterCrewToken);
                    }
                    catch
                    {
                        if(Trace!=null)Trace.Event("crew-bind-failed",new {revision,id=entry.Key,people=entry.Value.Count});
                        throw;
                    }
                    if(Trace!=null && Trace.Sample(3))
                        Trace.Event("crew-bound",new {revision,id=entry.Key,people=entry.Value.Count});
                }
            }
            crewOwners=owners;
            if(removed!=null)foreach(var binding in removed)
            {
                binding.RemovalRecorded=true;
                Retire(binding,revision);
            }
        }

        void CheckRetirement(ulong id)
        {
            List<SpawnRecord> members;
            if(!crewOwners.TryGetValue(id,out members))return;
            int count=members.Count;
            if(Trace!=null)Trace.Event("crew-retirement-blocked",new {id,count});
            throw new InvalidDataException("Unreleased unit crew");
        }

        internal bool CanDisband(ulong id,out List<SpawnRecord> members)
        {
            crewOwners.TryGetValue(id,out members);
            return host && CrewHolder(id) && battle.CanDisband(id,units[id].Token,members);
        }

        internal void VerifyRelease(ulong id,List<SpawnRecord> members)
        {
            if(!host || world.UnitGeneration(id)!=0)throw new InvalidOperationException("Disbanded unit still bound");
            if(members!=null)battle.VerifyReleased(members,units[id].Token);
        }

        internal void ConfirmDisband(ulong id,ulong afterTown)
        {
            Binding item;
            if(!host || !units.TryGetValue(id,out item) || item.Enemy || !item.Published ||
                item.Retired || world.UnitGeneration(id)!=0)
                throw new InvalidOperationException("Disbanded unit still bound");
            item.RemovalRecorded=true;
            Retire(item,afterTown);
        }

        void Retired(ulong id, ulong token)
        {
            if (!collecting) throw new InvalidOperationException("Outside host unit collection");
            check();
            Binding item;
            if (!units.TryGetValue(id,out item) || item.Token!=token)
                throw new InvalidDataException("Stale host retirement");
            // The next native change sweep can observe the same removal.
            // Consume it once and never send another terminal deletion.
            if(item.RemovalRecorded && item.Retired && world.UnitGeneration(id)==0)
            {
                item.RemovalRecorded=false;
                return;
            }
            if(item.Retired)throw new InvalidDataException("Stale host retirement");
            Retire(item);
        }

        void Retire(Binding item,ulong afterTown=0)
        {
            CheckRetirement(item.Id);
            item.Retired=true;
            ++Retirements;
            Changed("retire",item);
            if(item.Summoned && Trace!=null && Trace.Sample(15))
                Trace.Event("summon-retired",new {id=item.Id,prefab=item.ObjectId,item.BornAt});
            // Terminal even when one of the previous state datagrams is late.
            Enqueue(new Packet { Epoch=epoch,Kind=MessageKind.Delete,Id=item.Id,Version=ulong.MaxValue },afterTown);
        }

        internal bool Receive(Channel channel, Packet packet)
        {
            bool ack=packet.Kind==MessageKind.SpawnAck;
            if (!ack && packet.Kind!=MessageKind.Spawn && packet.Kind!=MessageKind.Delete &&
                packet.Kind!=MessageKind.Defense && packet.Kind!=MessageKind.Skills) return false;
            if (ack!=host || packet.Epoch!=epoch || channel!=PacketChannels.Expected(packet) ||
                inbound.Count>=Backlog) throw new InvalidDataException("Invalid unit lifecycle packet");
            inbound.Enqueue(packet);
            return true;
        }

        void Apply(Packet packet)
        {
            Binding item;
            if (host)
            {
                // PartyHost reduces identical acknowledgements from all sealed
                // guests to one. A unit can retire before the last ack arrives.
                if (!units.TryGetValue(packet.Id,out item) || !item.Waiting)
                    throw new InvalidDataException("Unmatched infantry acknowledgement");
                item.Waiting=false;
                item.Published=!item.Retired;
                ++Acks;
                Changed("spawn-all-ack",item);
                return;
            }
            if(packet.Kind==MessageKind.Skills){ApplySkills(packet.Skills);return;}
            if(packet.Kind==MessageKind.Defense){ApplyPreference(packet.Defense);return;}
            if (packet.Kind==MessageKind.Spawn)
            {
                item=Spawn(packet.Spawn);
                Enqueue(new Packet { Epoch=epoch,Kind=MessageKind.SpawnAck,Id=item.Id });
                ++Acks;
                Changed("spawn-ack-queued",item);
                return;
            }
            if (packet.Version!=ulong.MaxValue || !units.TryGetValue(packet.Id,out item) ||
                item.Retired || UnitGeneration(item.Id)!=item.Token)
                throw new InvalidDataException("Invalid replica retirement");
            CheckRetirement(item.Id);
            item.Retired=true;
            string phase="boundary";
            var timer=System.Diagnostics.Stopwatch.StartNew();
            try
            {
                bool direct=battle.RemoveReplica(item.Id,item.Token,item.ObjectId,item.Enemy,CanChangeReplicas,ref phase);
                if(Trace!=null && Trace.Sample(46))
                    Trace.Event("unit-retire-confirmed",new {item.Id,item.ObjectId,direct,ms=timer.ElapsedMilliseconds});
            }
            catch(Exception ex)
            {
                if(Trace!=null)Trace.Event("unit-retire-failed",new {item.Id,item.ObjectId,item.Enemy,phase,ms=timer.ElapsedMilliseconds,error=ex.GetType().Name});
                throw;
            }
            ++Retirements;
            Changed("retire",item);
        }

        internal void Boundary(UdpTransport transport, double now,ulong townAcknowledged)
        {
            check();
            int budget=Burst;
            while (budget-- > 0 && inbound.Count!=0) Apply(inbound.Dequeue());
            if (host)
            {
                while (awaiting.Count!=0 && !awaiting.Peek().Waiting) awaiting.Dequeue();
                if (awaiting.Count!=0 && now-awaiting.Peek().Sent>30)
                    throw new TimeoutException("Missing party infantry acknowledgement");
                collecting=true;
                try
                {
                    world.CollectChanges(Born,Retired);
                    DiscoverUnits();
                }
                finally { collecting=false; }
                PublishPreferences();
                PublishSkills();
            }
            check();
            var channel=host ? Channel.World : Channel.Control;
            budget=Math.Min(Burst,128-transport.ReliableQueued(channel));
            while (budget-- > 0 && outbound.Count!=0)
            {
                // Control acknowledgements must cover the complete resident
                // revision even when a large batch spans several send windows.
                if(outbound.Peek().AfterTown>townAcknowledged)break;
                var item=outbound.Dequeue();
                transport.Send(channel,item.Bytes);
                if(item.AfterTown!=0 && Trace!=null && Trace.Sample(3))
                    Trace.Event("crew-release-acked",new {id=item.RetirementId,revision=item.AfterTown,townAcknowledged});
                if (item.Birth!=null)
                {
                    if (awaiting.Count>=Backlog) throw new InvalidDataException("Too many unconfirmed units");
                    item.Birth.Waiting=true;
                    item.Birth.Sent=now;
                    awaiting.Enqueue(item.Birth);
                }
            }
        }

        internal bool Live(ulong id, bool enemy)
        {
            Binding unit;
            return units.TryGetValue(id,out unit) && unit.Enemy==enemy && UnitGeneration(id)!=0 &&
                world.MatchesUnit(id,unit.Token,unit.ObjectId,enemy) && UnitGeneration(id)==unit.Token;
        }

        internal void CheckBaseline(MapReplica.Visual[] frozen,NativeOpening opening)
        {
            check();
            if(frozen==null || frozen.Length!=units.Count)
                throw new InvalidDataException("Invalid frozen unit roster");
            foreach(var visual in frozen)
            {
                Binding item;
                try
                {
                    if(!units.TryGetValue((ulong)visual.Id,out item) || item.ObjectId!=visual.ObjectId ||
                        !Live(item.Id,item.Enemy))
                        throw new InvalidOperationException("Unit binding changed during handoff");
                    opening.VerifyUnit(visual,item.Token,item.Enemy);
                    if(!Live(item.Id,item.Enemy))
                        throw new InvalidOperationException("Unit binding changed during handoff");
                    item.LastHealth=visual.Health;
                }
                catch
                {
                    if(Trace!=null)Trace.Event("frozen-unit-failed",new {id=visual.Id,prefab=visual.ObjectId});
                    throw;
                }
            }
            check();
        }

        internal bool Admits(StateRecord state)
        {
            Binding item;
            return state.Version>1 && units.TryGetValue(state.Id,out item) && item.Published &&
                !item.Retired && state.HostTime>=item.BornAt;
        }

        // A valid p103 command may belong to an adapter that is not installed.
        // Only these orders can be dispatched through the direct unit path.
        static bool DirectOrder(Operation operation)
        {
            switch (operation)
            {
                case Operation.AttackTarget:
                case Operation.Move: case Operation.AttackMove: case Operation.Patrol: case Operation.AttackPoint:
                case Operation.Stop: case Operation.ToggleHold: case Operation.QueueHold:
                    return true;
                default: return false;
            }
        }

        // A plain ground click on one unit may carry no formation preview.
        // There is no row spacing to infer. Resolve the group locally and
        // still require the authoritative roster to match it at commit.
        internal int FormationPrefab(ulong id)
        {
            return Live(id,false)?units[id].ObjectId:0;
        }

        internal FormationPlan SingleFormation(ulong id)
        {
            int prefab=FormationPrefab(id);
            if(prefab==0)return null;
            var groups=NativeFormation.Groups(currentWorld,new HashSet<int>{prefab});
            int group=0;
            foreach(int value in groups)group=value;
            if(group==0 || FormationPrefab(id)!=prefab)return null;
            return new FormationPlan{Width=1,ReferenceCount=1,Density=.5f,
                Groups=new[]{new FormationGroup{ObjectId=group}}};
        }

        internal bool ValidTargets(CommandEnvelope order)
        {
            // Garrison shares the unit checks. TownSession alone validates
            // the selected tower and seats and executes the transaction.
            if(!DirectOrder(order.Operation) && !Protocol.IsGarrison(order.Operation)) return false;
            if(order.Operation==Operation.AttackTarget && !Live(order.Target,true)) return false;
            HashSet<int> prefabs=Protocol.RequiresFormation(order.Operation)?new HashSet<int>():null;
            foreach (ulong id in order.Targets)
            {
                if(!Live(id,false)) return false;
                if(prefabs!=null)prefabs.Add(units[id].ObjectId);
                if(order.Operation==Operation.AttackPoint &&
                    !world.CanAttackPoint(id,units[id].Token,order.X,order.Z))return false;
            }
            if(prefabs!=null)
            {
                var groups=NativeFormation.Groups(currentWorld,prefabs);
                if(order.Formation==null || groups.Contains(0) || groups.Count!=order.Formation.Groups.Length)return false;
                foreach(var group in order.Formation.Groups)if(!groups.Remove(group.ObjectId))return false;
            }
            return true;
        }

        internal CommandResult Commit(CommandEnvelope order,byte player)
        {
            if(!host) throw new InvalidOperationException("Replica cannot commit");
            check();
            if(Protocol.IsDefense(order.Operation))return Defense(order,player);
            if(order.Operation==Operation.HealTarget)return Heal(order,player);
            if(Protocol.IsSkill(order.Operation))return Skill(order,player);
            if(!DirectOrder(order.Operation)) return new CommandResult { Code=ResultCode.UnsupportedState };
            if(!ValidTargets(order)) return new CommandResult { Code=ResultCode.InvalidTarget };
            return battle.Commit(order,player,this);
        }

        public ulong UnitGeneration(ulong id)
        {
            Binding item;
            if (!units.TryGetValue(id,out item) || !item.Published || item.Retired) return 0;
            if (world.UnitGeneration(id)!=item.Token)
                throw new InvalidOperationException("Unit changed without reliable retirement");
            return item.Token;
        }

        public IEnumerable<StateRecord> CaptureUnits(ActorCaptureSlice slice)
        {
            if (!host) throw new InvalidOperationException("Replica cannot capture");
            if(!timeBound)throw new InvalidOperationException("Unbound actor clock");
            // Opening bindings plus acknowledged births are the only source
            // of actors. A retired unit must never re-enter a pause snapshot.
            foreach(var item in units.Values)
            {
                if(item.Retired || !item.Published || !slice.Contains(item.Id))continue;
                var state=new StateRecord {Id=item.Id,HostTime=sampleSeconds};
                state=battle.Capture(state,UnitGeneration(item.Id));
                if (state.HostTime<item.BornAt) throw new InvalidDataException("Unit state predates spawn");
                if (item.Enemy && (state.Flags & 4)==0) throw new InvalidDataException("Missing enemy visibility");
                ++Captured;
                RecordHealth(item,state.Health);
                // Resample on the normal actor rotation. A pending sample alone
                // must not strand a pause already sending its absolute frame.
                if(!item.Enemy && sampleSeconds>=item.SkillSample+(item.Skills==null?2f:.15f))QueueSkills(item);
                yield return state;
            }
        }

        public void DisplayUnit(StateRecord state, ulong generation)
        {
            DisplaySample(state,generation,false);
        }

        void DisplaySample(StateRecord state,ulong generation,bool birth)
        {
            if (host || generation==0 || UnitGeneration(state.Id)!=generation ||
                (units[state.Id].Enemy && (state.Flags & 4)==0))
                throw new InvalidOperationException("Unsafe unit presentation");
            check();
            string failure="transform-failed";
            try
            {
                bool fogChanged,healthChanged;
                bool barChanged=battle.Display(state,generation,out fogChanged,out healthChanged,out failure);
                if(healthChanged && Trace!=null && Trace.Sample(38))
                    Trace.Event("unit-health-applied",new {state.Id,state.Version,state.HostTime,state.Health,birth});
                if(fogChanged)AppliedFog(state,birth);
                if(barChanged)
                {
                    ++BarUpdates;
                    if(BarUpdates==1 && Trace!=null)Trace.Event("bar-applied",new {state.Id,state.Version,state.BarFill});
                }
            }
            catch(Exception error)
            {
                if(Trace!=null)Trace.Event(failure,
                    new {state.Id,state.Version,state.HostTime,birth,error=error.GetType().Name});
                throw;
            }
            if(birth && Trace!=null && Trace.Sample(36))
                Trace.Event("spawn-position-applied",new {state.Id,state.Version,state.HostTime});
            if(Displayed==0 && Trace!=null)Trace.Event("transform-applied",new {state.Id,state.Version});
            ++Displayed;
            RecordHealth(units[state.Id],state.Health);
        }
    }
}
