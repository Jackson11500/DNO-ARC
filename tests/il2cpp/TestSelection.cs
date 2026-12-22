using System;
using System.Linq;
using System.IO;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static partial class Native
    {
        internal static P ReturnClass(P method)
        {
            switch((int)method)
            {
                case SessionCapture.Map:return (P)SessionCapture.Iterator;
                case SessionCapture.Iterator:return (P)SessionCapture.Pair;
                case SessionCapture.Pair:return (P)11;
                case SessionCapture.Mapping:return method;
                case 650:return (P)652;
                default:throw new Exception("unknown method return class");
            }
        }
        internal static P ParameterClass(P method,uint index)
        {
            if(method==(P)SessionCapture.SystemId && index==0)return (P)SessionCapture.Map;
            if(method==(P)SessionCapture.Mapping && index==0)return (P)11;
            if(method==(P)SessionCapture.Map && index==1)return (P)653;
            if(method==(P)2900 && index==0)return (P)2910;
            if(method==(P)2902 && index==0)return (P)2911;
            if(method==(P)186 && index<=2)return index==2?(P)188:(P)87;
            if(method!=(P)650 || index!=0)throw new Exception();
            return (P)653;
        }
        const string GroupReference="Unity.Collections.NativeReference`1<System.Int32>";
        const string SubgroupShape="Unity.Collections.NativeParallelMultiHashMap`2<Door407.DOTS.Core.Runtime.Components.ObjectId,Door407.DOTS.Core.Runtime.Components.ObjectId>";
        const string SubgroupIterator="Unity.Collections.NativeParallelMultiHashMapIterator`1<Door407.DOTS.Core.Runtime.Components.ObjectId>";

        const string LayoutComponent="Components.SharedContainerSingletons.FormationEnvironmentSingleton";
        const string LayoutData="Utility.NativeContainers.FormationEnvironmentContainer";
        static readonly string[] LayoutFields={"PriorityMap","AlignUnitHashSet","FormationFactor","FormationDensity"};
        static readonly string[] LayoutShapes={
            "Unity.Collections.NativeArray`1<Door407.DOTS.Core.Runtime.Components.ObjectId>",
            "Unity.Collections.NativeParallelHashSet`1<Door407.DOTS.Core.Runtime.Components.ObjectId>",
            "Unity.Collections.NativeReference`1<Unity.Mathematics.int2>",
            "Unity.Collections.NativeReference`1<System.Single>"};
        internal static bool SameFormationReference(P a,P b,string type)
        {
            if(a!=(type=="Unity.Mathematics.int2"?(P)183:(P)184) || !Active.Host || !Active.Allocated)
                throw new Exception("foreign layout reference");
            return a==b;
        }
        static unsafe P LayoutCall(P value,string name,P[] args)
        {
            var d=Active;
            if(!d.Dispatching || d.InQuery || d.InArray)throw new Exception("late formation read");
            if(value==(P)189 && name=="Execute")
            {
                if(!d.Host || d.JobOpen || !d.GroupAttached || d.OrderDrains!=d.OrderJobs+1)
                    throw new Exception("wrong order group owner");
                ++d.OrderJobs;
                d.OrderGroup+=d.JobFault=="no-increment"?0:d.JobFault=="double-increment"?2:1;
                return P.Zero;
            }
            if(value==(P)190 && name=="get_Value")return Number(d.OrderGroup);
            if(value==(P)179 && d.LayoutQuery)
            {
                if(name=="CalculateEntityCount")return (P)1;
                if(name=="GetSingletonEntity")return (P)180;
                if(name=="Dispose"){d.LayoutQuery=false;return P.Zero;}
            }
            if(name=="get_IsCreated")return (P)(d.LayoutFault=="disposed" && value==(P)183?0:1);
            if(value==(P)186 && name=="TryGetFirstValue")
            {
                if(args.Length!=3 || args[0]!=(P)980 || args[1]!=(P)187 || args[2]!=(P)188)
                    throw new Exception("wrong typed subgroup lookup");
                if(d.CatalogKey!=17 && d.CatalogKey!=21)throw new Exception("not a local unit prefab");
                d.SubgroupResult=d.LayoutFault=="invalid-group"?0:d.MovedGroup?19:17;
                return (P)(d.MovedGroup || d.CatalogKey==21 || d.LayoutFault=="invalid-group"?6401:6400);
            }
            if(value==(P)181)
            {
                if(name=="get_Length")return Number(2);
                if(name=="get_Item")
                {
                    int i=*(int*)args[0];
                    if(i<0 || i>=2)throw new Exception("priority index");
                    d.PriorityKey=i==0?31:d.LayoutFault=="missing"?41:17;
                    return (P)185;
                }
            }
            if(value==(P)182 && name=="Contains" && args[0]==(P)185 && d.PriorityKey==17)return (P)1;
            if(value==(P)183 && name=="get_Value")return (P)178;
            if(value==(P)184 && name=="get_Value")
            {
                scalar=d.LayoutFault=="density"?float.NaN:d.LayoutDensity;
                return (P)17;
            }
            if(name=="set_Value" && d.Host && d.Allocated && d.Preview==2806 && !d.PendingDestination && !d.AfterJob)
            {
                if(value==(P)183 && args[0]==(P)2813)
                {
                    ++d.FactorWrites;
                    if(d.JobFault=="restore-throw" && d.FactorWrites==2)
                        throw new InvalidOperationException("restore factor failed");
                    if(d.JobFault=="ignore-factor" || d.JobFault=="stuck-factor" && d.FactorWrites==2)return P.Zero;
                    d.LayoutWidth=d.PendingWidth;
                    d.LayoutCount=d.PendingCount;
                    return P.Zero;
                }
                if(value==(P)184)
                {
                    ++d.DensityWrites;
                    d.LayoutDensity=*(float*)args[0];
                    if(d.JobFault=="density-throw" && d.DensityWrites==1)
                        throw new InvalidOperationException("partial layout write");
                    return P.Zero;
                }
            }
            throw new Exception("unexpected formation read "+name);
        }

        internal sealed class SingletonReader
        {
            internal int Count(P manager,string marker)
            {
                if(Active.Host && (marker=="Components.SingletonComponents.GameRunningSingleton" ||
                    marker=="Components.SingletonComponents.DefaultSettingsSingleton" ||
                    marker=="Components.SingletonComponents.CurrentSettingsSingleton"))
                {
                    if(manager!=(P)2 || !Active.Frozen || Active.Jobs!=2 || Active.LocalSteps!=Active.CompletedTick ||
                        Active.CurrentBoundary!=RootBoundary.Simulation)throw new Exception("unfenced capture singleton");
                    return 1;
                }
                if(marker=="Components.SingletonComponents.GameRunningSingleton")
                {
                    if(manager!=(P)2 || Active.Host || Active.LocalSteps!=0 ||
                        Active.CurrentBoundary!=RootBoundary.Simulation)throw new Exception("unfenced marker query");
                    return Active.RunMarker;
                }
                if(marker.StartsWith("Components.RawComponents.",StringComparison.Ordinal) &&
                    marker.Contains("Scene"))return Active.SceneCount(marker);
                if(marker=="Components.SingletonComponents.BeginGameWorldUnloadingSingleton")
                {
                    if(manager==(P)2 && !Active.Host && Active.CurrentBoundary==RootBoundary.Initialization &&
                        Active.Stopped==1 && Active.Launch.ClosingSubmittedGuest)return Active.UnloadMarkers;
                    if(manager!=(P)2 || Active.CurrentBoundary!=RootBoundary.Simulation || Active.GameQuery)
                        throw new Exception("unsafe game marker check");
                    return Active.GameFault=="unloading"?1:0;
                }
                if(manager!=(P)2 || Active.InQuery || Active.InArray || Active.StockSlot!=-1 ||
                    !Active.Frozen || Active.CurrentBoundary!=RootBoundary.Simulation ||
                    !Active.Host && (!Active.Replica.IsolatedAtBoundary || Active.LocalSteps!=0))
                    throw new Exception("unsafe opening spell query");
                return Active.CountOpeningSpell(marker);
            }

            internal P Open(P manager,string component)
            {
                if(component=="Components.RawComponents.LoadSceneData" || component=="Components.RawComponents.UnloadSceneData")
                {
                    if(Active.SceneCount(component)!=1 || Active.SceneQuery)throw new Exception("unexpected scene query");
                    Active.QueryUnload=component.EndsWith(".UnloadSceneData");
                    Active.SceneQuery=true;
                    return (P)168;
                }
                if(component=="Components.Unit")
                {
                    if(manager!=(P)2 || !Active.Host || Active.CurrentBoundary!=RootBoundary.Simulation ||
                        Active.JobOpen || Active.InArray || Active.InQuery || Active.QueryDrains!=Active.UnitScans+1 ||
                        Active.LastUnitScan==Active.UnitRevision)throw new Exception("unsafe or redundant host unit query");
                    Active.UnitScan=Active.InQuery=true;
                    ++Active.UnitScans;
                    Active.LastUnitScan=Active.UnitRevision;
                    return (P)650;
                }
                if(component==LayoutComponent)
                {
                    if(!Active.Dispatching || Active.LayoutQuery || manager!=(P)2)
                        throw new Exception("late formation query");
                    Active.LayoutQuery=true;
                    return (P)179;
                }
                if(component==PrefabRegistry)
                {
                    if(manager!=(P)2 || Active.RegistryOpen || Active.CurrentBoundary!=RootBoundary.Simulation ||
                        (Active.Host?!Active.Frozen:(Active.Loads!=0 || Active.Replica.Sequence!=0) &&
                            !(Active.Replica.IsolatedAtBoundary && Active.Replica.FrozenAndBound &&
                            Active.LocalSteps==0 && Active.SpawnFences==Active.Instances+Active.SiteInstances+Active.SiteReads+Active.RemovalRequests+1)))
                        throw new Exception("prefab lookup outside the frozen host or guest menu");
                    ++Active.RegistryQueries;
                    Active.RegistryOpen=true;
                    return (P)987;
                }
                if(component=="Components.SingletonComponents.GameRunningSingleton")
                {
                    if(manager!=(P)2 || Active.GameQuery || Active.CurrentBoundary!=RootBoundary.Simulation ||
                        !Active.Host && (Active.LocalSteps!=0 || !Active.Replica.PartyStarted && Active.World.Starts==0))
                        throw new Exception("unsafe game identity query");
                    Active.GameQuery=true;
                    return (P)964;
                }
                if(component==ClockType)
                {
                    if(Active.ClockOpen || manager!=(P)2 || Active.CurrentBoundary!=RootBoundary.Simulation)
                        throw new Exception("overlapping clock query");
                    Active.ClockOpen=true;
                    return (P)931;
                }
                if(component.StartsWith("Components.RawComponents.Current",StringComparison.Ordinal))
                {
                    if(!Active.Host || manager!=(P)2 || Active.StockSlot!=-1 || Active.InQuery)
                        throw new Exception("overlapping stock query");
                    Active.StockSlot=(int)Class(component)-30;
                    return (P)868;
                }
                if(Active.SelectedForJob!=null && manager==(P)2 && component=="Components.RawComponents.Selected" &&
                    !Active.InQuery && !Active.InArray && !Active.JobOpen)
                {
                    Active.InQuery=true;
                    return (P)650;
                }
                if(manager!=(P)2 || component!="Components.RawComponents.Selected" || Active.Selected==null ||
                    Active.InQuery || Active.InArray || !Active.Dispatching)
                    throw new Exception("selection query outside original dispatch");
                Active.InQuery=true;
                ++Active.Queries;
                return (P)650;
            }
        }

        internal sealed class SelectionFlag : IDisposable
        {
            readonly ulong[] original;
            internal SelectionFlag()
            {
                if(!Active.Host || Active.SelectedForJob!=null || Active.JobOpen || Active.InQuery || Active.InArray)
                    throw new Exception("outside host selection transaction");
                if(Active.JobFault=="tag")throw new InvalidOperationException("not enableable");
                original=Active.Selected??new ulong[]{1057,1127};
                Active.SelectedForJob=new System.Collections.Generic.HashSet<ulong>(original);
                Active.SelectionBoxes.Clear();
                Active.ProjectionDrains=0;
            }
            internal bool Read(P m,P e)
            {
                if(m!=(P)2 || Active.SelectedForJob==null || Active.JobOpen || Active.ProjectionDrains<1)
                    throw new Exception("read outside host selection");
                return Active.SelectedForJob.Contains(ReadUInt64(Field(e,"m_RawData")));
            }
            internal void Set(P m,P e,bool enabled)
            {
                if(Active.InQuery || Active.InArray || Read(m,e)==enabled)
                    throw new Exception("unnecessary or unsafe selection write");
                ulong token=ReadUInt64(Field(e,"m_RawData"));
                if(Active.JobFault=="ignored" && enabled && Active.ProjectionDrains==1)return;
                if(enabled)Active.SelectedForJob.Add(token);
                else Active.SelectedForJob.Remove(token);
                ++Active.ProjectionWrites;
                if(Active.JobFault=="partial" && enabled && Active.ProjectionDrains==1)
                    throw new InvalidOperationException("native write threw after updating");
            }
            public void Dispose()
            {
                var expected=Active.JobFault=="time-retired"?new[]{Active.Friendly}:original;
                if(Active.JobOpen || Active.InQuery || Active.InArray || !Active.SelectedForJob.SetEquals(expected) ||
                    Active.ProjectionDrains!=2)throw new Exception("host selection was not restored");
                ++Active.RestoredSelections;
                Active.SelectedForJob=null;
                Active.SelectionBoxes.Clear();
            }
        }

        static unsafe P SelectionArray(P value,string name,P[] args)
        {
            if(!Active.InQuery && !Active.JobOpen)throw new Exception("query not owned");
            if(Active.UnitScan)
            {
                var d=Active;
                var roots=new System.Collections.Generic.List<int>();
                if(d.Friendly!=0)roots.Add(3101);
                if(d.Enemy && !d.FilteredEnemy && !d.NoEnemyRoot)roots.Add(3102);
                if(d.Recruit)roots.Add(3103);
                if(value==(P)650 && !d.InArray)
                {
                    if(name=="CalculateEntityCount")return Number(roots.Count);
                    if(name=="Dispose"){d.InQuery=d.UnitScan=false;return P.Zero;}
                    if(name=="ToEntityArray" && args[0]==(P)653){d.InArray=true;return (P)652;}
                }
                if(value==(P)652 && d.InArray)
                {
                    if(name=="get_IsCreated")return (P)1;
                    if(name=="get_Length")return Number(roots.Count);
                    if(name=="Dispose"){d.InArray=false;return P.Zero;}
                    if(name=="get_Item")
                    {
                        if(d.DiscoveryIssue=="drift")++d.Version;
                        return (P)roots[*(int*)args[0]];
                    }
                }
                throw new Exception("unexpected host unit query access");
            }
            var selection=Active.SelectedForJob==null?Active.Selected:Active.SelectedForJob.Reverse().ToArray();
            if(Active.JobOpen && (Active.JobFault=="selection" ||
                Active.JobFault=="changed-context" && Active.Contexts>0))selection[0]^=1UL<<32;
            if(Active.JobOpen && Active.JobFault=="empty")selection=new ulong[0];
            if(value==(P)650 && !Active.InArray)
            {
                if(Active.JobOpen && name=="Dispose")throw new Exception("borrowed native query disposed");
                if(name=="CalculateEntityCount")return Number(Active.SelectionIssue=="large"?100001:selection.Length);
                if(name=="Dispose"){Active.InQuery=false;return P.Zero;}
                if(name=="ToEntityArray" && args[0]==(P)653)
                {
                    Active.InArray=true;
                    ++Active.Arrays;
                    return (P)652;
                }
            }
            if(value==(P)652 && Active.InArray)
            {
                if(name=="get_IsCreated")return (P)1;
                if(name=="get_Length")return Number(selection.Length+(Active.SelectionIssue=="length"?1:0));
                if(name=="Dispose"){Active.InArray=false;return P.Zero;}
                if(name=="get_Item")
                {
                    int i=*(int*)args[0];
                    if(i<0 || i>=selection.Length)throw new Exception("array overrun");
                    if(Active.SelectedForJob!=null)return Active.PinSelection(selection[i]);
                    if(Active.SelectionIssue=="revision")++Active.Version;
                    return (P)(705+i);
                }
            }
            throw new Exception("unexpected selection access "+name);
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        internal System.Collections.Generic.HashSet<ulong> SelectedForJob;
        internal readonly System.Collections.Generic.List<ulong> SelectionBoxes=new System.Collections.Generic.List<ulong>();
        internal int ProjectionDrains,ProjectionWrites,RestoredSelections;
        internal P PinSelection(ulong token)
        {
            if(SelectedForJob==null || !Host || token==0 || SelectionBoxes.Count>=100)
                throw new Exception("foreign selection entity");
            SelectionBoxes.Add(token);
            return (P)(2099+SelectionBoxes.Count);
        }
        public ulong[] Selected;
        public string SelectionIssue;
        internal int OrderGroup=51,OrderJobs,OrderDrains;
        internal bool GroupAttached;
        internal int LayoutWidth=2,PriorityKey,SubgroupResult;
        internal int LayoutCount=5,PendingWidth,PendingCount,FactorWrites,DensityWrites;
        internal float LayoutDensity=.75f;
        internal string LayoutFault;
        internal bool LayoutQuery;
        public bool InQuery,InArray;
        public int Queries,Arrays;
    }

    static void SelectionPlay(Driver[] d,CoopSession[] s,Action poll,string fault)
    {
        const string state="UnitCommands.UnitSwitchStateCommand";
        foreach(var peer in d)peer.TownTest=true;
        var h=d[0];
        var guest=d[1];
        if(fault!="selection")
        {
            guest.SelectionIssue=fault.Substring("selection-".Length);
            guest.Selected=new[]{guest.Friendly};
            guest.NextInput=guest.Input(state,0,11);
            Abort(poll,guest,"stale selection cannot reach host "+fault);
            Check(!guest.InQuery && !guest.InArray && guest.Arrays==1 && h.PreferenceWrites==0,
                "query and native array released after failure "+fault);
            return;
        }
        Native.Active=h;
        var grouping=NativeFormation.Groups(()=>h.Pointer,new System.Collections.Generic.HashSet<int>{17,21});
        Check(grouping.SetEquals(new[]{17}) && !h.LayoutQuery,"prefab without subgroup and child share the same formation");
        h.Trained=true;
        Wait(()=>d.Skip(1).All(p=>p.SawTrained && p.Preferences==2),poll);
        foreach(var p in d)
        {
            p.Selected=new ulong[0];
            NoClick(p,p.Input(state,42,10),poll,"empty query ignores prior UI selection");
            p.Selected=new[]{p.Friendly};
            p.SelectionIssue="large";
            NoClick(p,p.Input(state,42,10),poll,"selection limit before allocation");
            Check(p.Arrays==0 && !p.InQuery,"no allocation for empty or oversized selection");
            p.SelectionIssue="gone";
            NoClick(p,p.Input(state,42,10),poll,"selected entity gone");
            p.SelectionIssue=null;
            p.Selected=new[]{p.Friendly,p.Friendly};
            NoClick(p,p.Input(state,42,10),poll,"duplicate native selection");
            p.Selected=new[]{p.Friendly^(1UL<<32)};
            NoClick(p,p.Input(state,42,10),poll,"same index with different generation");
            p.Selected=new[]{p.UnitGeneration(420),p.Friendly};
            int mode=p==guest?10:11;
            Click(p,p.Input(state,0,mode),poll);
            byte expected=(byte)(mode==10?1:2);
            Wait(()=>d.All(v=>v.Primary==expected && v.Secondary==expected),poll);
            Check(h.LastUnit.Targets.SequenceEqual(new ulong[]{42,420}) && !p.InQuery && !p.InArray &&
                p.Queries==6 && p.Arrays==4,"original selected entities resolve to the shared pair on each peer");
        }
        guest.Selected=new[]{guest.Friendly};
        guest.NextInput=guest.Input(state,0,10);
        s[1].Boundary();
        guest.Selected=new[]{guest.UnitGeneration(420)};
        Wait(()=>d.All(v=>v.Primary==1 && v.Secondary==2),poll);
        Check(h.LastUnit.Targets.Single()==42 && guest.Queries==7,"selection cannot drift while request is in transit");

        foreach(var p in new[]{guest,h})
        {
            int slot=p.Host?0:1;
            p.CurrentBoundary=RootBoundary.None;
            if(!p.Host)p.World.AtBoundary=false;
            int writes=h.PreferenceWrites,results=p.Results.Count;
            var first=p.Input(state,0,p.Host?10:11);
            p.Selected=new[]{p.Friendly};
            Check(p.Confirm(first,s[slot]) && h.PreferenceWrites==writes && p.Results.Count==results,
                "original confirmation immediately freezes intent without a local write");
            p.Selected=new[]{p.UnitGeneration(420)};
            Check(!p.Confirm(first,s[slot]),"original serial cannot enter twice");
            p.DuplicateToken=(1UL<<50)+first.Serial;
            p.NextInput=p.Input(state,420,p.Host?11:10);
            if(!p.Host)p.World.AtBoundary=true;
            p.CurrentBoundary=RootBoundary.Simulation;
            poll();
            p.DuplicateToken=0;
            Check(!p.Accepted,"same entity from the boundary pump cannot use a new serial");
            Wait(()=>p.Results.Count==results+1 && d.All(v=>v.Primary==(p.Host?1:2)),poll);
            Check(d.All(v=>v.Secondary==2) && h.PreferenceWrites==writes+1 &&
                h.LastUnit.Targets.Single()==42,"host and guest confirmations preserve the clicked unit");
        }

        guest.CurrentBoundary=RootBoundary.None;
        guest.World.AtBoundary=false;
        foreach(var p in new[]{guest,h})
        {
            int slot=p.Host?0:1;
            guest.CurrentBoundary=p.Host?RootBoundary.Simulation:RootBoundary.None;
            guest.World.AtBoundary=p.Host;
            p.CurrentBoundary=RootBoundary.None;
            p.Selected=new[]{p.Friendly,p.UnitGeneration(420)};
            int count=h.FormationOrders;
            foreach(string issue in new[]{"missing","density","disposed","invalid-group"})
            {
                p.LayoutFault=issue;
                Check(!p.Confirm(p.Input("UnitCommands.UnitMoveCommand",0,0,28,13),s[slot]) &&
                    !p.LayoutQuery && h.FormationOrders==count,"no invented formation "+issue);
                p.Selected=new[]{p.Friendly,p.UnitGeneration(420)};
            }
            p.LayoutFault=null;
            p.LayoutWidth=2;
            p.LayoutCount=5;
            p.LayoutDensity=.75f;
            var march=p.Input("UnitCommands.UnitMoveCommand",0,0,28,13);
            march.Direction=(P)67;
            p.UiDirX=.8f;p.UiDirZ=-.6f;
            Check(p.Confirm(march,s[slot]) && !p.LayoutQuery && h.FormationOrders==count,"freeze original formation");
            p.LayoutWidth=1;
            // A new preview can appear on the host after either player clicks.
            h.LayoutWidth=1;
            h.LayoutCount=3;
            h.LayoutDensity=.5f;
            int resized=h.FactorWrites,spaced=h.DensityWrites;
            p.Selected=new[]{p.Friendly};
            p.CurrentBoundary=RootBoundary.Simulation;
            guest.World.AtBoundary=true;
            Wait(()=>h.FormationOrders==count+1,poll);
            var plan=h.LastUnit.Formation;
            Check(h.LastUnit.Targets.SequenceEqual(new ulong[]{42,420}) && h.LastUnit.DirectionX==.8f &&
                h.LastUnit.DirectionZ==-.6f && plan.Width==2 && plan.ReferenceCount==5 && plan.Density==.75f &&
                plan.Groups.Length==1 && plan.Groups[0].ObjectId==17 && plan.Groups[0].Align &&
                guest.MoveCopies==0 && guest.LocalSteps==0,"same original formation and drag direction at host");
            Check(h.LayoutWidth==1 && h.LayoutCount==3 && h.LayoutDensity==.5f &&
                h.FactorWrites==resized+2 && h.DensityWrites==spaced+2 &&
                guest.FactorWrites==0 && guest.DensityWrites==0,"restore newer host preview after squad drag");

            // Both peers can replace the orders of the very same pair.
            int jobs=h.QueueJobs,reads=h.OrderReads,points=h.PointReads;
            p.CurrentBoundary=RootBoundary.None;
            if(!p.Host)guest.World.AtBoundary=false;
            p.Selected=new[]{p.UnitGeneration(420),p.Friendly};
            p.LayoutWidth=2;
            Check(p.Confirm(p.Input("UnitCommands.UnitMoveCommand",0,0,17+slot,5),s[slot]),
                "accept squad ground click from either peer");
            p.Selected=new[]{p.Friendly};
            p.CurrentBoundary=RootBoundary.Simulation;
            guest.World.AtBoundary=true;
            Wait(()=>h.FormationOrders==count+2,poll);
            Check(h.QueueJobs==jobs+1 && h.PointReads==points+2 && h.OrderReads==reads+4 &&
                h.LastUnit.Targets.SequenceEqual(new ulong[]{42,420}) && h.JobX==17+slot && h.JobZ==5 &&
                h.Preview==2800 && h.SelectedForJob==null && guest.QueueJobs==0 && guest.LocalSteps==0,
                "one host job with two resolved destinations after selection changed");
        }
        guest.CurrentBoundary=RootBoundary.None;
        guest.World.AtBoundary=false;
        var overflow=guest.Input(state,0,11);
        for(int i=0;i<64;++i)
            if(!s[1].RequestTime(SessionTimeAction.Pause))throw new Exception("early control overflow");
        guest.Selected=new[]{guest.Friendly};
        int before=guest.Queries;
        Check(!guest.Confirm(overflow,s[1]) && before==guest.Queries,"bounded queue refuses before selection allocation");
        guest.World.AtBoundary=true;
        guest.CurrentBoundary=RootBoundary.Simulation;
        guest.NextInput=overflow;
        poll();
        Check(!guest.Accepted && h.Primary==1,"refused serial cannot leak to the next pump");
        Click(guest,guest.Input(state,42,11),poll);
        Wait(()=>d.All(v=>v.Primary==2),poll);
        Check(h.Secondary==2 && guest.LocalSteps==0,"next independent event remains usable while paused");
    }
}
