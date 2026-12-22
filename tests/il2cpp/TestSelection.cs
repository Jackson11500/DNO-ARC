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
            internal P Open(P manager,string component)
            {
                if(manager!=(P)2 || component!="Components.RawComponents.Selected" || Active.Selected==null ||
                    Active.InQuery || Active.InArray || Active.CurrentBoundary!=RootBoundary.Simulation)
                    throw new Exception("selection query outside original dispatch");
                Active.InQuery=true;
                ++Active.Queries;
                return (P)650;
            }
        }

        static unsafe P SelectionArray(P value,string name,P[] args)
        {
            if(!Active.InQuery)throw new Exception("query not owned");
            if(value==(P)650 && !Active.InArray)
            {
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
    }
}
