using System;
using System.IO;
using System.Collections.Generic;
using DnoCoop.Core;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class TownSession
    {
        readonly Dictionary<ulong,string> saved=new Dictionary<ulong,string>();
        Dictionary<ulong,ulong> frozenCrew;
        Dictionary<ulong,int> crewPrefabs=new Dictionary<ulong,int>();
        int crewSize;
        readonly HashSet<ulong> releasing=new HashSet<ulong>();
        readonly Dictionary<ulong,SpawnRecord> residents=new Dictionary<ulong,SpawnRecord>();
        readonly Dictionary<ulong,ResourceSourceRecord> sources=new Dictionary<ulong,ResourceSourceRecord>();
        readonly Dictionary<ulong,BuildingManagementRecord> management=new Dictionary<ulong,BuildingManagementRecord>();
        readonly Dictionary<ulong,TrainingRecord> trainers=new Dictionary<ulong,TrainingRecord>();
        readonly HashSet<ulong> usedTickets=new HashSet<ulong>();
        HashSet<int> completed=new HashSet<int>();
        ResearchProgressRecord research;
        ulong catalog;

        static bool ProductionKind(MessageKind kind)
        {
            return kind==MessageKind.FarmField || kind==MessageKind.FarmDelete || SpellVisualKind(kind) || kind==MessageKind.Pickable || kind==MessageKind.PickableDelete ||
                kind==MessageKind.GlobalSpellState || kind==MessageKind.Market || kind==MessageKind.Training || kind==MessageKind.ResearchCatalog ||
                kind==MessageKind.ResearchProgress || kind==MessageKind.Resident ||
                kind==MessageKind.BuildingManagement || kind==MessageKind.ResourceSource;
        }

        static ulong ProductionVersion(Packet p)
        {
            switch(p.Kind)
            {
                case MessageKind.FarmField:return p.FarmField.Building.State.Version;
                case MessageKind.FarmDelete:return p.Version;
                case MessageKind.Pickable:return p.Pickable.Version;
                case MessageKind.PickableDelete:return p.Version;
                case MessageKind.SpellVisual:
                case MessageKind.SpellVisualState:return p.SpellVisual.Version;
                case MessageKind.SpellVisualDelete:return p.Version;
                case MessageKind.GlobalSpellState:return p.GlobalSpell.Version;
                case MessageKind.Market:return p.Market.Version;
                case MessageKind.Training:return p.Training.Version;
                case MessageKind.ResearchCatalog:return p.ResearchCatalog.Version;
                case MessageKind.ResearchProgress:return p.ResearchProgress.Version;
                case MessageKind.Resident:return p.Spawn.State.Version;
                case MessageKind.BuildingManagement:return p.Management.Version;
                case MessageKind.ResourceSource:return p.ResourceSource.Version;
                default:throw new InvalidDataException("Invalid town record");
            }
        }

        void Register(ulong id,string name,ulong next)
        {
            if(next==1)
            {
                string kind;
                Require(saved.TryGetValue(id,out kind) && kind==name);
                saved.Remove(id);
            }
            else Require(reserved.Count<700000 && reserved.Add(id));
        }

        static int Find(TrainingRecord queue,ulong ticket,int recipe)
        {
            if(queue!=null)
                for(int i=0;i<queue.Entries.Length;i++)
                    if(queue.Entries[i].Ticket==ticket && queue.Entries[i].Recipe==recipe)return i;
            return -1;
        }

        void CrewCheck(bool ok,string field,ulong member,ulong holder,ulong next)
        {
            if(ok)return;
            trace.Event("crew-rejected",new {revision=next,member,holder,field});
            throw new InvalidDataException("Invalid town crew");
        }

        // Resolve after processing the entire revision. A home is allowed
        // but the same citizen cannot work a second job while riding.
        void ValidateCrew(HashSet<ulong> assigned,ulong next)
        {
            foreach(ulong id in releasing)
            {
                SpawnRecord person;
                CrewCheck(residents.TryGetValue(id,out person) && person.Citizen && person.State.Version==next &&
                    person.CrewOwner==0 && !assigned.Contains(id),"release",id,0,next);
            }
            var owners=new Dictionary<ulong,List<SpawnRecord>>();
            int total=0;
            foreach(var person in residents.Values)
            {
                ulong member=person.State.Id,holder=person.CrewOwner;
                Require(person.Parent==0 || buildings.ContainsKey(person.Parent));
                if(next==1)
                {
                    ulong expected;
                    frozenCrew.TryGetValue(member,out expected);
                    CrewCheck(holder==expected && (holder==0 || person.ObjectId==crewPrefabs[member]),
                        "opening",member,holder,next);
                }
                if(holder==0)continue;
                CrewCheck(person.Citizen && member!=holder && !assigned.Contains(member),"occupation",member,holder,next);
                List<SpawnRecord> aboard;
                if(!owners.TryGetValue(holder,out aboard))
                {
                    CrewCheck(units.CrewHolder(holder),"holder",member,holder,next);
                    owners.Add(holder,aboard=new List<SpawnRecord>());
                }
                CrewCheck(aboard.Count<7,"capacity",member,holder,next);
                aboard.Add(person);
                ++total;
            }
            if(next==1)CrewCheck(total==frozenCrew.Count,"count",0,0,next);
            units.SetCrew(owners);
            if(total!=crewSize && (next==1 || trace.Sample(3)))
                trace.Event(host?"crew-publish":"crew-apply",new {revision=next,previous=crewSize,total,holders=owners.Count});
            crewSize=total;
        }

        // Hooks may order changes independently within a revision. Resolve
        // parent, worker, stock source and catalog links after the entire set.
        void ValidateProduction(Packet[] changes,ulong next)
        {
            var workerUpdates=new HashSet<ulong>();
            var actorUpdates=new HashSet<ulong>();
            var queues=new HashSet<ulong>();
            int index=0,count=0;
            bool progress=false;
            var done=new HashSet<int>();
            var unlock=new HashSet<int>();
            foreach(var p in changes)
            {
                switch(p.Kind)
                {
                    case MessageKind.Pickable:
                    case MessageKind.PickableDelete:
                        ValidateDrop(p,actorUpdates);
                        break;
                    case MessageKind.GlobalSpellState:
                        SpellState(p.GlobalSpell);
                        break;
                    case MessageKind.Market:
                        MarketState(p.Market);
                        break;
                    case MessageKind.ResourceSource:
                    {
                        var source=p.ResourceSource;
                        Require(actorUpdates.Add(source.Id));
                        if(!sources.ContainsKey(source.Id))
                        {
                            Require(!source.Deleted && sources.Count<100000);
                            Register(source.Id,"resourcesSourcesSaveData",next);
                        }
                        if(source.Deleted)sources.Remove(source.Id);
                        else sources[source.Id]=source;
                        break;
                    }
                    case MessageKind.Resident:
                    {
                        var citizen=p.Spawn;
                        ulong id=citizen.State.Id;
                        Require(actorUpdates.Add(id) && citizen.CrewCount==0);
                        SpawnRecord old;
                        if(residents.TryGetValue(id,out old))
                        {
                            Require(old.ObjectId==citizen.ObjectId && old.Male==citizen.Male &&
                                old.State.HostTime<=citizen.State.HostTime);
                            CrewCheck(citizen.CrewOwner==old.CrewOwner || citizen.CrewOwner==0 && citizen.Citizen &&
                                (!host || releasing.Contains(id)),"changed",id,citizen.CrewOwner,next);
                        }
                        else
                        {
                            Require(residents.Count<100000);
                            CrewCheck(next==1 || citizen.CrewOwner==0,"new",id,citizen.CrewOwner,next);
                            Register(id,"citizens",next);
                        }
                        residents[id]=citizen;
                        break;
                    }
                    case MessageKind.BuildingManagement:
                    {
                        var state=p.Management;
                        Require(workerUpdates.Add(state.Building) && (state.Building==0 || buildings.ContainsKey(state.Building)));
                        UpgradeRecipe(state,next);
                        management[state.Building]=state;
                        break;
                    }
                    case MessageKind.Training:
                    {
                        var queue=p.Training;
                        Require(queues.Add(queue.Building) && buildings.ContainsKey(queue.Building));
                        TrainingRecord old;
                        trainers.TryGetValue(queue.Building,out old);
                        Require(old==null || old.HostTime<=queue.HostTime);
                        foreach(var entry in queue.Entries)
                            if(Find(old,entry.Ticket,entry.Recipe)<0)
                                Require(usedTickets.Count<1000000 && usedTickets.Add(entry.Ticket));
                        trainers[queue.Building]=queue;
                        break;
                    }
                    case MessageKind.ResearchCatalog:
                    {
                        var chunk=p.ResearchCatalog;
                        if(index==0)count=chunk.Count;
                        Require(chunk.Index==index++ && chunk.Count==count);
                        foreach(var entry in chunk.Items)
                            Require(entry.Id>0 && (entry.Building?unlock:done).Add(entry.Id));
                        break;
                    }
                    case MessageKind.ResearchProgress:
                        Require(!progress);
                        research=p.ResearchProgress;
                        progress=true;
                        break;
                }
            }
            if(next==1)Require(saved.Count==0);
            if(index!=0)
            {
                Require(index==count && progress && completed.IsSubsetOf(done));
                catalog=next;
                completed=done;
            }
            if(progress)Require(research.CatalogVersion==catalog && !completed.Contains(research.Current));
            var assigned=new HashSet<ulong>();
            foreach(var m in management.Values)
            {
                if(m.ResourceSource!=0)
                    Require(sources.ContainsKey(m.ResourceSource) && sources[m.ResourceSource].Empty==m.SourceEmpty);
                if(m.WorkTarget.Target!=0)Require(sources.ContainsKey(m.WorkTarget.Target));
                foreach(ulong worker in m.Workers)Require(residents.ContainsKey(worker) && assigned.Add(worker));
            }
            ValidateCrew(assigned,next);
        }

        // Match the native cancellation group: start with the selected ticket,
        // then work backwards through the same recipe. A stale selection may
        // never cancel a replacement order at the same index.
        static ulong[] TrainingTickets(TrainingRequest request,TrainingRecord queue)
        {
            if(request.Ticket==0)return new ulong[request.Count];
            var tickets=new List<ulong>{request.Ticket};
            int selected=Find(queue,request.Ticket,request.Recipe);
            if(selected>=0)
                for(int i=queue.Entries.Length-1;i>=0 && tickets.Count<request.Count;i--)
                    if(i!=selected && queue.Entries[i].Recipe==request.Recipe)tickets.Add(queue.Entries[i].Ticket);
            return tickets.ToArray();
        }

        CommandResult TrainingBatch(CommandEnvelope order,byte slot)
        {
            Protocol.ValidateCommand(order);
            bool refund=order.Operation==Operation.CancelTraining;
            int recipe=order.Training.Recipe;
            var results=new List<OrderResult>();
            var expected=new Dictionary<ulong,List<TrainingEntry>>();
            var issued=new HashSet<ulong>();
            var reply=new CommandResult();
            foreach(ulong id in order.Targets)
            {
                TrainingRecord existing;
                trainers.TryGetValue(id,out existing);
                var entries=existing==null?new List<TrainingEntry>():new List<TrainingEntry>(existing.Entries);
                foreach(ulong ticket in TrainingTickets(order.Training,existing))
                {
                    var item=new OrderResult{Building=id,Ticket=ticket};
                    if(!Live(id))item.Code=ResultCode.InvalidTarget;
                    else if((buildingFlags[id]&1)!=0)item.Code=ResultCode.UnsupportedState;
                    else if(refund && Find(existing,ticket,recipe)<0)item.Code=ResultCode.StaleOrder;
                    else if(!refund && entries.Count>=TrainingRecord.MaxQueue)item.Code=ResultCode.QueueFull;
                    else item=native.SettleTraining(order,slot,id,ticket);
                    results.Add(item);
                    if(item.Code!=ResultCode.Committed)continue;
                    if(refund)Require(entries.RemoveAll(e=>e.Ticket==ticket && e.Recipe==recipe)==1);
                    else
                    {
                        Require(!usedTickets.Contains(item.Ticket) && issued.Add(item.Ticket));
                        entries.Add(new TrainingEntry{Ticket=item.Ticket,Recipe=recipe});
                    }
                    expected[id]=entries;
                    ++reply.Applied;
                }
            }
            reply.Orders=results.ToArray();
            reply.Code=reply.Applied==0?results[0].Code:
                reply.Applied==results.Count?ResultCode.Committed:ResultCode.Partial;
            if(reply.Applied!=0)
            {
                // Publish one coherent snapshot per changed trainer. A refused
                // trainer need not emit a revision merely to acknowledge a click.
                Publish(false);
                foreach(var pair in expected)
                {
                    TrainingRecord actual;
                    Require(trainers.TryGetValue(pair.Key,out actual) && actual.Version==revision &&
                        Live(pair.Key) && actual.Entries.Length==pair.Value.Count);
                    for(int i=0;i<actual.Entries.Length;i++)
                        Require(actual.Entries[i].Ticket==pair.Value[i].Ticket && actual.Entries[i].Recipe==pair.Value[i].Recipe);
                }
            }
            if(trace.Sample(3))trace.Event("training",new {revision,slot,order.Sequence,refund,count=results.Count,
                reply.Applied,code=(int)reply.Code});
            return reply;
        }

        CommandResult Production(CommandEnvelope order,byte slot)
        {
            if(Protocol.IsTraining(order.Operation))return TrainingBatch(order,slot);
            bool economic=Protocol.IsResearch(order.Operation);
            bool refund=order.Operation==Operation.CancelResearch;
            foreach(ulong id in order.Targets)if(!Live(id))return Reject(ResultCode.InvalidTarget);
            if(Protocol.IsResearch(order.Operation))
            {
                if(catalog==0)return Reject(ResultCode.UnsupportedState);
                if(refund && research.Current!=order.Research.Id)return Reject(ResultCode.StaleOrder);
                if(!refund && completed.Contains(order.Research.Id))return Reject(ResultCode.ResearchLocked);
                if(!refund && research.Current!=-1)return Reject(ResultCode.UnsupportedState);
            }
            if(order.Operation==Operation.ManageBuilding)
            {
                var setting=order.Management;
                switch(setting.Action)
                {
                    case BuildingAction.WorkTarget:
                        ulong id=setting.WorkTarget.Target;
                        if(id!=0 && (!sources.ContainsKey(id) || sources[id].Empty))return Reject(ResultCode.InvalidTarget);
                        break;
                    case BuildingAction.Workers:case BuildingAction.Radius:case BuildingAction.Pause:
                    case BuildingAction.WorkerPriority:case BuildingAction.Prioritize:
                    case BuildingAction.RestrictWood:case BuildingAction.RestrictStone:case BuildingAction.RestrictIron:
                        break;
                    default:return Reject(ResultCode.UnsupportedState);
                }
            }
            var reply=native.Settle(order,slot,refund,economic);
            if(reply.Code!=ResultCode.Committed)return reply;
            Publish(false);
            if(Protocol.IsResearch(order.Operation))
                Require(research.Version==revision && research.Current==(refund?-1:order.Research.Id));
            if(order.Operation==Operation.ManageBuilding)
            {
                if(order.Management.Global)Require(management.ContainsKey(0) && management[0].Version==revision);
                foreach(ulong id in order.Targets)Require(management.ContainsKey(id) && management[id].Version==revision);
            }
            if(order.Operation==Operation.SetRally)
            {
                foreach(ulong id in order.Targets)
                {
                    TrainingRecord queue;
                    Require(trainers.TryGetValue(id,out queue) && queue.Version==revision);
                }
            }
            if(trace.Sample(3))trace.Event("production",new {revision,slot,order.Sequence,op=(int)order.Operation,
                refund,reply.Applied,research=research.Current});
            return reply;
        }
    }
}
