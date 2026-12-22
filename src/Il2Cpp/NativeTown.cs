using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Both tokens are local full generations and never travel over the wire.
    internal struct BuildingReplacement
    {
        internal EntityReplacement Change;
        internal StateRecord Destination;
        internal ulong PreviousToken,CurrentToken;
    }

    // All callbacks run on the fenced owner. Resolve the original, locally
    // unlocked recipe, snapped footprint, ownership, limits and actual price
    // in QuoteTown. Only ExecuteTown may mutate the authoritative simulation.
    internal interface ITownWorld
    {
        // World identity must remain available through guarded unloading.
        NativeWorldBinding WorldBinding {get;}
        bool TownChanged { get; }
        // Includes farm fields. A zero prefab asks if any binding survives deletion.
        ulong BuildingToken(ulong id,int prefab);
        // Read both values from the local recipe. Non-farms return two zeros.
        int FarmFieldPrefab(int building,out int count);
        ulong ResourceToken(ulong id);
        // A zero prefab asks whether any binding still exists after removal.
        ulong PickableToken(ulong id,int prefab);
        bool KnownPickable(int prefab,byte kind);
        // Resolve the local display catalog and the exact generation of a
        // spell object. Zero prefab queries a just-retired local binding.
        bool KnownSpellVisual(int prefab,int projectileSource,bool alternate,bool ray);
        ulong SpellVisualToken(ulong id,int prefab);
        Native.Ref ReadRayEntity(ulong id,ulong token);
        bool PickupPending(ulong id,ulong token);
        bool KnownBuilding(int prefab);
        int DefaultUpgrade(int prefab);
        // Keep local selection and groups only. Do not redirect existing
        // orders, copy simulation components or select an unselected object.
        bool RemapBuildingViews(BuildingReplacement[] changes);
        bool IsSection(int prefab);
        bool CanLinkWalls(int a,int b);
        bool KnownWallVisual(int prefab);
        ulong WallModelToken(ulong model);
        // Copy the local renderer state, or null once the last link is gone.
        WallVisualRecord ReadWallVisual(ulong model);
        // Resolve a new host site once. Subsequent updates and removals
        // use the original locally indexed value on both peers.
        Native.Ref ReadBuildingEntity(ulong id,ulong token);
        ResultCode QuoteTown(CommandEnvelope order,byte player,out Native.Ref price);
        CommandResult ExecuteTown(CommandEnvelope order,byte player);
        IEnumerable<Packet> CaptureTown(bool initial,ulong version);
        // The ordinary construction root is already instantiated and placed.
        // Borrow it to register the UI target. PresentTown receives an update
        // for this id, never a second spawn.
        void RegisterConstruction(ulong id,int prefab,P local);
        // Detach a standalone local target, selection and UI without changing
        // ECS, running game jobs or refunding. No second Delete is presented.
        void UnregisterConstruction(ulong id,ulong token);
        void PresentTown(Packet[] changes,ResourcesRecord totals);
    }

    internal sealed partial class NativeTown : IDisposable
    {
        const string Raw="Components.RawComponents.", Price="Components.Structs.PriceBaseData";
        static readonly string[] Names={"Food","Wood","Stone","Iron","Money","Souls"};
        static readonly string[] Costs={"foodPrice","woodPrice","stonePrice","ironPrice","moneyPrice","soulsPrice"};
        static readonly string[] Other={"bonesPrice","spiritPrice","allowancePrice","spreaderPrice","deathMetalPrice"};
        readonly ITownWorld world;
        readonly Action check;

        const string Resources="Utility.ResourceUtility", Container=Resources+"/CurrentResourceEntityContainer",
            Entity="Unity.Entities.Entity", Manager="Unity.Entities.EntityManager", Prefab="Unity.Entities.Prefab";
        readonly NativeWorldBinding binding;
        readonly SessionTrace trace;
        readonly ulong[] tokens=new ulong[Names.Length];
        readonly N.SingletonReader queries;
        NativeComponents components;
        bool closed,registered;

        internal NativeTown(ITownWorld world,Action check,bool host,SessionTrace trace)
        {
            this.trace=trace;
            binding=world.WorldBinding;
            if(host)queries=new N.SingletonReader();
            this.world=world;
            this.check=check;
            foreach(var name in Names)
                N.ExactMethod(N.Class(Raw+"Current"+name),"CurrentAmount",false,"System.Int32");
        }

        static int Integer(P value,string name)
        {
            return N.Int(N.ExactObject(N.Field(value,name),N.Class("System.Int32")));
        }

        static void StockCheck(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Native stock binding changed");
        }

        const string PopulationSystem="Systems.GameStateSystems.GameStateUpdateHandler",
            PopulationField="_unemployedCitizensQuery",PopulationQuery="Unity.Entities.EntityQuery";
        bool populationBound;

        static void PopulationCheck(bool valid)
        {
            if(!valid)throw new InvalidOperationException("Native population binding changed");
        }

        // Borrow the simulation system's existing filtered query. Do not
        // dispose it, run the system, or trust a HUD total for a purchase.
        int FreePeople(string phase)
        {
            try
            {
                check();
                PopulationCheck(!closed && queries!=null && binding!=null && world.WorldBinding==binding && binding.Matches());
                if(!populationBound)
                {
                    PopulationCheck(N.FieldShape(PopulationSystem,PopulationField)==PopulationQuery);
                    N.ExactMethod(N.Class("Unity.Entities.World"),"GetExistingSystemManaged",false,
                        "Unity.Entities.ComponentSystemBase","System.Type");
                    N.ExactMethod(N.Class(PopulationSystem),"get_World",false,"Unity.Entities.World");
                    N.ExactMethod(N.Class(Manager),"IsQueryValid",false,"System.Boolean",PopulationQuery);
                    N.ExactMethod(N.Class(PopulationQuery),"CalculateEntityCount",false,"System.Int32");
                }
                P origin=binding.Root.Value;
                using(var manager=new N.Ref(N.ExactObject(N.Call(origin,"get_EntityManager"),N.Class(Manager))))
                using(var system=new N.Ref(N.ExactObject(N.Call(origin,"GetExistingSystemManaged",N.TypeOf(PopulationSystem)),N.Class(PopulationSystem))))
                {
                    P m=manager.Value,s=system.Value;
                    int version=N.Int(N.ValueCall(m,"get_Version"));
                    PopulationCheck(N.ValueCall(m,"get_World")==origin && N.Call(s,"get_World")==origin);
                    using(var query=new N.Ref(N.ExactObject(N.Field(s,PopulationField),N.Class(PopulationQuery))))
                    {
                        P q=query.Value;
                        PopulationCheck(N.Bool(N.ValueCall(m,"IsQueryValid",N.Unbox(q))));
                        int count=N.Int(N.ValueCall(q,"CalculateEntityCount"));
                        check();
                        PopulationCheck(count>=0 && !closed && world.WorldBinding==binding && binding.Matches() &&
                            N.Call(origin,"GetExistingSystemManaged",N.TypeOf(PopulationSystem))==s &&
                            N.Call(s,"get_World")==origin && N.ValueCall(m,"get_World")==origin &&
                            N.Int(N.ValueCall(m,"get_Version"))==version && N.Bool(N.ValueCall(m,"IsQueryValid",N.Unbox(q))));
                        if(!populationBound)trace.Event("population-bound",new {phase,count,version});
                        populationBound=true;
                        return count;
                    }
                }
            }
            catch
            {
                trace.Event("population-failed",new {phase});
                throw;
            }
        }

        void PrepareStock()
        {
            if(components!=null)return;
            StockCheck(N.FieldShape(Resources,"EntityContainer")==Container &&
                N.FieldShape(Container,"IsInitialized")=="System.Boolean");
            N.ValueClass(N.Class(Container));
            N.ExactMethod(N.Class("Unity.Entities.EntityQuery"),"GetSingletonEntity",false,Entity);
            var types=new List<string>{Prefab};
            foreach(var name in Names)
            {
                StockCheck(N.FieldShape(Container,name)==Entity);
                types.Add(Raw+"Current"+name);
            }
            components=new NativeComponents(types);
        }

        static N.Ref StockDirectory()
        {
            var box=new N.Ref(N.ExactObject(N.StaticField(Resources,"EntityContainer"),N.Class(Container)));
            try
            {
                StockCheck(N.Bool(N.ExactObject(N.Field(box.Value,"IsInitialized"),N.Class("System.Boolean"))));
                return box;
            }
            catch {box.Dispose();throw;}
        }

        // Verify the static container against this World independently on
        // first use. No entity index or component is inferred from the slot.
        void VerifySingleton(P manager,string type,ulong token)
        {
            P query=queries.Open(manager,type);
            N.Ref owner=null;
            try
            {
                owner=new N.Ref(query);
                StockCheck(N.Int(N.ValueCall(owner.Value,"CalculateEntityCount"))==1);
                using(var local=new N.Ref(N.ExactObject(N.ValueCall(owner.Value,"GetSingletonEntity"),N.Class(Entity))))
                    StockCheck(N.ReadUInt64(N.Field(local.Value,"m_RawData"))==token);
            }
            finally
            {
                try {N.ValueCall(query,"Dispose");}
                finally {if(owner!=null)owner.Dispose();}
            }
        }

        static N.Ref StockEntity(P container,int slot)
        {
            return new N.Ref(N.ExactObject(N.Field(container,Names[slot]),N.Class(Entity)));
        }

        void CopyStock(P manager,P debug,P container,int i,ResourcesRecord result,int[] available)
        {
            string type=Raw+"Current"+Names[i];
            using(var entity=StockEntity(container,i))
            {
                P value=entity.Value;
                ulong token=N.ReadUInt64(N.Field(value,"m_RawData"));
                StockCheck(token!=0 && (!registered || tokens[i]==token) &&
                    N.Bool(N.ValueCall(manager,"Exists",N.Unbox(value))) &&
                    !components.Has(manager,value,Prefab) && components.Has(manager,value,type));
                if(!registered)VerifySingleton(manager,type,token);
                using(var copy=components.Read(debug,value,type,"Missing native stock"))
                {
                    P raw=copy.Value;
                    using(var box=new N.Ref(N.ExactObject(N.Field(raw,"valueContainer"),N.Class(Raw+"CurrentResources"))))
                    {
                        int n=4*i;
                        result.Values[n]=Integer(raw,"value");
                        result.Values[n+1]=Integer(box.Value,"value");
                        result.Values[n+2]=Integer(box.Value,"dailyIncrease");
                        result.Values[n+3]=Integer(box.Value,"dailyDecrease");
                    }
                    if(available!=null)
                        available[i]=N.Int(N.ExactObject(N.ValueCall(raw,"CurrentAmount"),N.Class("System.Int32")));
                }
                tokens[i]=token;
            }
        }

        // Sample all six resources in one manager revision on the host.
        // A replaced directory cannot contribute part of a settlement.
        internal ResourcesRecord Stock(ulong version,int[] available,string phase="publish")
        {
            int slot=-1;
            try
            {
                check();
                StockCheck(!closed && queries!=null && binding!=null && world.WorldBinding==binding && binding.Matches());
                PrepareStock();
                var result=new ResourcesRecord{Version=version};
                P origin=binding.Root.Value;
                using(var manager=new N.Ref(N.ExactObject(N.Call(origin,"get_EntityManager"),N.Class(Manager))))
                {
                    P m=manager.Value;
                    int revision=N.Int(N.ValueCall(m,"get_Version"));
                    StockCheck(N.ValueCall(m,"get_World")==origin);
                    using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Manager+"/EntityManagerDebug"))))
                    using(var container=StockDirectory())
                        for(slot=0;slot<Names.Length;++slot)
                            CopyStock(m,debug.Value,container.Value,slot,result,available);
                    using(var current=StockDirectory())
                        for(slot=0;slot<Names.Length;++slot)
                            using(var entity=StockEntity(current.Value,slot))
                                StockCheck(N.ReadUInt64(N.Field(entity.Value,"m_RawData"))==tokens[slot] &&
                                    N.Bool(N.ValueCall(m,"Exists",N.Unbox(entity.Value))));
                    StockCheck(N.Int(N.ValueCall(m,"get_Version"))==revision && N.ValueCall(m,"get_World")==origin);
                    check();
                    StockCheck(!closed && world.WorldBinding==binding && binding.Matches());
                    if(!registered)trace.Event("stock-bound",new {count=Names.Length,revision});
                    registered=true;
                    return result;
                }
            }
            catch
            {
                trace.Event("stock-failed",new {phase,resource=slot>=0 && slot<Names.Length?Names[slot]:"directory"});
                throw;
            }
        }

        public void Dispose()
        {
            closed=true;
            if(components!=null)components.Dispose();
            components=null;
        }

        // Display counts only. Housing can be lost while residents survive.
        // Never substitute these UI values for the host's employment query.
        internal struct Population
        {
            internal readonly int Total,Capacity,Free;
            internal bool Same(Population other)
            {
                return Total==other.Total && Capacity==other.Capacity && Free==other.Free;
            }
            internal Population(int total,int capacity,int free)
            {
                if(total<0 || capacity<0 || free<0)throw new InvalidDataException("Invalid population display");
                Total=total;Capacity=capacity;Free=free;
            }
        }

        const string CommonHud="Systems.GameStateSystems.CommonState";
        bool populationHudChecked;
        static void HudCheck(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Invalid population display");
        }

        N.Ref PopulationCopy()
        {
            if(!populationHudChecked)
            {
                N.ValueClass(N.Class(CommonHud));
                HudCheck(N.FieldShape(GameState,"CommonState")==CommonHud);
                foreach(var field in new[]{"populationValue","populationMaxValue","unemployedValue"})
                    HudCheck(N.FieldShape(CommonHud,field)=="System.Int32");
                N.ExactMethod(N.Class("System.Object"),"Equals",true,"System.Boolean","System.Object","System.Object");
                populationHudChecked=true;
            }
            return new N.Ref(N.ExactObject(N.PopulationDisplay(),N.Class(CommonHud)));
        }

        static Population Counts(P copy)
        {
            return new Population(Integer(copy,"populationValue"),Integer(copy,"populationMaxValue"),
                Integer(copy,"unemployedValue"));
        }

        internal Population ReadPopulation()
        {
            check();
            HudCheck(!closed && queries!=null && binding!=null && world.WorldBinding==binding && binding.Matches());
            using(var copy=PopulationCopy())
            {
                var counts=Counts(copy.Value);
                check();
                HudCheck(!closed && world.WorldBinding==binding && binding.Matches());
                return counts;
            }
        }

        internal void PresentPopulation(Population value)
        {
            CheckDisplay();
            using(var copy=PopulationCopy())
            {
                var old=Counts(copy.Value);
                if(old.Same(value))return;
                using(var changed=PopulationCopy())
                {
                    HudCheck(N.Bool(N.Static("System.Object","Equals",copy.Value,changed.Value)));
                    N.PutInt(changed.Value,"populationValue",value.Total);
                    N.PutInt(changed.Value,"populationMaxValue",value.Capacity);
                    N.PutInt(changed.Value,"unemployedValue",value.Free);
                    CheckDisplay();
                    using(var current=PopulationCopy())
                        HudCheck(N.Bool(N.Static("System.Object","Equals",copy.Value,current.Value)));
                    N.PutPopulationDisplay(changed.Value);
                    CheckDisplay();
                    using(var actual=PopulationCopy())
                        HudCheck(N.Bool(N.Static("System.Object","Equals",changed.Value,actual.Value)));
                }
            }
        }

        const string Hud="Systems.GameStateSystems.ResourceState";
        static readonly string[] AmountFields={"foodValue","woodValue","stoneValue","ironValue","moneyValue","soulsValue"};
        static readonly string[] OtherFields={"foodMaxValue","wsiMaxValue","bonesValue","bonesMaxValue",
            "spiritValue","spiritMaxValue","deathMetalValue","deathMetalMaxValue"};
        bool displayChecked;

        static void DisplayCheck(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Invalid resource display");
        }

        void CheckDisplay()
        {
            check();
            DisplayCheck(!closed && queries==null && binding!=null && world.WorldBinding==binding && binding.Matches());
        }

        static N.Ref HudSnapshot()
        {
            return new N.Ref(N.ExactObject(N.StaticField(GameState,"ResourceState"),N.Class(Hud)));
        }

        // Reconstitute the two original representations on isolated value
        // copies only. The game's CurrentAmount determines the visible total.
        static int Amount(ResourcesRecord stock,int slot)
        {
            int offset=4*slot;
            using(var raw=new N.Ref(N.EmptyBox(N.Class(Raw+"Current"+Names[slot]))))
            using(var nested=new N.Ref(N.EmptyBox(N.Class(Raw+"CurrentResources"))))
            {
                N.PutInt(raw.Value,"value",stock.Values[offset]);
                N.PutInt(nested.Value,"value",stock.Values[offset+1]);
                N.PutInt(nested.Value,"dailyIncrease",stock.Values[offset+2]);
                N.PutInt(nested.Value,"dailyDecrease",stock.Values[offset+3]);
                N.PutValue(raw.Value,"valueContainer",nested.Value);
                return N.Int(N.ExactObject(N.ValueCall(raw.Value,"CurrentAmount"),N.Class("System.Int32")));
            }
        }

        static void CompareHud(P view,int[] amounts,int[] other)
        {
            for(int i=0;i<AmountFields.Length;++i)DisplayCheck(Integer(view,AmountFields[i])==amounts[i]);
            for(int i=0;i<OtherFields.Length;++i)DisplayCheck(Integer(view,OtherFields[i])==other[i]);
        }

        internal void PresentStock(ResourcesRecord stock)
        {
            try
            {
                CheckDisplay();
                if(!displayChecked)
                {
                    N.ValueClass(N.Class(Hud));
                    DisplayCheck(N.FieldShape(GameState,"ResourceState")==Hud);
                    foreach(string field in AmountFields)DisplayCheck(N.FieldShape(Hud,field)=="System.Int32");
                    foreach(string field in OtherFields)DisplayCheck(N.FieldShape(Hud,field)=="System.Int32");
                    displayChecked=true;
                }
                DisplayCheck(stock.Values!=null && stock.Values.Length==4*Names.Length);
                int[] amounts=new int[Names.Length],before=new int[Names.Length],other=new int[OtherFields.Length];
                for(int i=0;i<Names.Length;++i)amounts[i]=Amount(stock,i);
                bool changed=false;
                using(var next=HudSnapshot())
                {
                    for(int i=0;i<OtherFields.Length;++i)other[i]=Integer(next.Value,OtherFields[i]);
                    for(int i=0;i<Names.Length;++i)
                    {
                        before[i]=Integer(next.Value,AmountFields[i]);
                        if(before[i]==amounts[i])continue;
                        changed=true;
                        N.PutInt(next.Value,AmountFields[i],amounts[i]);
                    }
                    if(changed)
                    {
                        CompareHud(next.Value,amounts,other);
                        using(var current=HudSnapshot())CompareHud(current.Value,before,other);
                        CheckDisplay();
                        N.PutResourceDisplay(next.Value);
                    }
                }
                using(var current=HudSnapshot())CompareHud(current.Value,amounts,other);
                CheckDisplay();
                if(stock.Version==1)trace.Event("stock-display-bound",new {count=Names.Length,changed});
            }
            catch
            {
                trace.Event("stock-display-failed",new {revision=stock.Version});
                throw;
            }
        }

        static CommandResult Refuse(ResultCode code)
        {
            if(code==ResultCode.Committed || code==ResultCode.Partial)
                throw new InvalidOperationException("Invalid town refusal");
            return new CommandResult { Code=code };
        }

        // Native settlement has exactly one outcome. Partial belongs to the
        // outer command, never to an individual purchase or ticket refund.
        internal OrderResult SettleTraining(CommandEnvelope batch,byte slot,ulong id,ulong ticket)
        {
            bool refund=batch.Operation==Operation.CancelTraining;
            var single=new CommandEnvelope { Epoch=batch.Epoch, Sequence=batch.Sequence, Operation=batch.Operation,
                Targets=new[]{id}, Training=new TrainingRequest{Recipe=batch.Training.Recipe,Count=1,Ticket=ticket} };
            single.Training.Validate(single.Operation,1);
            var result=Settle(single,slot,refund,true);
            bool paid=result.Code==ResultCode.Committed;
            if((byte)result.Code>=(byte)ResultCode.Partial || result.Applied!=(paid?1:0) ||
                result.Created.Length!=0 || result.BuildItems.Length!=0 || result.Orders.Length>1)
                throw new InvalidOperationException("Ambiguous single training settlement");
            if(result.Orders.Length==1)
            {
                var item=result.Orders[0];
                if(item.Building!=id || item.Code!=result.Code ||
                    (refund?item.Ticket!=ticket:(item.Ticket!=0)!=paid))
                    throw new InvalidOperationException("Training ticket mismatch");
                return item;
            }
            if(paid && !refund)throw new InvalidOperationException("Missing new training ticket");
            return new OrderResult{Code=result.Code,Building=id,Ticket=ticket};
        }

        // A quote is a read, even when the native recipe rejects the site.
        // A balance sampled only after quoting could hide a first charge or
        // refund. Compare the live counters as well as CurrentAmount.
        void VerifySiteQuote(CommandEnvelope request,byte slot,ResourcesRecord original,int[] before,int[] scratch)
        {
            var quoted=Stock(1,scratch,"quote");
            for(int i=0;i<Names.Length;++i)
            {
                int field=-1;
                for(int j=0;j<4;++j)
                    if(original.Values[4*i+j]!=quoted.Values[4*i+j]){field=j;break;}
                bool amount=before[i]!=scratch[i];
                if(field<0 && !amount)continue;
                trace.Event("construction-quote-changed",new {slot,request.Sequence,
                    build=request.Operation==Operation.Build,resource=Names[i],field,amount});
                throw new InvalidOperationException("Construction quote changed stock");
            }
        }

        // The quote is the exact aggregate amount the original action will
        // consume or return, including multipliers, rounding and storage caps.
        // Never debit a second time or manufacture a percentage refund.
        internal CommandResult Settle(CommandEnvelope request,byte slot,bool refund,bool priced,bool alreadySet=false,int disbandPeople=1)
        {
            check();
            bool site=request.Operation==Operation.Build || request.Operation==Operation.ManageBuilding &&
                request.Management.Action==BuildingAction.Demolish;
            var before=new int[Names.Length];
            var after=new int[Names.Length];
            var original=site?Stock(1,before,"before"):null;
            var due=new int[Names.Length];
            N.Ref quote=null;
            try
            {
                var decision=world.QuoteTown(request.Freeze(),slot,out quote);
                check();
                if(site)VerifySiteQuote(request,slot,original,before,after);
                if(decision!=ResultCode.Committed) return Refuse(decision);
                if(priced!=(quote!=null))throw new InvalidOperationException("Missing or unexpected town price");
                if(priced)
                {
                    P price=N.ExactObject(quote.Value,N.Class(Price));
                    foreach(string name in Other) if(Integer(price,name)!=0) return Refuse(ResultCode.UnsupportedState);
                    int people=Integer(price,"peoplePrice");
                    if(request.Operation==Operation.Trade && people!=0)
                        throw new InvalidOperationException("Market quote mismatch");
                    if(request.Operation==Operation.Disband && (disbandPeople<1 || disbandPeople>8 || people!=disbandPeople))return Refuse(ResultCode.UnsupportedState);
                    if(people<0)throw new InvalidDataException("Invalid town price");
                    if(!refund && people>0)
                    {
                        int free=FreePeople("quote");
                        if(people>free)
                        {
                            if(trace.Sample(25))trace.Event("population-short",new {op=(int)request.Operation,free,people});
                            return Refuse(ResultCode.InsufficientPopulation);
                        }
                    }
                    for(int i=0;i<due.Length;i++)
                    {
                        int cost=Integer(price,Costs[i]);
                        if(cost<0)throw new InvalidDataException("Invalid town price");
                        if(request.Operation==Operation.Trade && cost!=(i==request.Market.Sell?request.Market.Amount:0))
                            throw new InvalidOperationException("Market quote mismatch");
                        due[i]=refund ? cost : -cost;
                    }
                }
            }
            finally {if(quote!=null)quote.Dispose();}
            if(alreadySet && (request.Operation==Operation.SetMarketRepeat ||
                request.Operation==Operation.ManageBuilding))
                return new CommandResult{Code=ResultCode.Committed,Applied=1};
            if(!site)Stock(1,before,"before");
            for(int i=0;i<due.Length;i++)
            {
                if(due[i]<0 && (long)before[i]+due[i]<0)return Refuse(ResultCode.InsufficientResources);
                if((long)before[i]+due[i]>int.MaxValue)return Refuse(ResultCode.UnsupportedState);
            }
            check();
            int beforePeople=request.Operation==Operation.Disband?FreePeople("before"):0;
            var reply=world.ExecuteTown(request.Freeze(),slot);
            check();
            if(reply==null || reply.Code==ResultCode.Partial ||
                (reply.Code==ResultCode.Committed ? reply.Applied<=0 : reply.Applied!=0))
                throw new InvalidOperationException("Ambiguous town settlement");
            if(request.Operation==Operation.Disband &&
                (long)FreePeople("after")-beforePeople!=(reply.Code==ResultCode.Committed?disbandPeople:0))
                throw new InvalidOperationException("Disband population mismatch");
            Stock(1,after,"after");
            for(int i=0;i<due.Length;i++)
                if((long)after[i]-before[i]!=(reply.Code==ResultCode.Committed?due[i]:0))
                    throw new InvalidOperationException("Town balance mismatch");
            return reply;
        }
    }
}
