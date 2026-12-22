using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static partial class Native
    {
        static int number;
        static int resource;
        internal static P Number(int v){number=v;return (P)52;}
        static readonly string[] names={"Food","Wood","Stone","Iron","Money","Souls"};
        internal static P ObjectClass(P marker)
        {
            int v=(int)marker;
            if(v>=2100 && v<2200 && Active.SelectedForJob!=null && v<2100+Active.SelectionBoxes.Count)return (P)11;
            if(v==2963 || v==2964)return (P)137;
            if(v==2969)return (P)138;
            if(v==984 || v==2961 || v==3111)return (P)87;
            return v==940 || v==701 || v==702 || v==893 || v==708 || v>=710 && v<=714?(P)11:marker;
        }
        internal static int EnumInt(string type,string name)
        {
            if(type==PlacementSystem+"/ConstructionModeType" && name=="Single")return 27;
            if(type=="UnityEngine.KeyCode" && name=="J")return 106;
            if(type=="Utility.EnumsStorage.GateParameterType")return name=="Open"?30:31;
            if(type=="Utility.EnumsStorage.UnitQueueCommandType")
                return 478+Array.IndexOf(new[]{"Attack","ForceMove","AttackInMove","Patrol"},name);
            if(type==NativeBattle.SkillType && name=="None")return 75;
            if(type==NativeBattle.SkillType)return 1<<((int)(HumanSkill)Enum.Parse(typeof(HumanSkill),name)+3);
            if(type!=NativeInput.StateType)throw new Exception("unknown unit state type");
            return name=="Defend"?10:name=="DefendPriority"?11:name=="Stop"?2:name=="Hold"?3:-1;
        }
        internal const string SpeedType="Utility.EnumsStorage.TimeSpeed";
        internal static readonly string[] SpeedValues={"Pause","FirstSpeed","SecondSpeed","ThirdSpeed"};
        internal static int EnumByte(string type,string name)
        {
            if(type==SpeedType)return Active.ClockFault=="alias-speed"?70:70+Array.IndexOf(SpeedValues,name);
            if(type=="Utility.EnumsStorage.SpellType")
                return 52+Array.IndexOf(new[]{"Meteorite","Heal","Summon","DeathRay","UndeadResurrection"},name);
            if(type=="Utility.EnumsStorage.ResourceType")return 30+Array.IndexOf(names,name);
            if(type=="Utility.EnumsStorage.UnitSearchFilter")
                return name=="Ignore"?7:name=="Defend"?8:name=="DefendPriority"?9:-1;
            if(type!=NativeInput.TimeType)throw new Exception("wrong enum");
            return 101+Array.IndexOf(new[]{"Pause","TogglePause","FirstSpeed","SecondSpeed","ThirdSpeed","Increase","Decrease"},name);
        }
        static P TownClass(string type)
        {
            if(type=="Systems.GameStateSystems.ResourceState")return (P)880;
            if(type=="Utility.ResourceUtility/CurrentResourceEntityContainer")return (P)860;
            if(type=="Components.UnitBase")return (P)102;
            if(type=="Components.Structs.UnitBaseData")return (P)103;
            if(type=="Components.Citizen")return (P)104;
            if(type=="Components.RawComponents.Summoned")return (P)105;
            if(type=="Components.RawComponents.Exploded")return (P)106;
            if(type=="Components.RawComponents.UnitOnTower")return (P)107;
            if(type=="Components.RawComponents.GhostCitizenReference")return (P)108;
            if(type=="Components.Commands.CommandViewUpdateTag")return (P)95;
            if(type=="Components.UnitSearchFilterState")return (P)96;
            if(type=="Utility.EnumsStorage.UnitSearchFilter")return (P)97;
            if(type=="Components.RawComponents.Dead")return (P)98;
            if(type=="Components.RawComponents.DelayedDestroy")return (P)99;
            if(type=="Components.RawComponents.BuildingDestroyRequest")return (P)100;
            if(type=="Components.Commands.CommandDataTag")return (P)92;
            if(type=="Components.Commands.CommandTargetData")return (P)93;
            if(type=="Unity.Entities.Disabled")return (P)94;
            if(type=="Components.Commands.CommandGroundPositionData")return (P)60;
            if(type=="Components.Commands.CommandGroundDirectionData")return (P)67;
            if(type=="Components.Commands.CommandParameterData")return (P)61;
            if(type=="Components.Commands.CommandModifyData")return (P)62;
            if(type=="Unity.Mathematics.float2")return (P)63;
            if(type=="System.Boolean")return (P)64;
            for(int i=0;i<NativeInput.Markers.Length;i++)
                if(type==NativeInput.Prefix+NativeInput.Markers[i])return (P)(200+i);
            for(int i=0;i<6;i++)if(type=="Components.RawComponents.Current"+names[i])return (P)(30+i);
            if(type=="Components.RawComponents.CurrentResources")return (P)40;
            if(type=="Components.Structs.PriceBaseData")return (P)50;
            if(type=="System.Int32")return (P)51;
            throw new Exception(type);
        }
        static readonly string[] hud={"foodValue","woodValue","stoneValue","ironValue","moneyValue","soulsValue",
            "foodMaxValue","wsiMaxValue","bonesValue","bonesMaxValue","spiritValue","spiritMaxValue","deathMetalValue","deathMetalMaxValue"};

        static readonly string[] counts={"populationValue","populationMaxValue","unemployedValue"};
        internal static P PopulationDisplay()
        {
            var d=Active;
            if(d.CurrentBoundary!=RootBoundary.Simulation ||
                !d.Host && (!d.Replica.IsolatedAtBoundary || d.LocalSteps!=0))throw new Exception("unsafe count copy");
            if(++d.CountReads==3 && d.CountFault=="overlap")++d.Census[3];
            P p=(P)(910+d.CountReads%4);
            d.CountCopies[p]=(int[])d.Census.Clone();
            return p;
        }

        internal static void PutPopulationDisplay(P copy)
        {
            var d=Active;
            if(d.Host || d.CurrentBoundary!=RootBoundary.Simulation || !d.Replica.IsolatedAtBoundary ||
                !d.Replica.FrozenAndBound || d.LocalSteps!=0 || d.CountCopies[copy][3]!=d.Census[3])
                throw new Exception("invalid population update");
            ++d.CountWrites;
            if(d.CountFault=="ignored")return;
            d.Census=(int[])d.CountCopies[copy].Clone();
            if(d.CountFault=="other")++d.Census[3];
        }

        static P ReadHud()
        {
            var d=Active;
            if(d.Host || !d.Replica.IsolatedAtBoundary || d.LocalSteps!=0 || d.CurrentBoundary!=RootBoundary.Simulation)
                throw new Exception("resource UI outside guest display fence");
            if(++d.HudReads==2 && d.HudFault=="overlap")++d.Hud[6];
            P p=(P)(881+d.HudReads%3);
            d.HudCopies[p]=(int[])d.Hud.Clone();
            return p;
        }

        internal static void PutInt(P box,string field,int value)
        {
            if(box==(P)2813 && Active.Allocated && (field=="x" || field=="y"))
            {
                if(field=="x")Active.PendingWidth=value;
                else Active.PendingCount=value;
                return;
            }
            if(box==(P)2802 && field=="maxUnitCount" && Active.Allocated){Active.DestinationCount=value;return;}
            if(Active.Host)throw new Exception("host HUD write");
            int v=(int)box;
            if(v>=910 && v<=913)
            {
                Active.CountCopies[box][Array.IndexOf(counts,field)]=value;
                return;
            }
            if(v>=870 && v<=875 && field=="value")Active.HudTemp[0]=value;
            else if(v==876)Active.HudTemp[Array.IndexOf(new[]{"","value","dailyIncrease","dailyDecrease"},field)]=value;
            else
            {
                int i=Array.IndexOf(hud,field);
                if(i<0 || i>=6)throw new Exception("unrelated HUD write");
                Active.HudCopies[box][i]=value;
            }
        }

        internal static void PutResourceDisplay(P copy)
        {
            var d=Active;
            if(d.Host || d.StockDirectories!=0 || !d.Replica.IsolatedAtBoundary || !d.Replica.FrozenAndBound ||
                d.LocalSteps!=0 || d.CurrentBoundary!=RootBoundary.Simulation)
                throw new Exception("unsafe resource display write");
            ++d.HudWrites;
            if(d.HudFault=="ignored")return;
            d.Hud=(int[])d.HudCopies[copy].Clone();
            if(d.HudFault=="capacity")++d.Hud[7];
            if(d.HudFault=="wrong")++d.Hud[1];
        }

        static P StockField(int v,string name)
        {
            var d=Active;
            if(v==860)
            {
                if(name=="IsInitialized")return (P)(d.StockFault=="uninitialized"?6400:6401);
                int offset=Array.IndexOf(names,name);
                if(offset<0)throw new Exception("unknown resource directory slot");
                return (P)(861+offset);
            }
            if(name!="m_RawData")throw new Exception("untyped stock read");
            if(v==867)return (P)9000;
            bool stale=v==862 && (d.StockFault=="before" || d.StockFault=="after" && d.TownWrites>0 ||
                d.StockFault=="rebound" && d.StockDirectories>1);
            return (P)(long)((ulong)v+(stale?1UL<<39:0));
        }
        static P StockQuery(string method)
        {
            var d=Active;
            if(d.StockSlot<0 || !d.Host)throw new Exception("no active resource lookup");
            if(method=="CalculateEntityCount")return Number(d.StockFault=="duplicate"?2:1);
            if(method=="GetSingletonEntity")return (P)(d.StockFault=="foreign"?867:861+d.StockSlot);
            if(method=="Dispose"){d.StockSlot=-1;++d.StockDisposals;return P.Zero;}
            throw new Exception("unknown stock query");
        }
        static P StockComponent(P receiver,int v,int kind)
        {
            bool present=kind==v-861+30 && Active.StockFault!="missing" || kind==91 && Active.StockFault=="prefab";
            if(receiver==(P)2)return (P)(present?6401:6400);
            if(receiver!=(P)81 || !present)throw new Exception("unknown resource type");
            ++Active.StockCopies;
            if(kind==34 && Active.StockFault=="version")++Active.Version;
            return (P)(Active.StockFault=="wrong-type"?40:kind);
        }
        static P TownField(int v,string name)
        {
            if(v>=30 && v<36)
            {
                resource=v-30;
                if(name=="valueContainer")return (P)40;
                // Keep the two native representations distinct. CurrentAmount
                // in this fixture reads the nested value, never the raw one.
                if(name=="value")return Number(Active.Stock[resource]+7);
            }
            if(v==40 && name=="value")return Number(Active.Stock[resource]);
            if(v==40 && name=="dailyIncrease")return Number(Active.Income[resource]);
            if(v==40 && name=="dailyDecrease")return Number(Active.Spent[resource]);
            if(v==50)
            {
                if(name=="peoplePrice")return Number(Active.PeopleCost);
                for(int i=0;i<6;i++)if(name==names[i].ToLowerInvariant()+"Price")return Number(Active.Quote[i]);
                if(new[]{"bonesPrice","spiritPrice","allowancePrice","spreaderPrice","deathMetalPrice"}.Contains(name))
                    return Number(0);
            }
            throw new Exception(name);
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        public bool TownTest,BadCharge,ReportDismissal;
        public int Dismissals;
        public string DisbandFault;
        public ulong UiSerial,UiRevision;
        public NativeInput? NextInput;
        public int UiArgument;
        public float UiX,UiZ,UiDirX,UiDirZ;
        public bool Accepted;
        public Func<NativeCommand,bool> Callback;
        public NativeCommand LastEvent;
        public string CommandFault;
        NativeInput? current;
        internal bool Confirming,CommandRetired;
        internal int RetireCalls;
        internal int EventCount()
        {
            var v=current.Value;
            return 2+(v.Target==0?0:1)+(v.Ground==P.Zero?0:1)+(v.Direction==P.Zero?0:1)+
                (v.Parameter==P.Zero?0:1)+(v.Modifiers==P.Zero?0:1)+(CommandFault=="extra"?1:0);
        }
        internal static void EventOwnership()
        {
            foreach(string fault in new[]{"ok","refused","retired","extra","ambiguous","view-tag","prefab",
                "missing-tag","overload","version","recycled","ignored"})
            {
                var d=new Driver(true,true){Confirming=true,CurrentBoundary=RootBoundary.None,CommandFault=fault};
                using(d.WorldBinding)
                using(var reader=new NativeCommandReader(d.WorldBinding))
                {
                    d.current=d.Input("TimeControlCommand",0,102);
                    var input=NativeCommand.AtDispatch(1,d.WorldSequence,0,(P)703,null,null,false);
                    bool copied=false,result=false,failed=false;
                    try
                    {
                        result=reader.ConsumeOwned(input,()=>{
                            copied=true;
                            if(fault=="version")++d.Version;
                            if(fault=="recycled")d.DuplicateToken=d.CommandToken^(1UL<<32);
                            return fault!="refused";
                        },()=>{});
                    }
                    catch(InvalidOperationException){failed=true;}
                    bool normal=fault=="ok" || fault=="refused";
                    Check(failed==(!normal && fault!="retired") && result==(fault=="ok") &&
                        copied==(normal || fault=="version" || fault=="recycled" || fault=="ignored") &&
                        d.RetireCalls==(normal || fault=="ignored"?1:0) && d.CommandRetired==normal,
                        "consume only exclusive command event "+fault);
                    if(normal)Check(!reader.ConsumeOwned(input,()=>{throw new Exception("copied twice");},()=>{}) &&
                        d.RetireCalls==1,"already consumed local event");
                }
            }
        }
        internal bool Producing;
        internal bool ConfirmationWindow {get{return Producing || CurrentBoundary==RootBoundary.None ||
            (Launch!=null && Launch.InsideGuestInput);}}
        internal bool Dispatching {get{return Confirming ? ConfirmationWindow :
            CurrentBoundary==RootBoundary.Simulation;}}

        internal bool Confirm(NativeInput value,CoopSession session=null)
        {
            if(current.HasValue || InQuery || InArray || !ConfirmationWindow)
                throw new Exception("unexpected confirmation boundary");
            Native.Active=this;
            current=value;
            Confirming=true;
            CommandRetired=false;
            int applied=Applied,results=Results.Count,writes=TownWrites;
            try
            {
                if(Launch==null)
                    return session.QueueConfirmed(NativeCommand.AtDispatch(value.Serial,value.World,value.TownRevision,
                        (P)703,value.Preview,value.Formation,value.ViewUpdate));
                Selected=value.Selection.Select(LocalToken).ToArray();
                if(Launch.ConsumeConfirmed(Pointer,value.Serial,value.TownRevision,(P)703,null,null,true)!=
                    NativeLaunch.Confirmation.Suppressed ||
                    Launch.ConsumeConfirmed((P)90,value.Serial,value.TownRevision,(P)703,null,null,false)!=
                    NativeLaunch.Confirmation.Suppressed)throw new Exception("foreign or preview command");
                if((Producing || Launch.InsideGuestInput) && value.Preview==null && value.Formation==null && !value.ViewUpdate)
                    return ConfirmOriginal(Producing?(P)972:(P)12);
                return Launch.ConsumeConfirmed(Pointer,value.Serial,value.TownRevision,(P)703,value.Preview,
                    value.Formation,value.ViewUpdate,ownsEvent:true,producer:Producing?(P)972:Launch.InsideGuestInput?(P)12:P.Zero)==
                    NativeLaunch.Confirmation.Queued;
            }
            finally
            {
                Confirming=false;
                current=null;
                Selected=null;
                UiX=UiZ=-999;
                UiArgument=-999;
                if(InQuery || InArray || applied!=Applied || results!=Results.Count || writes!=TownWrites)
                    throw new Exception("command retained native state or executed at confirmation");
            }
        }

        internal byte PreviewFacing;
        internal string PreviewIssue;
        internal void EnterInput(NativeInput value)
        {
            if(Launch!=null && Paused && (Connected || Host || value.Key()=="ConstructionCommands.ConstructionBuildCommand"))
            {
                if(ProducerEvent.HasValue)throw new Exception("undrained pause input");
                Accepted=false;
                ProducerEvent=value;
            }
            else if(Launch!=null)Accepted=Confirm(value);
            else NextInput=value;
        }
        internal ulong DuplicateToken;
        public ulong CommandToken {get{return DuplicateToken!=0?DuplicateToken:(1UL<<50)+current.Value.Serial;}}
        public ulong ResourceToken(ulong id)
        {
            return id==310?(Host?1UL<<33:1UL<<44)+id:0;
        }
        ulong LocalToken(ulong id)
        {
            ulong placed;
            if(!Host && id==LastSiteId && id!=0)return LastSiteToken;
            if(!Host && ReplicaSites.TryGetValue(id,out placed))return placed;
            if(id==310)return ResourceToken(id);
            if(id==780)return DropToken;
            if(id==71)return EnemyToken;
            if(id==42 || id==420)return UnitGeneration(id);
            return id+(Host?1000UL:2000UL);
        }
        public ulong CommandTargetToken
        {
            get{return LocalToken(current.Value.Target)^(CommandFault=="unbound"?1UL<<32:0UL);}
        }
        public P CommandComponent(P receiver,int k)
        {
            if(!current.HasValue || !Dispatching || !Bound || (!Host && LocalSteps!=0))
                throw new Exception("command outside dispatch");
            var v=current.Value;
            bool present=k==92?CommandFault!="missing-tag":k==91?CommandFault=="prefab":
                k==95?CommandFault=="view-tag":k==94?CommandFault=="disabled":k==93?v.Target!=0:
                k==60?v.Ground!=P.Zero:k==67?v.Direction!=P.Zero:k==61?v.Parameter!=P.Zero:
                k==62?v.Modifiers!=P.Zero:k>=200 && k<200+NativeInput.Markers.Length && CommandFault!="unknown" &&
                (v.MarkerClass==(P)k || (k==(v.MarkerClass==(P)200?201:200) && CommandFault=="ambiguous"));
            if(receiver==(P)2)return (P)(present?6401:6400);
            if(receiver!=(P)81 || !present || k>=200 || k==92)
                throw new Exception("invalid command data read");
            if(CommandFault=="version" && k==61)++Version;
            return (P)(CommandFault=="wrong-box" && k==61?60:k);
        }
        public NativeInput Input(string key,ulong target=0,int arg=0,float x=1,float z=1)
        {
            UiArgument=arg;
            UiX=x;UiZ=z;
            return new NativeInput(++UiSerial,WorldSequence,UiRevision,Native.Class(NativeInput.Prefix+key),
                (P)60,(P)61,P.Zero,target==0?new ulong[0]:new[]{target},0,null,null,false);
        }
        public void CaptureInputs(Func<NativeCommand,bool> receive)
        {
            if(!NextInput.HasValue)return;
            Callback=receive;
            var value=NextInput.Value;
            NextInput=null;
            current=value;
            try
            {
                var local=value.Selection.Select(LocalToken).ToArray();
                if(CommandFault=="stale-selection")local[0]^=1UL<<32;
                LastEvent=Selected!=null?NativeCommand.AtDispatch(value.Serial,value.World,value.TownRevision,
                    (P)703,value.Preview,value.Formation,value.ViewUpdate):
                    new NativeCommand(value.Serial,value.World,value.TownRevision,(P)703,
                    CommandFault=="recycled"?CommandToken^(1UL<<32):CommandToken,local,
                    value.Preview,value.Formation,value.ViewUpdate);
                Accepted=receive(LastEvent);
            }
            finally { current=null; }
        }
        public int[] Explored={1,0,1,0},Visible={0,0,1,0};
        public int FogWrites,FogChecks;
        public bool FailFog;
        public void ReadVisibility(int offset,int count,out IReadOnlyList<int> explored,out IReadOnlyList<int> visible)
        {
            if(offset==0 && count==4){explored=Explored;visible=Visible;return;}
            explored=new ArraySegment<int>(Explored,offset,count);
            visible=new ArraySegment<int>(Visible,offset,count);
        }
        public void PresentVisibility(FogRecord p,bool verifyRenderer)
        {
            if(Host || !Bound || LocalSteps!=0)throw new Exception("unsafe visibility");
            ++FogWrites;
            if(verifyRenderer)++FogChecks;
            if(FailFog)p.Visible[0]^=1;
            Array.Copy(p.Explored,0,Explored,p.Offset,p.Explored.Length);
            Array.Copy(p.Visible,0,Visible,p.Offset,p.Visible.Length);
        }
        public int[] Stock=new[]{30,50,8,4,30,1},Income=new int[6],Spent=new int[6],Quote=new int[6];
        public int PeopleCost,People=3,TownWrites,Displays,Quotes;
        public int ActiveResearch=-1,SourceRemaining,Residents,Workers;
        public bool Unlocked;
        public ulong WorkPoint,Producer;
        public int Seat=-1,GroundOrders,FormationOrders;
        public ulong SecondTower,OccupiedTower;
        public CommandEnvelope LastUnit,LastGarrison;
        public CommandResult UnitOrder(CommandEnvelope command)
        {
            if(Protocol.RequiresFormation(command.Operation))
            {
                if(!command.Targets.SequenceEqual(new ulong[]{42,420}))throw new Exception("wrong formation");
                ++FormationOrders;
            }
            else
            {
                if(command.Targets.Length!=1 || (command.Targets[0]!=42 && command.Targets[0]!=420))
                    throw new Exception("wrong unit");
                ++Applied;
            }
            LastUnit=command;
            return new CommandResult{Code=ResultCode.Committed,Applied=command.Targets.Length};
        }
        public byte Primary=1,Secondary=1;
        public int Preferences,PreferenceWrites;
        public bool NoFilter,IgnorePreference;
        public void DisplayDefense(DefensePreferenceRecord state,ulong generation)
        {
            if(Host || !Bound || LocalSteps!=0 || !Replica.IsolatedAtBoundary ||
                generation!=UnitGeneration(state.Id))throw new Exception("unsafe AI filter presentation");
            if(state.Id==42)Primary=state.Filter;
            else if(state.Id==420)Secondary=state.Filter;
            else throw new Exception("unregistered defense target");
            ++Preferences;
        }

        public bool SiegeReady;
        public float GroundX,GroundZ;
        public bool BadPoint,LostSiege;
        public int GroundCopies;
        public bool CanAttackPoint(ulong id,ulong generation,float x,float z)
        {
            return SiegeReady && id==42 && generation==Friendly && Math.Abs(x)<25 && Math.Abs(z)<25;
        }
        public void TowerFrame(bool wrong)
        {
            var towers=new List<GarrisonTower>{new GarrisonTower{Id=Producer,Size=2,Slots=new GarrisonSlot[64]}};
            if(SecondTower!=0)towers.Add(new GarrisonTower{Id=SecondTower,Size=2,Slots=new GarrisonSlot[64]});
            if(Seat>=0)towers.Single(t=>t.Id==OccupiedTower).Slots[Seat].Unit=42;
            var soldier=new GarrisonUnit{Id=42,View=17,Tower=OccupiedTower,
                Inside=Seat>=0,Slot=(ushort)(wrong?12:Math.Max(0,Seat))};
            foreach(var part in GarrisonChunk.Split(new GarrisonFrame{Version=1,Baseline=true,Towers=towers.ToArray(),Units=new[]{soldier}}))
                changes.Add(new Packet{Kind=MessageKind.Garrison,Garrison=part});
        }
        public TrainingRecord Queue,SecondQueue;
        ulong nextTicket=700,catalog;
        public void TrainingFixture(bool create)
        {
            if(!Host || Queue.Entries.Length!=(create?0:TrainingRecord.MaxQueue-1))
                throw new Exception("unexpected batch training fixture state");
            if(create)
            {
                var barracks=new BuildingRecord{ObjectId=330,Children=new[]{new BuildingChildState()},
                    State=new StateRecord{Id=999,X=15,Z=15,RotationW=1,Health=100}};
                Buildings.Add(999,barracks);
                changes.Add(new Packet{Kind=MessageKind.BuildingSpawn,Building=barracks});
                SecondQueue=new TrainingRecord{Building=999};
                changes.Add(new Packet{Kind=MessageKind.Training,Training=SecondQueue});
                Queue.Entries=Enumerable.Range(0,TrainingRecord.MaxQueue-1).Select(i=>
                    new TrainingEntry{Recipe=19,Ticket=++nextTicket,Remaining=4,Duration=4}).ToArray();
            }
            else
            {
                if(SecondQueue.Entries.Length!=0 || !Buildings.Remove(999))throw new Exception("unexpected remaining batch");
                Queue.Entries=new TrainingEntry[0];
                changes.Add(new Packet{Kind=MessageKind.Delete,Id=999});
            }
            changes.Add(new Packet{Kind=MessageKind.Training,Training=Queue});
        }
        public void AddProduction(ulong id)
        {
            Producer=id;
            SourceRemaining=10;
            Residents=1;
            changes.Add(new Packet{Kind=MessageKind.ResourceSource,ResourceSource=new ResourceSourceRecord{
                Id=310,Amount=10,Maximum=10}});
            changes.Add(new Packet{Kind=MessageKind.Resident,Spawn=new SpawnRecord{
                Kind=ReplicaEntityKind.Resident,Citizen=true,ViewId=11,ObjectId=21,Parent=id,
                State=new StateRecord{Id=311,RotationW=1,Health=5}}});
            Queue=new TrainingRecord{Building=id,OwnsProgress=false};
            changes.Add(new Packet{Kind=MessageKind.Training,Training=Queue});
            Tech(true);
        }
        public void Tech(bool includeCatalog)
        {
            if(includeCatalog)
                foreach(var part in ResearchCatalogChunk.Create(1,Unlocked?new[]{91}:new int[0],new[]{330}))
                    changes.Add(new Packet{Kind=MessageKind.ResearchCatalog,ResearchCatalog=part});
            changes.Add(new Packet{Kind=MessageKind.ResearchProgress,ResearchProgress=new ResearchProgressRecord{
                Current=ActiveResearch,Progress=ActiveResearch==-1?0:.25f,Speed=1}});
        }
        public void UpdateWorkers()
        {
            changes.Add(new Packet{Kind=MessageKind.BuildingManagement,Management=new BuildingManagementRecord{
                Building=Producer,Flags=1,WorkerCapacity=3,WorkerLimit=Workers,Workers=Workers==1?new ulong[]{311}:new ulong[0],
                ResourceSource=WorkPoint,SourceEmpty=WorkPoint!=0 && SourceRemaining==0,
                WorkTarget=new WorkTargetState{Target=WorkPoint}}});
        }
        public void Harvest()
        {
            if(!Host || Paused || Workers!=1 || WorkPoint!=310 || SourceRemaining!=10)throw new Exception("bad harvest");
            Stock[1]+=SourceRemaining;
            Income[1]+=SourceRemaining;
            SourceRemaining=0;
            changes.Add(new Packet{Kind=MessageKind.ResourceSource,ResourceSource=new ResourceSourceRecord{
                Id=310,Amount=0,Maximum=10,Flags=1}});
            UpdateWorkers();
        }
        public void CompleteTraining()
        {
            if(!Host || Paused || Queue.Entries.Length!=1)throw new Exception("unexpected training completion");
            Queue.Entries=new TrainingEntry[0];
            changes.Add(new Packet{Kind=MessageKind.Training,Training=Queue});
            Trained=true;
        }
        internal int PopulationQueries,PopulationChecks;
        internal string PopulationFault,CountFault;
        internal int[] Census={0,0,0,88};
        internal int CountReads,CountWrites,CountOnDemolition;
        internal readonly Dictionary<P,int[]> CountCopies=new Dictionary<P,int[]>();
        public readonly List<CommandResult> Results=new List<CommandResult>();
        public readonly Dictionary<ulong,BuildingRecord> Buildings=new Dictionary<ulong,BuildingRecord>();
        readonly List<Packet> changes=new List<Packet>();
        ulong nextBuilding=150;
        public bool TownChanged {get{return changes.Count>0;}}
        internal int StockDirectories,StockSlot=-1,StockDisposals,StockCopies;
        internal string StockFault,HudFault;
        internal int HudWrites,HudReads;
        internal int[] Hud={0,0,0,0,0,0,100,150,2,3,4,5,6,7},HudTemp;
        internal readonly Dictionary<P,int[]> HudCopies=new Dictionary<P,int[]>();
        internal bool RefuseBuilding;
        internal string BuildingFault;
        internal int FrozenReads;
        public bool KnownBuilding(int prefab){return !RefuseBuilding && (prefab==330 || prefab==331 || prefab==334 || prefab==335 || IsSection(prefab));}
        public BuildingRecord ReadFrozenBuilding(ulong id,ulong token)
        {
            if(id!=57 && (!OpeningWalls || id!=58) || token!=BuildingToken(id,OpeningWalls?332:330) || !Frozen || CurrentBoundary!=RootBoundary.Simulation)
                throw new Exception("early or unfenced building read");
            ++FrozenReads;
            var b=Buildings[id];
            if(BuildingFault=="health")b.State.Health--;
            if(BuildingFault=="orientation")b.Orientation++;
            if(BuildingFault=="position")b.State.Z++;
            if(BuildingFault=="late" && FrozenReads==2)b.State.X++;
            return b;
        }
        internal void AddOpeningBuilding()
        {
            if(OpeningWalls){AddWallPair();return;}
            var b=new BuildingRecord{ObjectId=330,Orientation=1,Children=new[]{new BuildingChildState()},
                State=new StateRecord{Id=57,X=17,Z=22,RotationW=1,Health=250}};
            Buildings.Add(57,b);
            if(OpeningFarm)
            {
                PlaceFields(57,Enumerable.Range(0,5).Select(i=>new BuildPlacement{X=17+i,Z=25}).ToArray());
                if(!Host)changes.Clear();
            }
            if(Host)changes.Add(new Packet{Kind=MessageKind.BuildingSpawn,Building=b});
        }
        public bool IsSection(int prefab){return prefab==332;}
        public ulong BuildingToken(ulong id,int prefab)
        {
            ulong site;
            if(!Host && ReplicaSites.TryGetValue(id,out site))return site;
            if(id==57 && BuildingFault=="display-change" && Displays>0)return 777;
            if(id==57 && BuildingFault=="replaced" && FrozenReads>0)return 777;
            BuildingRecord b;
            FarmFieldRecord row;
            if(FieldRows.TryGetValue(id,out row))b=row.Building;
            else if(!Buildings.TryGetValue(id,out b))return 0;
            if(Match!=null && actors!=null && actors.BuildingToken(id,0)!=0)
            {
                ++BuildingLookups;
                return actors.BuildingToken(id,prefab);
            }
            return prefab==0 || b.ObjectId==prefab?id+(Host?1000UL:2000UL):0;
        }
        public ResultCode QuoteTown(CommandEnvelope c,byte player,out Native.Ref price)
        {
            price=null;
            if(!Host || !Bound || !TownTest)throw new Exception("unauthorized quote");
            ++Quotes;
            if(SiteFault=="quote-charge")Stock[1]-=30;
            if(SiteFault=="quote-refund")Stock[1]+=30;
            if(SiteFault=="quote-ledger")++Spent[1];
            if(SiteFault=="quote-refused"){--Stock[1];return ResultCode.InvalidPosition;}
            Quote=new int[6];
            PeopleCost=0;
            if(UpgradeCommand(c))
            {
                bool start=c.Management.Action==BuildingAction.Upgrade;
                if(start && UpgradeLocked)return ResultCode.ResearchLocked;
                Quote[1]=(start?UpgradeCost:6)*c.Targets.Length;
                price=new Native.Ref((P)50);
                return ResultCode.Committed;
            }
            if(ControlOrder(c))
            {
                if(c.Management.Action==BuildingAction.Repair)
                {
                    Quote[1]=c.Management.Value==1?RepairCost:1;
                    price=new Native.Ref((P)50);
                }
                return ResultCode.Committed;
            }
            if(c.Operation==Operation.GlobalSpell)
            {
                if(c.Spell.Action!=SpellAction.Cast)return ResultCode.Committed;
                if(c.Spell.X<0)return ResultCode.InvalidPosition;
                Quote[5]=SpellCost;
                price=new Native.Ref((P)50);
                return ResultCode.Committed;
            }
            if(c.Operation==Operation.Pickup)
                return Drop!=null && c.Target==Drop.Id && !PickupHeld?ResultCode.Committed:ResultCode.InvalidTarget;
            if(c.Operation==Operation.Trade || c.Operation==Operation.SetMarketRepeat)
            {
                if(c.Targets.Single()!=MarketBuilding)return ResultCode.InvalidTarget;
                if(c.Operation==Operation.SetMarketRepeat)return ResultCode.Committed;
                if(InFlight)return ResultCode.UnsupportedState;
                Quote[c.Market.Sell]=c.Market.Amount+(MarketIssue=="market-quote"?1:0);
            }
            else if(c.Operation==Operation.Disband)
            {
                if(OpeningCrew)
                {
                    if(c.Targets.Single()!=42 || Friendly==0)throw new Exception("wrong vehicle quote");
                    PeopleCost=CrewFault=="price"?1:2;
                }
                else
                {
                    if(!Recruit || c.Targets.Single()!=420)throw new Exception("wrong disband quote");
                    PeopleCost=TrainedCrew || DisbandFault=="crew-price"?2:1;
                }
                Quote[4]=1;
            }
            else if(c.Operation==Operation.Build && IsSection(c.Build.ObjectId))
            {
                var cell=c.Build.Sections.Single();
                if(cell.Z==0 || Buildings.Values.Any(b=>b.MinX==cell.X && b.MinZ==cell.Z))return ResultCode.InvalidPosition;
                Quote[1]=12;
            }
            else if(c.Operation==Operation.Build)
            {
                if(c.Build.Fields.Any(p=>p.X<0))return ResultCode.InvalidPosition;
                if(c.X<0 || Buildings.Values.Any(b=>b.State.X==c.X && b.State.Z==c.Z))
                    return ResultCode.InvalidPosition;
                if(c.Build.ObjectId==331)return ResultCode.ResearchLocked;
                PeopleCost=1;
                Quote[1]=30;
                Quote[2]=2;
            }
            else if(c.Operation==Operation.ManageBuilding && c.Management.Action==BuildingAction.Demolish)
            {
                foreach(ulong id in c.Targets)
                {
                    bool unfinished=(Buildings[id].Flags&1)!=0;
                    if(IsSection(Buildings[id].ObjectId))Quote[1]+=unfinished?12:6;
                    else{Quote[1]+=unfinished?30:15;Quote[2]+=unfinished?2:1;}
                }
            }
            else if(Protocol.IsResearch(c.Operation))
            {
                if(c.Research.Id!=91)return ResultCode.InvalidTarget;
                Quote[4]=c.Operation==Operation.StartResearch?6:4;
            }
            else if(Protocol.IsTraining(c.Operation))
            {
                if(c.Training.Count!=1 || c.Targets.Length!=1)throw new Exception("must quote one order at a time");
                if(!Unlocked)return ResultCode.ResearchLocked;
                if(c.Training.Recipe!=17)return ResultCode.InvalidTarget;
                PeopleCost=1;
                Quote[4]=2;
            }
            else if(c.Operation==Operation.SetRally || c.Operation==Operation.ManageBuilding ||
                Protocol.IsGarrison(c.Operation) || c.Operation==Operation.SwapTowerSlots)
                return ResultCode.Committed;
            else return ResultCode.UnsupportedState;
            price=new Native.Ref((P)50);
            return ResultCode.Committed;
        }
        void ChangeStock(bool refund)
        {
            for(int i=0;i<6;i++)
            {
                Stock[i]+=refund?Quote[i]:-Quote[i];
                (refund?Income:Spent)[i]+=Quote[i];
            }
            if(BadCharge)Stock[1]--;
        }
        public CommandResult ExecuteTown(CommandEnvelope c,byte player)
        {
            if(!Host || !TownTest)throw new Exception("non-host execution");
            ++TownWrites;
            var result=new CommandResult{Code=ResultCode.Committed,Applied=1};
            if(UpgradeCommand(c))return ExecuteUpgrade(c);
            if(ControlOrder(c))return ExecuteControl(c);
            if(c.Operation==Operation.GlobalSpell)return ApplySpell(c,player);
            if(c.Operation==Operation.Pickup)
            {
                ++PickupWrites;
                LastUnit=c;
                PickupHeld=PickupIssue!="pickup-queue";
                if(PickupIssue=="pickup-credit")Stock[1]+=Drop.Amount;
                return result;
            }
            if(c.Operation==Operation.Trade || c.Operation==Operation.SetMarketRepeat)
                return ExecuteMarket(c);
            if(c.Operation==Operation.Disband)
            {
                if(OpeningCrew)
                {
                    if(c.Targets.Single()!=42 || Friendly==0)throw new Exception("wrong vehicle target");
                    People+=CrewFault=="population"?1:2;
                    Census[2]+=2;
                    Friendly=0;
                    ReportDriver=true;
                    if(CrewFault!="omitted")Passenger(0);
                }
                else
                {
                    if(c.Targets.Single()!=420 || !Recruit)throw new Exception("wrong disband target");
                    People+=TrainedCrew || DisbandFault=="population"?2:1;
                    if(TrainedCrew){Census[2]+=2;Passenger(0);}
                    if(DisbandFault!="bound"){Recruit=false;ReportDismissal=true;}
                }
                ChangeStock(true);
                ++Dismissals;
                result.Created=new[]{525UL};
                if(DisbandFault!="resident")
                    changes.Add(new Packet{Kind=MessageKind.Resident,Spawn=new SpawnRecord{
                        Kind=ReplicaEntityKind.Resident,Citizen=true,ViewId=11,ObjectId=21,
                        State=new StateRecord{Id=525,RotationW=1,Health=5}}});
            }
            else if(c.Operation==Operation.Build)
            {
                ChangeStock(false);
                ulong id=++nextBuilding;
                var b=new BuildingRecord{ObjectId=c.Build.ObjectId,Orientation=c.Build.Orientation,
                    Flags=1,Children=new[]{new BuildingChildState()},
                    State=new StateRecord{Id=id,X=c.X,Z=c.Z,RotationW=1,Health=50}};
                if(IsSection(b.ObjectId))
                {
                    var cell=c.Build.Sections.Single();
                    b.MinX=b.MaxX=cell.X;b.MinZ=b.MaxZ=cell.Z;
                    b.State.X=cell.X;b.State.Z=cell.Z;
                }
                Buildings.Add(id,b);
                var notice=b;
                if(Match!=null)
                {
                    // The producer only knows the order. Terrain height, real
                    // construction HP and quaternion live on the host root.
                    notice=new BuildingRecord{ObjectId=b.ObjectId,Orientation=b.Orientation,
                        Flags=b.Flags,Children=b.Children,State=b.State};
                    b.State.Y=2.75f;
                    b.State.Health=43;
                    b.State.RotationY=b.Orientation==2?1:-.70710677f;
                    b.State.RotationW=b.Orientation==2?0:.70710677f;
                }
                changes.Add(new Packet{Kind=MessageKind.BuildingSpawn,Building=notice});
                if(c.Build.Fields.Length!=0)PlaceFields(id,c.Build.Fields);
                result.Created=new[]{SiteFault=="wrong-id"?id+1:id};
            }
            else if(Protocol.IsResearch(c.Operation))
            {
                bool cancel=c.Operation==Operation.CancelResearch;
                ChangeStock(cancel);
                ActiveResearch=cancel?-1:c.Research.Id;
                Tech(false);
            }
            else if(Protocol.IsTraining(c.Operation) || c.Operation==Operation.SetRally)
            {
                var queue=c.Targets.Single()==Producer?Queue:SecondQueue;
                if(queue.Building!=c.Targets[0])throw new Exception("wrong trainer");
                if(c.Operation==Operation.SetRally){queue.RallyX=c.X;queue.RallyZ=c.Z;queue.HasRally=true;}
                else
                {
                    bool cancel=c.Operation==Operation.CancelTraining;
                    ChangeStock(cancel);
                    if(cancel)
                    {
                        if(!queue.Entries.Any(e=>e.Recipe==c.Training.Recipe && e.Ticket==c.Training.Ticket))
                            throw new Exception("wrong cancellation ticket");
                        queue.Entries=queue.Entries.Where(e=>e.Ticket!=c.Training.Ticket).ToArray();
                    }
                    else
                    {
                        ulong ticket=++nextTicket;
                        var entry=new TrainingEntry{Recipe=c.Training.Recipe,Ticket=ticket,Remaining=5,Duration=5};
                        queue.Entries=queue.Entries.Concat(new[]{entry}).ToArray();
                        result.Orders=new[]{new OrderResult{Building=queue.Building,Ticket=ticket,Code=ResultCode.Committed}};
                    }
                }
                if(!changes.Any(p=>p.Training==queue))changes.Add(new Packet{Kind=MessageKind.Training,Training=queue});
            }
            else if(Protocol.IsGarrison(c.Operation) || c.Operation==Operation.SwapTowerSlots)
            {
                LastGarrison=c;
                Seat=c.Operation==Operation.EnterTower?0:c.Operation==Operation.SwapTowerSlots?1:-1;
                OccupiedTower=Seat<0?0:Seat==0?c.Target:c.Targets[0];
                TowerFrame(false);
            }
            else if(c.Management.Action!=BuildingAction.Demolish)
            {
                if(c.Management.Action==BuildingAction.WorkTarget)WorkPoint=c.Management.WorkTarget.Target;
                else Workers=c.Management.Value;
                UpdateWorkers();
            }
            else
            {
                ChangeStock(true);
                foreach(ulong id in c.Targets)
                {
                    if(CountOnDemolition>0)Census[0]=CountOnDemolition;
                    RemoveWallLinks(id);
                    RemoveFields(id);
                    Buildings.Remove(id);
                    if(SiteFault!="no-delete")changes.Add(new Packet{Kind=MessageKind.Delete,Id=id});
                }
                result.Applied=c.Targets.Length;
            }
            return result;
        }
        public void Finish(ulong id)
        {
            Buildings[id].Flags=0;
            changes.Add(new Packet{Kind=MessageKind.Building,Building=Buildings[id]});
        }
        internal ulong CrewShown;
        internal void Casualty()
        {
            changes.Add(new Packet{Kind=MessageKind.Delete,Id=31});
        }
        internal void Passenger(ulong owner)
        {
            changes.Add(new Packet{Kind=MessageKind.Resident,Spawn=new SpawnRecord{
                Kind=ReplicaEntityKind.Resident,Citizen=true,ViewId=11,ObjectId=CrewFault=="wire-kind"?22:21,
                CrewOwner=owner,State=new StateRecord{Id=31,RotationW=1,Health=5}}});
            if(CrewFault=="wire-worker")changes.Add(new Packet{Kind=MessageKind.BuildingManagement,
                Management=new BuildingManagementRecord{Building=57,Flags=1,WorkerCapacity=3,
                    WorkerLimit=1,Workers=new ulong[]{31},WorkTarget=new WorkTargetState{}}});
        }

        public IEnumerable<Packet> CaptureTown(bool initial,ulong version)
        {
            if(!Host)throw new Exception("guest town capture");
            UiRevision=version;
            var assembler=new GarrisonAssembler();
            foreach(var p in changes)
            {
                if(p.Garrison!=null)
                {
                    var frame=assembler.Add(p.Garrison);
                    if(frame!=null)
                    {
                        frame.Version=version;
                        foreach(var chunk in GarrisonChunk.Split(frame))yield return new Packet{Kind=MessageKind.Garrison,Garrison=chunk};
                    }
                    continue;
                }
                if(initial && FarmFault=="field-wire" && p.FarmField!=null)
                {
                    // Only corrupt the wire copy. The frozen ECS stays at its original location.
                    var f=p.FarmField;
                    var b=f.Building;
                    p.FarmField=new FarmFieldRecord{Farm=f.Farm,Slot=f.Slot,HasHealth=f.HasHealth,
                        Building=new BuildingRecord{ObjectId=b.ObjectId,Children=b.Children,State=b.State}};
                    p.FarmField.Building.State.Z+=.5f;
                }
                if(initial && BuildingFault=="wire" && p.Building!=null)
                    p.Building=new BuildingRecord{ObjectId=330,Orientation=0,Children=new[]{new BuildingChildState()},
                        State=p.Building.State};
                if(p.Kind==MessageKind.WallLink)p.WallLink.Version=version;
                else if(p.Kind==MessageKind.EntityReplacement)p.Replacement.Version=version;
                else if(p.Pickable!=null)p.Pickable.Version=version;
                else if(p.SpellVisual!=null)p.SpellVisual.Version=version;
                else if(p.GlobalSpell!=null)p.GlobalSpell.Version=version;
                else if(p.Market!=null)p.Market.Version=version;
                else if(p.FarmField!=null)p.FarmField.Building.State.Version=version;
                else if(p.Building!=null)p.Building.State.Version=version;
                else if(p.ResourceSource!=null)p.ResourceSource.Version=version;
                else if(p.Management!=null)p.Management.Version=version;
                else if(p.Spawn!=null)p.Spawn.State.Version=version;
                else if(p.Training!=null)p.Training.Version=version;
                else if(p.ResearchCatalog!=null)p.ResearchCatalog.Version=catalog=version;
                else if(p.Kind==MessageKind.ResearchProgress)
                {
                    p.ResearchProgress.Version=version;
                    p.ResearchProgress.CatalogVersion=catalog;
                }
                else p.Version=version;
                yield return p;
            }
            changes.Clear();
        }
        internal readonly Dictionary<ulong,float[]> SitePoses=new Dictionary<ulong,float[]>();
        internal readonly Dictionary<ulong,float> SiteHealth=new Dictionary<ulong,float>();
        internal readonly Dictionary<ulong,byte> SiteFacings=new Dictionary<ulong,byte>();
        internal readonly Dictionary<ulong,ulong> ReplicaSites=new Dictionary<ulong,ulong>();
        internal int SiteDrains;
        internal int SiteInstances,SiteSetters,SiteTurns,SiteHpWrites,SiteBindings;
        internal int SiteDeletes,SiteReads,SiteDetaches,RemovingPrefab;
        internal ulong RemovingSite,LastSiteId,LastSiteToken;
        internal bool SiteDestroyed;
        internal ulong SiteSerial;
        internal bool SiteCreating;
        internal byte SiteFacing,NextFacing;
        internal float SiteHp,SiteTimer;
        internal Action OnFreeze;
        internal void SyntheticSites(int count)
        {
            for(int i=0;i<count;i++)
            {
                var site=new BuildingRecord{ObjectId=330,Flags=1,Children=new[]{new BuildingChildState()},
                    State=new StateRecord{Id=++nextBuilding,X=20+i,Z=3,RotationW=1,Health=50}};
                Buildings.Add(site.State.Id,site);
                changes.Add(new Packet{Kind=MessageKind.BuildingSpawn,Building=site});
            }
        }
        internal string SiteFault;
        internal P NewSite()
        {
            if(Host || SiteCreating || TransformReady || Writes!=0 || LocalSteps!=0 || !Replica.IsolatedAtBoundary)
                throw new Exception("overlapping construction");
            ++Version;
            SiteDestroyed=false;
            SiteCreating=true;
            SiteSerial=SiteFault=="alias"?Friendly:(1UL<<37)+(ulong)++SiteInstances;
            SiteFacing=0;
            SiteTimer=2.5f;
            SiteHp=250;
            return (P)3200;
        }
        public void RegisterConstruction(ulong id,int prefab,P local)
        {
            if(Host || !SiteCreating || local!=(P)3200 || !TransformReady || Writes!=10 || SiteTimer!=2.5f ||
                !Replica.IsolatedAtBoundary || LocalSteps!=0 || CurrentBoundary!=RootBoundary.Simulation ||
                CatalogKey!=prefab || Buildings.ContainsKey(id) || id==57)
                throw new Exception("wrong construction registration");
            ++SiteBindings;
            if(SiteFault!="register")
            {
                ReplicaSites.Add(id,SiteSerial);
                SitePoses.Add(id,(float[])ShownPose.Clone());
                SiteHealth.Add(id,SiteHp);
                SiteFacings.Add(id,SiteFacing);
            }
            Writes=0;
            SiteCreating=TransformReady=false;
        }
        public void UnregisterConstruction(ulong id,ulong token)
        {
            if(Host || id!=RemovingSite || token!=SiteSerial || ReplicaSites[id]!=token ||
                LocalSteps!=0 || !Replica.IsolatedAtBoundary || CurrentBoundary!=RootBoundary.Simulation)
                throw new Exception("invalid local selection removal");
            ++SiteDetaches;
            if(SiteFault=="retained")return;
            if(SiteFault=="replaced")++Version;
            LastSiteId=id;
            LastSiteToken=token;
            ReplicaSites.Remove(id);
            SitePoses.Remove(id);
            SiteHealth.Remove(id);
            SiteFacings.Remove(id);
            Buildings.Remove(id);
        }
        public void PresentTown(Packet[] packets,ResourcesRecord totals)
        {
            if(Host || !Replica.FrozenAndBound || LocalSteps!=0)throw new Exception("unsafe town apply");
            UiRevision=totals.Version;
            var assembler=new GarrisonAssembler();
            foreach(var p in packets)
            {
                if(p.Kind==MessageKind.WallLink || p.Kind==MessageKind.WallLinkDelete)ShowWall(p);
                else if(p.Kind==MessageKind.Delete && p.Id==31 && OpeningCrew)
                {
                    if(CrewShown!=42 || PassengerGone)throw new Exception("wrong passenger removed");
                    PassengerGone=true;CrewShown=0;
                }
                else if(p.Kind==MessageKind.Delete)
                {
                    if(!Buildings.ContainsKey(p.Id))throw new Exception("duplicate building removal");
                    if(SiteFault!="linked-retained")
                    {
                        ReplicaSites.Remove(p.Id);
                        SitePoses.Remove(p.Id);
                        SiteHealth.Remove(p.Id);
                        SiteFacings.Remove(p.Id);
                    }
                    Buildings.Remove(p.Id);
                }
                else if(p.Kind==MessageKind.FarmDelete)FieldRows.Remove(p.Id);
                else if(p.FarmField!=null)FieldRows[p.FarmField.Building.State.Id]=p.FarmField;
                else if(p.Garrison!=null)
                {
                    var frame=assembler.Add(p.Garrison);
                    if(frame!=null)
                    {
                        OccupiedTower=frame.Units[0].Tower;
                        Seat=OccupiedTower==0?-1:frame.Units[0].Slot;
                    }
                }
                else if(p.Kind==MessageKind.PickableDelete){Drop=null;++Gone;}
                else if(p.Pickable!=null)Drop=p.Pickable;
                else if(p.SpellVisual!=null || p.Kind==MessageKind.SpellVisualDelete)ShowSpell(p);
                else if(p.GlobalSpell!=null)Magic=p.GlobalSpell;
                else if(p.Market!=null)Exchange=p.Market;
                else if(p.ResourceSource!=null)SourceRemaining=p.ResourceSource.Amount;
                else if(p.Spawn!=null)
                {
                    ++Residents;
                    if(p.Spawn.State.Id==31)CrewShown=p.Spawn.CrewOwner;
                    if(p.Spawn.State.Id==525){++People;++Dismissals;}
                }
                else if(p.Management!=null)
                {
                    Workers=p.Management.Workers.Length;
                    WorkPoint=p.Management.ResourceSource;
                    ControlFlags[p.Management.Building]=p.Management.Flags;
                    Overrides[p.Management.Building]=p.Management.OverrideNextLevel;
                }
                else if(p.Training!=null)
                {
                    if(p.Training.Building==999)SecondQueue=p.Training;
                    else Queue=p.Training;
                }
                else if(p.ResearchCatalog!=null)Unlocked=p.ResearchCatalog.Items.Any(item=>!item.Building && item.Id==91);
                else if(p.Kind==MessageKind.ResearchProgress)ActiveResearch=p.ResearchProgress.Current;
                else
                {
                    var b=p.Building;
                    var s=b.State;
                    if(totals.Version==1 && (!Buildings.ContainsKey(s.Id) || p.Kind!=MessageKind.Building || s.Y!=2))
                        throw new Exception("opening building recreated or shifted vertically");
                    if(ReplicaSites.ContainsKey(s.Id) && !Buildings.ContainsKey(s.Id))
                    {
                        if(p.Kind!=MessageKind.Building || SiteFacings[s.Id]!=b.Orientation || SiteHealth[s.Id]!=s.Health ||
                            !SitePoses[s.Id].SequenceEqual(new[]{s.X,s.Y,s.Z,s.RotationX,s.RotationY,s.RotationZ,s.RotationW}))
                            throw new Exception("duplicate spawn or unplaced building");
                    }
                    Buildings[s.Id]=b;
                }
            }
            for(int i=0;i<6;i++)
            {
                Stock[i]=totals.Values[4*i+1];Income[i]=totals.Values[4*i+2];Spent[i]=totals.Values[4*i+3];
            }
            ++Displays;
        }
    }

    static void TownFailures()
    {
        var facts=new NativeSaveFacts(14,-119,5,381,4,false,new int[0],new int[0],
            new[]{new NativeSaveFacts.Entity(42,"units",17,false,1)});
        var driver=Native.Active=new Driver(false);
        using(var log=new SessionTrace(null,false,new LobbySelection{Epoch=31}))
        {
            Func<bool,TownSession> create=host=>{
                var units=new BattleUnits(host,31,facts,driver,()=>{},()=>driver.Pointer);
                var town=new TownSession(host,31,facts,driver,()=>{},log,units,new Dictionary<ulong,WorldTransfer.Building>(),null,new List<WorldTransfer.Wall>(),new Dictionary<ulong,ulong>());
                town.Begin(host?6:1,0);
                return town;
            };
            var hostSession=create(true);
            var guest=create(false);
            byte[] receipt=TownSession.Receipt(31,1,false);
            Invalid(()=>hostSession.ReceiveControl(Channel.Control,1,receipt),"town receipt before publication");
            Invalid(()=>hostSession.ReceiveControl(Channel.Control,3,receipt),"town receipt outside party");
            Invalid(()=>hostSession.ReceiveControl(Channel.Control,2,TownSession.Receipt(30,1,false)),"foreign receipt epoch");
            Invalid(()=>guest.ReceiveControl(Channel.Control,0,TownSession.Receipt(31,1,true)),"grant before baseline");
            Invalid(()=>guest.ReceiveControl(Channel.Control,0,receipt),"receipt sent to guest");
            var stock=new Packet{Kind=MessageKind.Resources,Epoch=31,Resources=new ResourcesRecord{Version=2}};
            Invalid(()=>hostSession.Receive(Channel.World,stock),"client cannot replace shared stock");
            Invalid(()=>guest.Receive(Channel.State,stock),"no unordered stock");
            Invalid(()=>guest.Receive(Channel.World,stock),"bare stock without population cannot end a revision");
            var display=new NativeTown.Population(16,14,4);
            byte[] frame=TownSession.StockFrame(31,stock.Resources,display);
            Invalid(()=>hostSession.ReceiveStock(Channel.World,frame),"guest cannot publish a census");
            Invalid(()=>guest.ReceiveStock(Channel.State,frame),"population uses reliable World");
            Invalid(()=>guest.ReceiveStock(Channel.World,TownSession.StockFrame(32,stock.Resources,display)),"foreign census epoch");
            Invalid(()=>guest.ReceiveStock(Channel.World,frame.Take(19).ToArray()),"missing stock");
            foreach(int i in new[]{4,6,10,14,18})
            {
                var broken=(byte[])frame.Clone();
                broken[i]=255;
                Invalid(()=>guest.ReceiveStock(Channel.World,broken),"header or negative count at "+i);
            }
            var wrong=frame.Take(19).Concat(Protocol.Encode(new Packet{Epoch=31,Kind=MessageKind.Heartbeat},6)).ToArray();
            Invalid(()=>guest.ReceiveStock(Channel.World,wrong),"only resources can terminate a town revision");
            Check(guest.ReceiveStock(Channel.World,frame),"valid overcapacity display admitted");
            Invalid(()=>guest.Boundary(null,0,0),"missing stock revision");
            Check(driver.Displays==0 && driver.TownWrites==0,"invalid batches never reach presenter");
            var shifted=driver.Input("UnitTrainCommand",1,17);
            shifted.Modifiers=(P)62;
            var training=guest.Translate(shifted.Key(),shifted);
            Check(training.Training.Count==5 && training.Training.Recipe==17,"native shift requests five recruits");
            var attack=driver.Input("UnitCommands.UnitAttackCommand",42,1);
            attack.Target=71;
            var attackOrder=guest.Translate(attack.Key(),attack);
            Check(attackOrder.Operation==Operation.AttackTarget && attackOrder.Target==71 && attackOrder.Append,
                "resolved attack mode survives releasing shift");
            foreach(string key in new[]{"UnitCommands.UnitMoveAttackCommand","UnitCommands.UnitPatrolCommand"})
            {
                var path=driver.Input(key,42,0,11,15);
                path.Modifiers=(P)62;
                path.Direction=(P)67;
                driver.UiDirX=.6f;driver.UiDirZ=-.8f;
                Check(guest.Translate(path.Key(),path)==null,"dragged facing requires its preview "+key);
                path.Formation=new FormationPlan{Width=1,ReferenceCount=1,Density=.5f,
                    Groups=new[]{new FormationGroup{ObjectId=17}}};
                var order=guest.Translate(path.Key(),path);
                Check(order.Mode==CommandMode.Replace && order.X==11 && order.Z==15 &&
                    order.DirectionX==.6f && order.DirectionZ==-.8f,"resolved command and facing "+key);
                driver.UiDirZ=float.NaN;
                Invalid(()=>guest.Translate(path.Key(),path),"non-finite facing "+key);
                driver.UiDirZ=1.1f;
                Invalid(()=>guest.Translate(path.Key(),path),"invalid facing "+key);
            }
            foreach(var speed in new byte[]{0,1,2,4})
            {
                var state=new SessionTimeState{Version=3,Speed=speed,LastSpeed=2};
                Check(driver.Input("TimeControlCommand",0,102).Time(state)==(speed==0?SessionTimeAction.Resume:SessionTimeAction.Pause)
                    && driver.Input("TimeControlCommand",0,106).Time(state)==(speed==0?SessionTimeAction.Normal:
                        speed==1?SessionTimeAction.Double:SessionTimeAction.Quadruple)
                    && driver.Input("TimeControlCommand",0,107).Time(state)==(speed>2?SessionTimeAction.Double:
                        speed>1?SessionTimeAction.Normal:SessionTimeAction.Pause),"native time keys at speed "+speed);
            }
            var baseline=WorldFixture.Baseline();
            var receiver=new VisibilitySession(false,31,baseline,driver,()=>{},log);
            var sender=new VisibilitySession(true,31,baseline,driver,()=>{},log);
            Func<ulong,Packet> region=v=>new Packet{Kind=MessageKind.Fog,Epoch=31,Fog=new FogRecord{
                TotalCells=4,Version=v,Explored=new[]{1,1,1,0},Visible=new[]{0,1,1,0}}};
            Invalid(()=>sender.Receive(Channel.Bootstrap,region(1)),"guest cannot publish vision");
            Invalid(()=>receiver.Receive(Channel.World,region(1)),"visibility on wrong channel");
            var bad=region(1);bad.Fog.TotalCells=5;
            Invalid(()=>receiver.Receive(Channel.Bootstrap,bad),"grid size drift");
            bad=region(1);bad.Epoch=32;
            Invalid(()=>receiver.Receive(Channel.Bootstrap,bad),"foreign visibility epoch");
            receiver.Receive(Channel.Bootstrap,region(2));
            receiver.Receive(Channel.Bootstrap,region(2));
            receiver.Receive(Channel.Bootstrap,region(1));
            Check(driver.FogWrites==0,"no visibility updates inside packet callback");
            receiver.Boundary(null);
            Check(driver.FogWrites==1 && log.SkippedFog==2 && driver.Visible[1]==1,"late or duplicate vision ignored");
            driver.FailFog=true;
            receiver.Receive(Channel.Bootstrap,region(3));
            try{receiver.Boundary(null);throw new Exception("fog readback");}
            catch(InvalidOperationException e){Check(e.Message=="Visibility display mismatch","verify copied fog after presentation");}
        }
    }
    static CommandEnvelope Build(float x,byte facing)
    {
        return new CommandEnvelope{Operation=Operation.Build,X=x,Z=3,Build=new BuildRequest{ObjectId=330,Orientation=facing}};
    }
    static CommandEnvelope Remove(ulong id)
    {
        return new CommandEnvelope{Operation=Operation.ManageBuilding,Targets=new[]{id},
            Management=new BuildingManagementRequest{Action=BuildingAction.Demolish}};
    }
    static CommandResult Issue(CoopSession[] sessions,Driver[] drivers,Action poll,int slot,CommandEnvelope c,ResultCode expected)
    {
        int index=drivers[slot].Results.Count;
        Check(sessions[slot].Submit(c),"accepted "+c.Operation+" slot "+slot);
        Wait(()=>drivers[slot].Results.Count>index,poll);
        var result=drivers[slot].Results[index];
        Check(result.Code==expected && result.Player==slot,"settled "+c.Operation+" "+expected+" slot "+slot);
        return result;
    }
    static CommandResult Click(Driver player,NativeInput input,Action poll,ResultCode code=ResultCode.Committed)
    {
        int index=player.Results.Count;
        player.EnterInput(input);
        poll();
        Check(player.Accepted,"native event entered shared command stream "+input.Key());
        Wait(()=>player.Results.Count>index,poll);
        var result=player.Results[index];
        Check(result.Code==code,"native event acknowledged "+input.Key()+" "+code);
        return result;
    }
    static void NoClick(Driver player,NativeInput input,Action poll,string label)
    {
        int index=player.Results.Count;
        player.EnterInput(input);
        poll();
        Check(!player.Accepted && player.Results.Count==index,label);
    }
    static void TrainedPassengers(CoopSession[] sessions,Driver[] d,Action poll,string issue)
    {
        var h=d[0];
        foreach(var p in d)p.TrainedCrew=p.Released=p.TownTest=true;
        Wait(()=>sessions.All(s=>s.Running),poll);
        d[1].NextInput=d[1].Input("TimeControlCommand",0,102);
        Wait(()=>d.All(v=>!v.Paused),poll);
        int before=h.People;
        if(issue=="late-crew")
        {
            h.Passenger(0);
            Wait(()=>d[1].Residents==1,poll);
            h.Trained=true;
            Wait(()=>d[1].Recruit && d[1].Preferences==2,poll);
        }
        else h.Trained=issue!="missing";
        h.CrewFault=issue;
        h.Passenger(420);
        ulong frozen=h.LocalSteps;
        if(issue=="wait")
        {
            Action delayed=delegate {
                for(int i=0;i<2;i++)
                {
                    d[i].CurrentBoundary=RootBoundary.Initialization;
                    sessions[i].BeforeInitialization();
                    d[i].CurrentBoundary=RootBoundary.Simulation;
                }
                sessions[0].Boundary();
                sessions[1].Boundary();
            };
            Wait(()=>d[1].Recruit,delayed);
            for(int i=0;i<5;i++)delayed();
            Check(!d[2].Recruit && h.LocalSteps==frozen && d[1].Residents==0 && h.CrewBoxes==0,
                "birth cannot publish its passengers before the last peer acknowledges");
        }
        if(issue=="wait" || issue=="late-crew")
        {
            Wait(()=>d.Skip(1).All(v=>v.CrewShown==420),poll);
            Check(h.CrewBoxes==1 && h.CrewReads==1 && h.LocalSteps>frozen && d.Skip(1).All(v=>v.CrewBoxes==0 &&
                v.Recruit && v.CrewReads==0 && v.LocalSteps==0),"verified new crew on the original trained vehicle "+issue);
            var peer=d[d.Length-1];
            Click(peer,peer.Input("UnitCommands.UnitDisbandCommand",420),poll);
            Wait(()=>d.Skip(1).All(v=>!v.Recruit && v.CrewShown==0 && v.Dismissals==1),poll);
            Check(h.People==before+2 && h.CrewBoxes==1 && h.CrewReads==2 && h.TownWrites==1,
                "new driver and original passenger release once through the same order");
            foreach(var s in sessions)s.Dispose();
            var log=File.ReadAllText(sessions[0].TracePath);
            Check(log.Contains("crew-bound") && log.Contains("crew-release-acked") &&
                (issue!="wait" || log.IndexOf("crew-birth-wait")>=0 && log.IndexOf("crew-birth-ready")>log.IndexOf("crew-birth-wait")),
                "trained crew identity and receipt diagnostics");
            return;
        }
        Action attempt=()=>Wait(()=>d[1].CrewShown!=0,poll);
        if(issue=="missing")Invalid(attempt,"no birth in the registration callback");
        else Abort(attempt,h,"invalid new crew "+issue);
        Check(h.LocalSteps==frozen && d[1].CrewShown==0 && d[1].Residents==0 && h.TownWrites==0 &&
            File.ReadAllText(sessions[0].TracePath).Contains(issue=="missing"?"crew-birth":"crew-bind-failed"),
            "new crew failure leaves no partial resident revision "+issue);
    }

    static void CrewLoss(CoopSession[] sessions,Driver[] d,Action poll,string issue)
    {
        var h=d[0];
        foreach(var p in d)p.OpeningCrew=p.Released=p.TownTest=p.CombatLoss=true;
        Wait(()=>sessions.All(s=>s.Running),poll);
        int free=h.Census[2],money=h.Stock[4];
        bool killed=issue=="killed" || issue=="marked" || issue=="fake";
        if(issue!="bound"){h.Friendly=0;h.ReportDriver=true;}
        h.CrewFault=issue;
        if(killed){h.Casualty();--h.Census[0];}
        else if(issue!="orphan"){h.Passenger(0);++h.Census[2];}
        if(issue=="killed" || issue=="survived" || issue=="marked")
        {
            Wait(()=>d.Skip(1).All(v=>v.Removals==1),poll);
            Check(d.All(v=>v.Stock[4]==money && v.Dismissals==0 && v.TownWrites==0 && v.Friendly==0 &&
                v.Census[2]==free+(killed?0:1) && v.Census[0]==h.Census[0]) &&
                d.Skip(1).All(v=>v.CrewShown==0 && v.PassengerGone==killed && v.LocalSteps==0),
                "authoritative siege loss without disband compensation "+issue);
            NoClick(d[1],d[1].Input("UnitCommands.UnitDisbandCommand",42),poll,"no refund after destruction");
            foreach(var s in sessions)s.Dispose();
            string log=File.ReadAllText(sessions[0].TracePath);
            Check(log.Contains("crew-loss") && log.Contains("crew-release-acked") &&
                sessions.Skip(1).All(s=>File.ReadAllText(s.TracePath).Contains("crew-detached")),
                "reliable crew outcome before retirement "+issue);
            return;
        }
        if(issue=="bound" || issue=="orphan")Invalid(poll,"unverified retirement "+issue);
        else Abort(poll,h,"inconsistent native loss "+issue);
        Check(d[1].Removals==0 && d[1].CrewShown==42 && d[1].LocalSteps==0 &&
            File.ReadAllText(sessions[0].TracePath).Contains(issue=="orphan"?"crew-retirement-blocked":"crew-loss-failed"),
            "no partial casualty or fake death "+issue);
    }

    static void ReleaseCrew(CoopSession[] sessions,Driver[] d,Action poll,string issue)
    {
        var h=d[0];
        foreach(var p in d)p.OpeningCrew=p.Released=p.TownTest=true;
        Wait(()=>sessions.All(s=>s.Running),poll);
        int before=h.People,money=h.Stock[4],free=h.Census[2];
        var player=issue=="host"?h:d[1];
        h.CrewFault=issue;
        var input=player.Input("UnitCommands.UnitDisbandCommand",42);
        if(issue=="host" || issue=="guest")
        {
            var receipt=Click(player,input,poll);
            Wait(()=>d.All(v=>v.Friendly==0 && v.Dismissals==1 && v.Stock[4]==money+1),poll);
            Check(receipt.Applied==1 && h.People==before+2 && h.TownWrites==1 && h.CrewReads==3 &&
                d.Skip(1).All(v=>v.LocalSteps==0 && v.CrewShown==0 && v.TownWrites==0 && v.Removals==1 &&
                    v.Census[2]==free+2 && v.CrewReads==2),"one driver plus original passenger released once "+issue);
            NoClick(player,input,poll,"replayed crew order cannot pay twice");
            var partner=player==h?d[1]:h;
            NoClick(partner,partner.Input("UnitCommands.UnitDisbandCommand",42),poll,"partner cannot dismiss retired vehicle");
            Check(h.People==before+2 && h.TownWrites==1 && h.Stock[4]==money+1,"no second credit");
            return;
        }
        if(issue=="price" || issue=="protected")
        {
            Click(player,input,poll,issue=="price"?ResultCode.UnsupportedState:ResultCode.InvalidTarget);
            Check(h.TownWrites==0 && h.People==before && h.Stock[4]==money && h.Friendly!=0,"short quote cannot release any crew");
            return;
        }
        player.NextInput=input;
        Action attempt=()=>Wait(()=>player.Results.Count!=0,poll);
        if(issue=="omitted")Invalid(attempt,"incomplete crew release");
        else Abort(attempt,h,"crew release refused "+issue);
        string reason=issue=="population"?"disband-population":issue=="omitted"?"crew-rejected":"crew-native";
        Check(File.ReadAllText(sessions[0].TracePath).Contains(reason) && player.Results.Count==0 &&
            h.TownWrites==(issue=="reverse" || issue=="double"?0:1) && player.Removals==0 &&
            player.CrewShown==42 && player.LocalSteps==0 && player.Stock[4]==money,"no partial passenger result "+issue);
    }

    static void CountPlay(CoopSession[] s,Driver[] d,Action poll,string fault)
    {
        var h=d[0];var g=d[1];
        h.TownTest=g.TownTest=g.Released=true;
        g.CountFault=fault;
        if(fault=="ok")
        {
            Wait(()=>s.All(x=>x.Running),poll);
            Check(g.Census.SequenceEqual(new[]{16,14,4,88}) && g.CountWrites==1 && h.CountWrites==0,
                "overcapacity and free people displayed without replacing local fields");
            h.Census[2]=0;
            Wait(()=>g.UiRevision==2,poll);
            Check(g.Census[2]==0 && g.Stock[1]==50 && !h.TownChanged && h.TownWrites==0 && g.CountWrites==2,
                "population change alone reaches a paused guest");
            Issue(s,d,poll,1,Build(2,2),ResultCode.Committed);
            Wait(()=>g.UiRevision==3,poll);
            Check(g.Census.SequenceEqual(new[]{16,14,0,88}) && g.Stock[1]==20 && g.CountWrites==2 &&
                h.People==3 && g.PopulationQueries==0,"HUD count never overrides host employment query");
            Issue(s,d,poll,0,Remove(h.Buildings.Keys.Single()),ResultCode.Committed);
            Wait(()=>g.UiRevision==4,poll);
            Check(g.CountWrites==2 && g.Stock[1]==50 && g.LocalSteps==0,"unchanged census coalesced across refund");
            // The game updates its singleton without posting a town event.
            // Only the authoring peer has a live stock directory.
            int written=h.TownWrites;
            h.Stock[0]+=3;h.Stock[5]+=1;
            Wait(()=>g.UiRevision==5,poll);
            Check(g.Stock[0]==h.Stock[0] && g.Stock[5]==h.Stock[5] && g.Hud[0]==h.Stock[0] &&
                g.Hud[5]==h.Stock[5] && g.CountWrites==2 && !h.TownChanged && g.LocalSteps==0,
                "stock without a town notification reaches both original guest counters");
            h.Income[1]+=4;h.Spent[4]+=1;
            Wait(()=>g.UiRevision==6,poll);
            Check(g.Income[1]==h.Income[1] && g.Spent[4]==h.Spent[4] && h.TownWrites==written &&
                g.TownWrites==0 && g.StockDirectories==0,"daily changes alone use the same authoritative revision");
            int samples=h.StockCopies;
            Wait(()=>h.StockCopies>=samples+6,poll);
            Check(h.UiRevision==6 && g.UiRevision==6 && g.Displays==6 && !h.TownChanged,
                "unchanged counters do not produce more network batches");
            return;
        }
        Abort(()=>Wait(()=>s.All(x=>x.Running),poll),g,"population "+fault);
        var log=File.ReadAllText(s[1].TracePath);
        Check(log.Contains("population-display") && !log.Contains("town-ready") &&
            g.CountWrites==(fault=="overlap" || fault=="shape"?0:1) && g.LocalSteps==0 && h.CountWrites==0,
            "no acknowledgement after population display failure "+fault);
    }

    static void PopulationPlay(CoopSession[] s,Driver[] d,Action poll,string fault)
    {
        var h=d[0];var g=d[1];
        h.TownTest=g.TownTest=g.Released=true;
        Wait(()=>s.All(x=>x.Running),poll);
        h.PopulationFault=fault;
        if(fault=="ok")
        {
            h.People=0;
            Issue(s,d,poll,1,Build(2,1),ResultCode.InsufficientPopulation);
            Issue(s,d,poll,0,Build(2,1),ResultCode.InsufficientPopulation);
            Check(h.TownWrites==0 && d.All(v=>v.Stock[1]==50 && v.Buildings.Count==0),"refused before either purchase");
            h.People=1;
            Issue(s,d,poll,1,Build(2,1),ResultCode.Committed);
            Wait(()=>g.Stock[1]==20,poll);
            Check(h.PopulationQueries==3 && h.PopulationChecks==6 && g.PopulationQueries==0 &&
                g.PopulationChecks==0 && g.LocalSteps==0 && h.TownWrites==1 && g.TownWrites==0,
                "guest can build with a newly free resident during pause");
            foreach(var x in s)x.Dispose();
            var trace=File.ReadAllText(s[0].TracePath);
            Check(trace.Contains("population-bound") && trace.Contains("population-short"),"population diagnostics");
            return;
        }
        Check(s[1].Submit(Build(2,1)),"guest requests a paid structure");
        Abort(()=>Wait(()=>g.Results.Count!=0,poll),h,"invalid native population query "+fault);
        var log=File.ReadAllText(s[0].TracePath);
        Check(log.Contains("population-failed") && log.Contains("population-binding") &&
            d.All(v=>v.Stock[1]==50 && v.Buildings.Count==0 && v.TownWrites==0) &&
            g.Results.Count==0 && g.LocalSteps==0 && g.PopulationQueries==0,"no charges after "+fault);
    }

    static void TrainingPlay(CoopSession[] s,Driver[] d,Action poll)
    {
        Driver h=d[0];
        ulong id=h.Producer;
        int writes=h.TownWrites;
        h.TrainingFixture(true);
        Wait(()=>d.All(v=>v.Queue.Entries.Length==39 && v.SecondQueue!=null),poll);
        var shift=d[1].Input("UnitTrainCommand",id,17);
        shift.Modifiers=(P)62;
        var one=Click(d[1],shift,poll,ResultCode.Partial);
        Wait(()=>d.All(v=>v.Queue.Entries.Length==40 && v.Stock[4]==18),poll);
        Check(one.Orders.Length==5 && one.Applied==1 && one.Orders[0].Ticket==h.Queue.Entries[39].Ticket &&
            one.Orders.Skip(1).All(v=>v.Code==ResultCode.QueueFull && v.Ticket==0) && h.TownWrites==writes+1,
            "shift recruits into final queue slot without rejecting the batch");
        var both=new CommandEnvelope{Operation=Operation.Train,Targets=new[]{id,999UL},
            Training=new TrainingRequest{Recipe=17,Count=1}};
        var mixed=Issue(s,d,poll,2,both,ResultCode.Partial);
        Wait(()=>d.All(v=>v.SecondQueue.Entries.Length==1 && v.Stock[4]==16),poll);
        Check(mixed.Applied==1 && mixed.Orders[0].Code==ResultCode.QueueFull && mixed.Orders[0].Building==id &&
            mixed.Orders[1].Building==999 && mixed.Orders[1].Ticket==h.SecondQueue.Entries[0].Ticket,
            "full first trainer does not block second trainer");
        var cancel=d[2].Input("UnitTrainCancelCommand",id,39);
        cancel.Modifiers=(P)62;
        var refunded=Click(d[2],cancel,poll);
        Wait(()=>d.All(v=>v.Queue.Entries.Length==39 && v.Stock[4]==18),poll);
        Check(refunded.Orders.Length==1 && refunded.Orders[0].Ticket==one.Orders[0].Ticket &&
            h.Queue.Entries.All(e=>e.Recipe==19),"shift cancellation leaves other recipes untouched");
        shift=h.Input("UnitTrainCommand",999,17);
        shift.Modifiers=(P)62;
        var five=Click(h,shift,poll);
        Check(five.Applied==5 && five.Orders.Select(e=>e.Ticket).Distinct().Count()==5,"five purchases have distinct tickets");
        var batch=new CommandEnvelope{Operation=Operation.Train,Targets=new[]{999UL},
            Training=new TrainingRequest{Recipe=17,Count=3}};
        Issue(s,d,poll,1,batch,ResultCode.Committed);
        Wait(()=>d.All(v=>v.Stock[4]==2 && v.SecondQueue.Entries.Length==9),poll);
        writes=h.TownWrites;
        var last=Issue(s,d,poll,2,both,ResultCode.Partial);
        Wait(()=>d.All(v=>v.Queue.Entries.Length==40 && v.Stock[4]==0 && v.SecondQueue.Entries.Length==9),poll);
        Check(last.Applied==1 && last.Orders.Length==2 && last.Orders[0].Ticket==h.Queue.Entries[39].Ticket &&
            last.Orders[1].Code==ResultCode.InsufficientResources && h.TownWrites==writes+1,
            "two trainers compete for one remaining purchase without double charging");
        var failed=Issue(s,d,poll,1,both,ResultCode.QueueFull);
        Check(failed.Applied==0 && failed.Orders[1].Code==ResultCode.InsufficientResources &&
            h.TownWrites==writes+1 && s.All(v=>v.Running),"all refused batch preserves both reasons and session");
        var prior=h.SecondQueue.Entries;
        cancel=d[1].Input("UnitTrainCancelCommand",999,0);
        cancel.Modifiers=(P)62;
        var back=Click(d[1],cancel,poll);
        Wait(()=>d.All(v=>v.Stock[4]==10 && v.SecondQueue.Entries.Length==4),poll);
        Check(back.Orders.Select(e=>e.Ticket).SequenceEqual(new[]{0,8,7,6,5}.Select(i=>prior[i].Ticket)) &&
            h.SecondQueue.Entries.SequenceEqual(prior.Skip(1).Take(4)),"cancel selected ticket, then newest four matching tickets");
        var retry=new CommandEnvelope{Operation=Operation.CancelTraining,Targets=new[]{999UL},
            Training=new TrainingRequest{Recipe=17,Ticket=prior[0].Ticket,Count=5}};
        Issue(s,d,poll,2,retry,ResultCode.StaleOrder);
        retry.Training.Ticket=prior[2].Ticket;
        Check(Issue(s,d,poll,0,retry,ResultCode.Committed).Applied==4,"short batch refunds only remaining tickets");
        Wait(()=>d.All(v=>v.Stock[4]==18 && v.SecondQueue.Entries.Length==0),poll);
        Click(h,h.Input("UnitTrainCancelCommand",id,39),poll);
        Wait(()=>d.All(v=>v.Stock[4]==20 && v.Queue.Entries.Length==39),poll);
        h.TrainingFixture(false);
        Wait(()=>d.All(v=>!v.Buildings.ContainsKey(999) && v.Queue.Entries.Length==0),poll);
        Check(s.All(v=>v.Running) && d.Skip(1).All(v=>v.TownWrites==0),"mixed training results never run guest economy or drop session");
    }
    static void ProductionPlay(CoopSession[] s,Driver[] d,Action poll)
    {
        Driver h=d[0];
        h.Explored[3]=h.Visible[3]=1;
        Wait(()=>d.All(v=>v.Visible[3]==1 && v.Explored[3]==1),poll);
        Check(d.Skip(1).All(v=>v.FogWrites==1 && v.FogRefresh==2 && v.Paused && v.RenderVisible[3]==1 && v.RenderExplored[3]==1),"initial fog delta during pause");
        var build=d[1].Input("ConstructionCommands.ConstructionBuildCommand",0,0,6,3);
        build.Preview=Build(6,1).Build;
        build.ViewUpdate=true;
        NoClick(d[1],build,poll,"preview cannot spend resources");
        Check(!d[1].Callback(d[1].LastEvent),"dispatcher cannot submit outside the capture boundary");
        build.ViewUpdate=false;build.Serial=++d[1].UiSerial;
        ulong id=Click(d[1],build,poll).Created[0];
        NoClick(d[1],build,poll,"duplicate native command not applied twice");
        Wait(()=>d.All(v=>v.Buildings.ContainsKey(id)),poll);
        h.AddProduction(id);
        Wait(()=>d.All(v=>v.Residents==1 && v.SourceRemaining==10 && v.Queue!=null),poll);
        Click(d[2],d[2].Input("UnitTrainerFlagSetCommand",id,0,9,8),poll);
        Wait(()=>d.All(v=>v.Queue.HasRally && v.Queue.RallyX==9),poll);
        var train=new CommandEnvelope{Operation=Operation.Train,Targets=new[]{id},Training=new TrainingRequest{Count=1,Recipe=17}};
        Issue(s,d,poll,0,train,ResultCode.UnsupportedState);
        h.Finish(id);
        Wait(()=>d.All(v=>v.Buildings[id].Flags==0),poll);
        Issue(s,d,poll,1,train,ResultCode.ResearchLocked);
        var target=new CommandEnvelope{Operation=Operation.ManageBuilding,Targets=new[]{id},
            Management=new BuildingManagementRequest{Action=BuildingAction.WorkTarget,WorkTarget=new WorkTargetState{Target=310}}};
        Click(d[2],d[2].Input("WorkersDistributionLimitChangeCommand",id,1),poll);
        var work=h.Input("WorkLinkSetCommand",id);
        work.Target=310;
        Click(h,work,poll);
        Wait(()=>d.All(v=>v.Workers==1 && v.WorkPoint==310),poll);
        var start=new CommandEnvelope{Operation=Operation.StartResearch,Research=new ResearchRequest{Id=91}};
        var cancel=new CommandEnvelope{Operation=Operation.CancelResearch,Research=new ResearchRequest{Id=91}};
        Click(d[1],d[1].Input("ResearchCommands.RunResearchCommand",0,91),poll);
        Wait(()=>d.All(v=>v.ActiveResearch==91 && v.Stock[4]==24),poll);
        Issue(s,d,poll,0,start,ResultCode.UnsupportedState);
        Click(d[2],d[2].Input("ResearchCommands.CloseResearchCommand"),poll);
        Wait(()=>d.All(v=>v.ActiveResearch==-1 && v.Stock[4]==28),poll);
        Issue(s,d,poll,1,cancel,ResultCode.StaleOrder);
        Issue(s,d,poll,0,start,ResultCode.Committed);
        Check(d.All(v=>v.Paused && v.Stock[1]==20 && v.SourceRemaining==10),"assign workers in pause without collecting");
        d[2].NextInput=d[2].Input("TimeControlCommand",0,102);
        poll();
        Check(d[2].Accepted,"other guest resumes production with original toggle marker");
        Wait(()=>d.All(v=>!v.Paused),poll);
        h.Harvest();
        h.Visible[3]=0;
        Wait(()=>d.All(v=>v.Visible[3]==0 && v.Explored[3]==1),poll);
        Check(d.Skip(1).All(v=>v.FogWrites==2 && v.FogRefresh==2 && v.LocalSteps==0 && v.RenderVisible[3]==0 && v.RenderExplored[3]==1) && h.FogWrites==0,
            "shared vision can recede without leaking or recomputing fog");
        h.Unlocked=true;h.ActiveResearch=-1;h.Tech(true);
        Wait(()=>d.All(v=>v.Stock[1]==30 && v.SourceRemaining==0 && v.Unlocked && v.ActiveResearch==-1),poll);
        var empty=d[1].Input("WorkLinkSetCommand",id);
        empty.Target=310;
        NoClick(d[1],empty,poll,"exhausted resource cannot redirect a worker");
        Issue(s,d,poll,2,target,ResultCode.InvalidTarget);
        Issue(s,d,poll,1,start,ResultCode.ResearchLocked);
        int oldPeople=h.People,oldWrites=h.TownWrites,reads=h.PopulationQueries;
        h.People=0;
        Click(d[1],d[1].Input("UnitTrainCommand",id,17),poll,ResultCode.InsufficientPopulation);
        Click(h,h.Input("UnitTrainCommand",id,17),poll,ResultCode.InsufficientPopulation);
        Check(h.TownWrites==oldWrites && h.PopulationQueries==reads+2 && d.Skip(1).All(v=>v.PopulationQueries==0) &&
            d.All(v=>v.Queue.Entries.Length==0 && v.Stock[4]==22),"both players need the same free resident before training");
        h.People=oldPeople;
        ulong ticket=Click(d[1],d[1].Input("UnitTrainCommand",id,17),poll).Orders[0].Ticket;
        Wait(()=>d.All(v=>v.Queue.Entries.Length==1 && v.Queue.Entries[0].Ticket==ticket && v.Stock[4]==20),poll);
        var undo=new CommandEnvelope{Operation=Operation.CancelTraining,Targets=new[]{id},
            Training=new TrainingRequest{Count=1,Recipe=17,Ticket=ticket}};
        var outdated=d[2].Input("UnitTrainCancelCommand",id,0);
        Click(h,h.Input("UnitTrainCancelCommand",id,0),poll);
        Wait(()=>d.All(v=>v.Queue.Entries.Length==0 && v.Stock[4]==22),poll);
        Issue(s,d,poll,2,train,ResultCode.Committed);
        Wait(()=>d.All(v=>v.Queue.Entries.Length==1),poll);
        NoClick(d[2],outdated,poll,"old queue index cannot cancel replacement ticket");
        Issue(s,d,poll,1,undo,ResultCode.StaleOrder);
        h.CompleteTraining();
        Wait(()=>d.Skip(1).All(v=>v.SawTrained && v.Queue.Entries.Length==0),poll);
        foreach(int i in new[]{1,0,2})
            Issue(s,d,poll,i,new CommandEnvelope{Operation=Operation.Stop,Targets=new ulong[]{420}},ResultCode.Committed);
        Check(d.All(v=>v.Stock[4]==20 && v.Stock[1]==30 && v.Queue.RallyX==9) &&
            d.Skip(1).All(v=>v.TownWrites==0 && v.LocalSteps==0),"harvest, training, research and rally on all players");
        TrainingPlay(s,d,poll);
        var move=new CommandEnvelope{Operation=Operation.Move,Targets=new ulong[]{42,420},X=32,Z=3,
            Formation=new FormationPlan{Width=2,ReferenceCount=2,Density=.5f,Groups=new[]{new FormationGroup{ObjectId=17}}}};
        NoClick(d[1],d[1].Input("UnitCommands.UnitSwitchStateCommand",42,1),poll,"unhandled defense state");
        NoClick(h,h.Input("UnitCommands.UnitToggleHoldCommand",42,3),poll,"invalid queue mode");
        Click(d[1],d[1].Input("UnitCommands.UnitSwitchStateCommand",42,2),poll);
        Check(h.LastUnit.Operation==Operation.Stop && h.LastUnit.Mode==CommandMode.Replace,"stop replaces immediately");
        Click(h,h.Input("UnitCommands.UnitSwitchStateCommand",42,3),poll);
        Check(h.LastUnit.Operation==Operation.ToggleHold && h.LastUnit.Mode==CommandMode.Replace,"immediate hold");
        Click(d[2],d[2].Input("UnitCommands.UnitToggleHoldCommand",42,1),poll);
        Check(h.LastUnit.Operation==Operation.QueueHold && h.LastUnit.Append,"queued hold from guest");
        var noPreview=d[1].Input("UnitCommands.UnitMoveCommand",42,0,32,3);
        noPreview.Direction=(P)67;
        NoClick(d[1],noPreview,poll,"a drag still requires the actual formation");
        var noGroup=h.Input("UnitCommands.UnitMoveCommand",0,0,32,3);
        noGroup.Selection=new ulong[]{420,42};
        NoClick(h,noGroup,poll,"do not invent rows for several units");
        var marching=d[1].Input("UnitCommands.UnitMoveCommand",0,2,32,3);
        marching.Selection=new ulong[]{420,42};
        marching.Formation=move.Formation;
        marching.Direction=(P)67;
        d[1].UiDirX=-.6f;d[1].UiDirZ=.8f;
        Click(d[1],marching,poll);
        Check(h.LastUnit.Mode==CommandMode.Limited && h.LastUnit.DirectionX==-.6f && h.LastUnit.DirectionZ==.8f &&
            h.LastUnit.X==32 && h.LastUnit.Z==3,"limited formation preserves drag facing over UDP");
        Issue(s,d,poll,0,move,ResultCode.Committed);
        move.Formation.Groups[0].ObjectId=19;
        Issue(s,d,poll,2,move,ResultCode.InvalidTarget);
        Check(h.FormationOrders==2,"formation group must match all selected friendly types");
        move.Formation.Groups[0].ObjectId=17;
        foreach(var p in d)
        foreach(string name in new[]{"UnitMoveCommand","UnitMoveAttackCommand","UnitPatrolCommand"})
        {
            int mode=p==h?0:p==d[1]?1:2;
            var input=p.Input("UnitCommands."+name,0,mode,-16,12);
            input.Direction=(P)67;
            input.Selection=new ulong[]{420,42};
            input.Formation=move.Formation;
            p.UiDirX=.8f;p.UiDirZ=-.6f;
            Click(p,input,poll);
            Check(h.MoveAction==(name=="UnitMoveCommand"?"ForceMove":name=="UnitMoveAttackCommand"?"AttackInMove":"Patrol")
                && (int)h.LastUnit.Mode==mode && h.MovePoint.SequenceEqual(new[]{-16f,12f,.8f,-.6f}),
                "typed movement and facing "+name+" mode "+mode);
        }
        Check(h.MoveCopies==11 && h.FormationOrders==11 && d.Skip(1).All(p=>p.MoveCopies==0 && p.LocalSteps==0),
            "shared formation requests reach only the host factory");
        var ground=new CommandEnvelope{Operation=Operation.AttackPoint,Targets=new ulong[]{42},X=15,Z=6};
        Issue(s,d,poll,1,ground,ResultCode.InvalidTarget);
        h.SiegeReady=true;
        Issue(s,d,poll,0,ground,ResultCode.Committed);
        var point=d[2].Input("UnitCommands.UnitAttackPointCommand",42,0,15,6);
        point.Modifiers=(P)62;
        Click(d[2],point,poll);
        ground.X=999;
        Issue(s,d,poll,1,ground,ResultCode.InvalidTarget);
        Check(h.GroundOrders==2,"host and guest use same native ground attack eligibility");
        h.SecondTower=Issue(s,d,poll,1,Build(15,0),ResultCode.Committed).Created.Single();
        h.Finish(h.SecondTower);
        h.TowerFrame(false);
        poll();
        var enter=d[1].Input("UnitCommands.UnitToTowerCommand",42,1);
        enter.Target=id;
        Click(d[1],enter,poll);
        Wait(()=>d.All(v=>v.Seat==0),poll);
        Check(h.LastGarrison.Append,"native tower entry retains command mode");
        var priority=d[1].Input("UnitCommands.UnitSwitchStateCommand",id,11);
        priority.Selection=new[]{id,42UL,420UL};
        var switched=Click(d[1],priority,poll);
        Wait(()=>d.All(v=>v.Primary==2 && v.Secondary==2),poll);
        Check(switched.Applied==2 && h.LastUnit.Targets.SequenceEqual(new ulong[]{42,420}),
            "tower + direct selection deduplicates garrison while applying strongest");
        Click(h,h.Input("UnitCommands.UnitSwitchStateCommand",id,10),poll);
        Wait(()=>d.All(v=>v.Primary==1 && v.Secondary==2),poll);
        Check(h.LastUnit.Targets.SequenceEqual(new[]{42UL}),"host returns only the garrison to nearest");
        var subset=Issue(s,d,poll,2,new CommandEnvelope{Operation=Operation.Defend,
            Targets=new ulong[]{420,999999}},ResultCode.Partial);
        Wait(()=>d.All(v=>v.Primary==1 && v.Secondary==1),poll);
        Check(subset.Applied==1 && h.PreferenceWrites==3 && d.Skip(1).All(v=>v.PreferenceWrites==0),
            "lost unit cannot block a surviving teammate selection or run guest AI");
        h.NoFilter=true;
        Click(d[2],d[2].Input("UnitCommands.UnitSwitchStateCommand",42,11),poll,ResultCode.InvalidTarget);
        h.NoFilter=false;
        Check(h.PreferenceWrites==3,"missing native preference does not mutate army");
        h.HealerId=42;
        var towerCast=d[2].Input(HealKey,id,2);
        towerCast.Selection=new[]{id,42UL};
        towerCast.Target=420;
        var fromTower=Click(d[2],towerCast,poll);
        Check(fromTower.Applied==1 && h.LastUnit.Mode==CommandMode.Limited &&
            h.LastUnit.Targets.Single()==42 && h.LastUnit.Target==420 && h.HealWrites==1,
            "tower and direct selection send a single limited heal to a trained ally");
        var oldDefense=d[1].Input("UnitCommands.UnitSwitchStateCommand",id,11);
        var oldCast=d[1].Input(HealKey,id);
        oldCast.Target=420;
        var staleSlot=d[1].Input("UnitCommands.UnitOutTowerCommand",id,0);
        staleSlot.Ground=P.Zero;
        var swap=new CommandEnvelope{Operation=Operation.SwapTowerSlots,Targets=new[]{id},
            TowerSwap=new TowerSwapRequest{First=0,Second=1,FirstUnit=42}};
        Click(d[2],d[2].Input("BuildingCommands.TowerSwitchPlaceCommand",id,1),poll);
        Wait(()=>d.All(v=>v.Seat==1),poll);
        Issue(s,d,poll,0,swap,ResultCode.StaleOrder);
        NoClick(d[1],oldDefense,poll,"old garrison cannot redirect H to another occupant");
        NoClick(d[1],oldCast,poll,"stale tower cannot cast with a different occupant");
        NoClick(d[1],staleSlot,poll,"stale garrison panel revision");
        NoClick(d[1],d[1].Input("UnitCommands.UnitOutTowerCommand",id,0),poll,"empty seat");
        NoClick(d[1],d[1].Input("UnitCommands.UnitOutTowerCommand",id,64),poll,"out of range seat");
        NoClick(d[1],d[1].Input("UnitCommands.UnitOutTowerCommand",42,1),poll,"unit id is not a tower");
        var leave=new CommandEnvelope{Operation=Operation.LeaveTower,Targets=new ulong[]{42}};
        var selected=h.Input("UnitCommands.UnitOutTowerCommand",id,1);
        selected.Ground=P.Zero;
        Click(h,selected,poll);
        Wait(()=>d.All(v=>v.Seat==-1),poll);
        Check(h.LastGarrison.Operation==Operation.LeaveTower && h.LastGarrison.Targets.Single()==42,
            "host panel targets the selected seat occupant");
        Issue(s,d,poll,2,leave,ResultCode.StaleOrder);
        enter=d[1].Input("UnitCommands.UnitToTowerCommand",42);
        enter.Target=id;
        Click(d[1],enter,poll);
        Wait(()=>d.All(v=>v.OccupiedTower==id),poll);
        var transfer=d[2].Input("UnitCommands.UnitOutTowerCommand",id,-1);
        transfer.Target=h.SecondTower;
        Click(d[2],transfer,poll);
        Wait(()=>d.All(v=>v.OccupiedTower==h.SecondTower),poll);
        Check(h.LastGarrison.Operation==Operation.EnterTower && h.LastGarrison.Targets.Single()==42 &&
            h.LastGarrison.Target==h.SecondTower,"transfer occupants to a second tower");
        var exit=d[1].Input("UnitCommands.UnitOutTowerCommand",h.SecondTower,0,22,11);
        exit.Parameter=P.Zero;
        exit.Direction=(P)67;
        d[1].UiDirX=0;d[1].UiDirZ=-1;
        exit.Formation=new FormationPlan{Width=1,ReferenceCount=1,Density=.5f,Groups=new[]{new FormationGroup{ObjectId=17}}};
        Click(d[1],exit,poll);
        Wait(()=>d.All(v=>v.Seat==-1),poll);
        Check(h.LastGarrison.Operation==Operation.LeaveTowerMove && h.LastGarrison.Targets.Single()==42 &&
            h.LastGarrison.X==22 && h.LastGarrison.Z==11 && h.LastGarrison.DirectionZ==-1 &&
            h.LastGarrison.Formation.Groups[0].ObjectId==17,"panel exit with destination and formation facing");
        Check(d.Skip(1).All(v=>v.TownWrites==0 && v.LocalSteps==0),"same tower, shared commands, no replica writes to gameplay");
        int people=h.People,money=h.Stock[4],writes=h.TownWrites;
        foreach(string fault in new[]{"crew","summoned","exploded","crew-price"})
        {
            h.DisbandFault=fault;
            Click(d[1],d[1].Input("UnitCommands.UnitDisbandCommand",420),poll,
                fault=="crew-price"?ResultCode.UnsupportedState:ResultCode.InvalidTarget);
        }
        h.DisbandFault=null;
        Check(h.TownWrites==writes && h.People==people && h.Recruit,"protected disband targets never reach execution");
        var dismiss=d[2].Input("UnitCommands.UnitDisbandCommand",420);
        int prior=d[2].Results.Count;
        d[2].CurrentBoundary=RootBoundary.None;
        d[2].World.AtBoundary=false;
        d[2].Selected=new[]{d[2].Friendly,d[2].UnitGeneration(420)};
        Check(d[2].Confirm(dismiss,s[2]) && h.People==people && h.TownWrites==writes,
            "guest confirms mixed disband without changing population");
        d[2].World.AtBoundary=true;
        d[2].CurrentBoundary=RootBoundary.Simulation;
        Wait(()=>d[2].Results.Count==prior+1,poll);
        var receipt=d[2].Results[prior];
        Check(receipt.Code==ResultCode.Partial,"mixed selection is revalidated when drained");
        NoClick(d[2],dismiss,poll,"replayed disband cannot return population twice");
        Wait(()=>d.All(v=>!v.Recruit && v.Dismissals==1 && v.Stock[4]==money+1),poll);
        Check(receipt.Applied==1 && h.People==people+1 && h.TownWrites==writes+1 &&
            d.Skip(1).All(v=>v.Removals==1 && v.Residents==2 && v.TownWrites==0 && v.LocalSteps==0),
            "another guest releases one trained soldier into a fresh resident with one refund");
        NoClick(h,h.Input("UnitCommands.UnitDisbandCommand",420),poll,"removed soldier cannot be dismissed by host again");
        NoClick(d[1],d[1].Input("UnitCommands.UnitSwitchStateCommand",525,2),poll,"resident does not inherit army selection");
        Check(h.SlotReads>=640 && d.Skip(1).All(p=>p.SlotReads==0),"host alone verifies both tower buffers on entry, swap, transfer and exit");
        h.Seat=0;h.OccupiedTower=id;
        h.TowerFrame(true);
        Invalid(poll,"inconsistent tower occupancy cannot publish");
        Check(!s[0].Running && d.Skip(1).All(v=>v.Seat==-1),"no partial tower applied after failed validation");
        foreach(var session in s)session.Dispose();
        var sent=new HashSet<string>();
        var received=new HashSet<string>();
        int[] sources=new int[s.Length];
        for(int player=0;player<s.Length;player++)
        foreach(string line in File.ReadLines(s[player].TracePath))
        {
            if(!line.Contains("movement-"))continue;
            using(var doc=System.Text.Json.JsonDocument.Parse(line))
            {
                var root=doc.RootElement;
                string action=root.GetProperty("action").GetString();
                if(action!="movement-submit" && action!="movement-commit")continue;
                var data=root.GetProperty("data");
                string key=String.Join("/",new[]{"player","sequence","op","mode","targets","groups","X","Z",
                    "DirectionX","DirectionZ"}.Select(k=>data.GetProperty(k).GetRawText()));
                if(action=="movement-submit")
                {
                    if(data.GetProperty("player").GetInt32()!=player || !sent.Add(key))throw new Exception("duplicate submit");
                    ++sources[player];
                }
                else if(player!=0 || !received.Add(key))throw new Exception("unexpected movement commit");
            }
        }
        Check(sources.All(count=>count==4) && received.Count==12 && sent.SetEquals(received),
            "host movement records match submitters, sequences, modes, destinations and directions");
    }
    static NativeInput Wall(Driver player,params int[] xs)
    {
        var raw=player.Input("ConstructionCommands.ConstructionBuildCommand");
        raw.Ground=P.Zero;
        raw.Preview=new BuildRequest{ObjectId=332,
            Sections=xs.Select(x=>new SectionCell{X=x,Z=x==0?0:9}).ToArray()};
        return raw;
    }
    static void WallPlay(CoopSession[] s,Driver[] d,Action poll)
    {
        var h=d[0];
        int writes=h.TownWrites;
        var route=Wall(d[1],2,0,3,4);
        var built=Click(d[1],route,poll,ResultCode.Partial);
        Wait(()=>d.All(v=>v.Buildings.Count==2 && v.Stock[1]==11),poll);
        var items=built.BuildItems;
        Check(items.Length==4 && built.Applied==2 && items[0].Entity!=0 && items[1].Code==ResultCode.InvalidPosition &&
            items[2].Entity!=0 && items[3].Code==ResultCode.InsufficientResources && h.TownWrites==writes+2,
            "only valid affordable wall cells paid for, route results in input order");
        NoClick(d[1],route,poll,"duplicate route event suppressed");
        NoClick(d[1],Wall(d[1],4,4),poll,"repeated cell rejected before dispatch");
        NoClick(h,Wall(h,Enumerable.Range(1,97).ToArray()),poll,"wall route over protocol limit");
        var wrong=Wall(h,9);
        wrong.Preview.ObjectId=330;
        Click(h,wrong,poll,ResultCode.InvalidTarget);
        var stale=Remove(items[0].Entity);
        stale.Targets=new[]{items[0].Entity,9999UL};
        Issue(s,d,poll,2,stale,ResultCode.InvalidTarget);
        Check(h.Stock[1]==11 && h.Buildings.Count==2,"stale demolition must not remove valid subset");
        var remove=d[2].Input("BuildingDestroyCommand");
        remove.Selection=new[]{items[2].Entity,items[0].Entity};
        var refund=Click(d[2],remove,poll);
        Wait(()=>d.All(v=>v.Buildings.Count==0 && v.Stock[1]==35),poll);
        Check(refund.Applied==2 && h.TownWrites==writes+3,"batch cancellation has one aggregate refund");
        NoClick(d[2],remove,poll,"batch cancellation cannot refund twice");
        var full=Click(h,Wall(h,2,3),poll);
        Wait(()=>d.All(v=>v.Buildings.Count==2 && v.Stock[1]==11),poll);
        Check(full.BuildItems.All(v=>v.Code==ResultCode.Committed) && full.Applied==2,
            "same wall route possible from host after teammate removal");
        var conflict=Click(d[2],Wall(d[2],2,3),poll,ResultCode.InvalidPosition);
        Check(conflict.Applied==0 && conflict.BuildItems.All(v=>v.Entity==0) && d.All(v=>v.Stock[1]==11),
            "another player cannot spend twice at same wall location");
    }
    static void PassiveSites(CoopSession[] s,Driver[] d,Action poll,string fault)
    {
        foreach(var p in d)p.TownTest=true;
        var h=d[0];var guests=d.Skip(1).ToArray();
        h.Stock[1]=80;
        ulong a=Issue(s,d,poll,1,Build(3,2),ResultCode.Committed).Created.Single();
        Wait(()=>guests.All(v=>v.UiRevision==2),poll);
        ulong b=Issue(s,d,poll,0,Build(5,1),ResultCode.Committed).Created.Single();
        Wait(()=>guests.All(v=>v.UiRevision==3),poll);
        h.Buildings[a].State.Health=200;
        h.Finish(a);
        Wait(()=>guests.All(v=>v.UiRevision==4),poll);
        int reads=h.BuildingReads;
        h.Buildings[a].State.Health=138;
        h.Buildings[b].State.Health=42;
        for(int i=0;i<4;i++)poll();
        Check(!h.TownChanged && h.BuildingReads==reads && guests.All(v=>v.SiteHealth[a]==200 &&
            v.SiteHealth[b]==50 && v.Stock[1]==20),"paused buildings do not poll or publish synthetic changes");
        if(fault=="passive-site-drift")h.SiteFault="drift";
        Check(s[1].RequestTime(SessionTimeAction.Resume),"guest resumes shared town");
        if(fault=="passive-site-drift")
        {
            Abort(()=>Wait(()=>d[1].UiRevision>4,poll),h,fault);
            string log=File.ReadAllText(s[0].TracePath);
            Check(log.Contains("construction-capture-failed") && log.Contains("\"poll\":true") &&
                d[1].UiRevision==4 && d[1].SiteHealth[a]==200 && d[1].SiteHealth[b]==50 &&
                h.ReadingBuilding==0 && h.TownWrites==2,"invalid host health sample cannot publish any partial changes");
            return;
        }
        Wait(()=>guests.All(v=>v.UiRevision>=5),poll);
        Check(guests.All(v=>v.UiRevision==5 && v.SiteHealth[a]==138 && v.SiteHealth[b]==42 &&
            v.Buildings[a].Flags==0 && v.Buildings[b].Flags==1 && v.SiteInstances==2 &&
            v.SiteHpWrites==5 && v.LocalSteps==0 && v.Stock[1]==20) && h.TownWrites==2,
            "silent damage to both players' buildings in one revision without respawn or charges");
        int drains=h.SiteDrains;
        Wait(()=>h.SiteDrains>drains,poll);
        Check(h.UiRevision==5 && guests.All(v=>v.Displays==5 && v.SiteHpWrites==5),
            "unchanged poll leaves the last acknowledged town revision intact");
        h.Buildings[a].State.Health=171;
        Wait(()=>guests.All(v=>v.SiteHealth[a]==171),poll);
        Issue(s,d,poll,1,Remove(b),ResultCode.Committed);
        Wait(()=>guests.All(v=>v.UiRevision==7),poll);
        h.Buildings[a].State.Health=92;
        Wait(()=>guests.All(v=>v.SiteHealth[a]==92),poll);
        Check(d.All(v=>v.UiRevision==8 && !v.Buildings.ContainsKey(b) && v.Stock[1]==50 && v.Income[1]==30) &&
            guests.All(v=>v.SiteInstances==2 && v.SiteDeletes==1 && v.TownWrites==0 && v.LocalSteps==0) &&
            h.TownWrites==3,"silent repairs and damage continue after teammate cancellation, one refund");
        h.SyntheticSites(8);
        Wait(()=>guests.All(v=>v.UiRevision==9),poll);
        h.OnFreeze=()=>{
            h.OnFreeze=null;
            foreach(var site in h.Buildings.Values)site.State.Health=21;
        };
        Check(s[1].RequestTime(SessionTimeAction.Pause),"guest asks to freeze nine damaged buildings");
        Wait(()=>s.All(v=>v.TimeState.Paused && !v.AligningPause),poll);
        Check(d.All(v=>v.UiRevision==11 && v.Tick==h.Tick && v.Stock[1]==50) &&
            guests.All(v=>v.SiteHealth.Count==9 && v.SiteHealth.Values.All(x=>x==21) && v.LocalSteps==0),
            "two bounded health batches acknowledged by every guest before pause alignment");
        foreach(var session in s)session.Dispose();
        string report=File.ReadAllText(s[0].TracePath);
        int start=report.IndexOf("construction-pause",StringComparison.Ordinal);
        int end=report.IndexOf("construction-pause-sampled",StringComparison.Ordinal);
        Check(report.Contains("construction-poll") && start>=0 && end>start &&
            report.IndexOf("pause-aligned",StringComparison.Ordinal)>end,"final site results precede host pause receipt");
    }

    static void TownPlay(CoopSession[] s,Driver[] d,Action poll,string fault)
    {
        foreach(var item in d)item.TownTest=true;
        var h=d[0];
        Check(d.Skip(1).All(v=>v.Displays==1 && v.Stock.SequenceEqual(h.Stock) && v.Hud.Take(6).SequenceEqual(h.Stock)),"initial stock before shared input");
        if(fault=="production"){ProductionPlay(s,d,poll);return;}
        if(fault=="settlement")
        {
            h.BadCharge=true;
            Check(s[1].Submit(Build(2,2)),"request before injected double debit");
            Abort(()=>Wait(()=>h.TownWrites>0,poll),h,"mismatched native debit stops play without retry");
            Check(h.TownWrites==1 && d[1].Results.Count==0 && d[1].Buildings.Count==0,"no success reply or leaked partial build");
            return;
        }
        var free=Build(3,1);free.Build.FreeGrant=true;
        Issue(s,d,poll,1,free,ResultCode.InvalidTarget);
        Issue(s,d,poll,0,free,ResultCode.InvalidTarget);
        var locked=Build(2,1);locked.Build.ObjectId=331;
        Issue(s,d,poll,1,locked,ResultCode.ResearchLocked);
        h.People=0;
        Issue(s,d,poll,0,Build(2,0),ResultCode.InsufficientPopulation);
        h.People=3;
        Check(!s[1].Submit(Build(3,4)) && h.TownWrites==0,"invalid orientation never reaches game");
        for(byte facing=0;facing<4;++facing)
        {
            int builder=facing%2;
            var request=Build(7,facing);
            var confirmed=d[builder].Input("ConstructionCommands.ConstructionBuildCommand",0,0,7,3);
            confirmed.Preview=request.Build;
            var result=Click(d[builder],confirmed,poll);
            Check(result.Player==builder,"host and guest original building control "+facing);
            ulong id=result.Created.Single();
            request.Sequence=result.Sequence;
            Check(!s[builder].Submit(request),"same request not debited twice");
            Wait(()=>d.All(v=>v.Buildings.ContainsKey(id)),poll);
            Check(d.All(v=>v.Buildings[id].Orientation==facing && v.Stock[1]==20 && v.Stock[2]==6),
                "shared rotation and price "+facing);
            Issue(s,d,poll,1-builder,Build(7,0),ResultCode.InvalidPosition);
            Issue(s,d,poll,2,Build(9,1),ResultCode.InsufficientResources);
            Click(d[2],d[2].Input("BuildingDestroyCommand",id),poll);
            Wait(()=>d.All(v=>v.Buildings.Count==0 && v.Stock[1]==50),poll);
            NoClick(d[builder],d[builder].Input("BuildingDestroyCommand",id),poll,"late UI event cannot refund a removed teammate building");
            Issue(s,d,poll,builder,Remove(id),ResultCode.InvalidTarget);
            Check(h.TownWrites==(facing+1)*2 && d.All(v=>v.Stock[2]==8),"cross-player cancellation refunds once");
        }
        ulong built=Issue(s,d,poll,1,Build(3,2),ResultCode.Committed).Created[0];
        Wait(()=>d.All(v=>v.Buildings.ContainsKey(built)),poll);
        var tokens=d.Skip(1).Select(v=>v.ReplicaSites[built]).ToArray();
        h.Buildings[built].State.Health=225;
        h.Finish(built);
        Wait(()=>d.All(v=>v.Buildings[built].Flags==0),poll);
        Check(d.Skip(1).All(v=>v.SiteHealth[built]==225 && v.SiteTimer==2.5f),"completion HP applied without replacing the site");
        h.Buildings[built].State.Health=109;
        h.Finish(built);
        Wait(()=>d.Skip(1).All(v=>v.SiteHealth[built]==109),poll);
        Check(d.Skip(1).Select(v=>v.ReplicaSites[built]).SequenceEqual(tokens) &&
            d.Skip(1).All(v=>v.SiteTimer==2.5f && v.SiteInstances==5 && v.SiteHpWrites==7 && v.LocalSteps==0),
            "host damage updates both local buildings without respawn, duplicate simulation or timer writes");
        Click(h,h.Input("BuildingDestroyCommand",built),poll);
        Wait(()=>d.All(v=>!v.Buildings.ContainsKey(built) && v.Stock[1]==35 && v.Stock[2]==7),poll);
        Check(d.All(v=>v.Income[1]==135 && v.Spent[1]==150) && d.Skip(1).All(v=>v.TownWrites==0 &&
            v.Hud.Take(6).SequenceEqual(h.Stock) && v.Hud.Skip(6).SequenceEqual(h.Hud.Skip(6))),
            "finished building uses actual smaller return and consistent daily totals");
        foreach(int slot in new[]{0,1,2})
            Issue(s,d,poll,slot,new CommandEnvelope{Operation=Operation.Stop,Targets=new ulong[]{42}},ResultCode.Committed);
        Check(h.Applied==3 && h.LocalSteps==730 && d.Skip(1).All(v=>v.LocalSteps==0),
            "all players direct the same unit in pause");
        WallPlay(s,d,poll);
        var foreign=d[1].Input("TimeControlCommand",0,104);
        foreign.World++;
        NoClick(d[1],foreign,poll,"stale input after world change");
        NoClick(d[2],d[2].Input("TimeControlCommand",0,-123),poll,"unsupported speed value");
        NoClick(h,h.Input("UnitTrainerFlagSetCommand",h.Buildings.Keys.First(),0,float.NaN),poll,"non-finite original point");
        foreach(int actor in new[]{1,0})
        {
            d[actor].NextInput=d[actor].Input("TimeControlCommand",0,104);
            Wait(()=>s.All(v=>v.TimeState.Speed==2),poll);
            d[2].NextInput=d[2].Input("TimeControlCommand",0,101);
            Wait(()=>s.All(v=>v.TimeState.Paused && !v.AligningPause),poll);
            Check(d.All(v=>v.Paused) && d.Skip(1).All(v=>v.LocalSteps==0),"same speed and pause via native controls "+actor);
        }
    }
}
