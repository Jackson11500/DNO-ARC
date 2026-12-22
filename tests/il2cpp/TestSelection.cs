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
        internal static P ReturnClass(P method){if(method!=(P)650)throw new Exception();return (P)652;}
        internal static P ParameterClass(P method,uint index)
        {if(method!=(P)650 || index!=0)throw new Exception();return (P)653;}

        internal sealed class SingletonReader
        {
            internal int Count(P manager,string marker)
            {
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
                if(component==PrefabRegistry)
                {
                    if(manager!=(P)2 || Active.RegistryOpen || Active.CurrentBoundary!=RootBoundary.Simulation ||
                        (Active.Host?!Active.Frozen:Active.Loads!=0 || Active.Replica.Sequence!=0))
                        throw new Exception("prefab lookup outside the frozen host or guest menu");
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
                if(manager!=(P)2 || component!="Components.RawComponents.Selected" || Active.Selected==null ||
                    Active.InQuery || Active.InArray || !Active.Dispatching)
                    throw new Exception("selection query outside original dispatch");
                Active.InQuery=true;
                ++Active.Queries;
                return (P)650;
            }
        }

        static unsafe P SelectionArray(P value,string name,P[] args)
        {
            if(!Active.InQuery && !Active.JobOpen)throw new Exception("query not owned");
            if(value==(P)650 && !Active.InArray)
            {
                if(Active.JobOpen && name=="Dispose")throw new Exception("borrowed native query disposed");
                if(name=="CalculateEntityCount")return Number(Active.SelectionIssue=="large"?100001:Active.Selected.Length);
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
                if(name=="get_Length")return Number(Active.Selected.Length+(Active.SelectionIssue=="length"?1:0));
                if(name=="Dispose"){Active.InArray=false;return P.Zero;}
                if(name=="get_Item")
                {
                    int i=*(int*)args[0];
                    if(i<0 || i>=Active.Selected.Length)throw new Exception("array overrun");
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
        public ulong[] Selected;
        public string SelectionIssue;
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
