using System;
using System.IO;
using System.Linq;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        public PickableRecord Drop;
        public bool PickupHeld,DropReplaced;
        public int PickupWrites,Gone;
        public string PickupIssue;
        public ulong DropToken {get{return Host?9700UL:9800UL;}}
        public bool KnownPickable(int prefab,byte kind){return prefab==404 && kind==0;}
        public ulong PickableToken(ulong id,int prefab)
        {
            if(Drop==null || id!=Drop.Id || (prefab!=0 && prefab!=Drop.ObjectId))return 0;
            return DropReplaced?DropToken+(1UL<<32):DropToken;
        }
        public bool PickupPending(ulong id,ulong token)
        {
            if(!Host || Drop==null || id!=Drop.Id || token!=DropToken)throw new Exception("unknown pickup");
            return PickupHeld;
        }
        public void SpawnDrop()
        {
            Drop=new PickableRecord{Id=780,ObjectId=404,RotationW=1,Amount=7,ResourceType=1,Flags=1,
                Children=new[]{new PickableChildState()}};
            changes.Add(new Packet{Kind=MessageKind.Pickable,Pickable=Drop});
        }
        public void TakeDrop()
        {
            if(!Host || !PickupHeld || Drop==null || Paused)throw new Exception("early collection");
            Stock[1]+=Drop.Amount;
            changes.Add(new Packet{Kind=MessageKind.PickableDelete,Id=Drop.Id});
            Drop=null;PickupHeld=false;
        }
    }

    static void PickupPlay(Driver[] d,CoopSession[] s,Action poll,string fault)
    {
        var h=d[0];
        var a=d[1];
        foreach(var peer in d)peer.TownTest=true;
        h.SpawnDrop();
        Wait(()=>d.All(p=>p.Drop!=null && p.Drop.Amount==7),poll);
        const string move="UnitCommands.UnitMoveCommand",attack="UnitCommands.UnitAttackCommand";
        var first=a.Input(move,42,1);
        first.Target=780;
        if(fault!="pickup")
        {
            h.PickupIssue=fault;
            a.NextInput=first;
            Abort(()=>Wait(()=>h.PickupWrites>0,poll),h,fault);
            string code=fault=="pickup-credit"?"stock-mismatch":"pickup-queue";
            Check(a.Results.Count==0 && a.Stock[1]==50 && a.PickupWrites==0 &&
                h.PickupWrites==1 && File.ReadAllText(s[0].TracePath).Contains(code),
                "no retry or replica credit on inconsistent pickup "+fault);
            return;
        }
        var b=d[2];
        var second=b.Input(attack,42,2);
        second.Target=780;
        a.NextInput=first;b.NextInput=second;
        Wait(()=>a.Results.Count==1 && b.Results.Count==1,poll);
        var results=new[]{a.Results[0],b.Results[0]};
        Check(results.Count(v=>v.Code==ResultCode.Committed)==1 && results.Count(v=>v.Code==ResultCode.StaleOrder)==1 &&
            h.PickupWrites==1 && h.LastUnit.Operation==Operation.Pickup && h.LastUnit.Target==780 &&
            h.LastUnit.Mode==(results[0].Code==ResultCode.Committed?CommandMode.Append:CommandMode.Limited) &&
            d.All(p=>p.Stock[1]==50 && p.Paused),"two peers race for the same drop, one queued and no speculative reward");
        NoClick(a,first,poll,"pickup replay is ignored");
        // Original host order cancellation releases the claim without a reward.
        h.PickupHeld=false;
        var hostOrder=h.Input(move,42);
        hostOrder.Target=780;
        Click(h,hostOrder,poll);
        Check(h.PickupWrites==2 && h.LastUnit.Mode==CommandMode.Replace,
            "host can reassign a cancelled guest pickup");
        b.CommandFault="not-pickable";
        var bad=b.Input(move,42);
        bad.Target=780;
        NoClick(b,bad,poll,"missing pickable component cannot fall back to movement");
        b.CommandFault=null;
        var order=new CommandEnvelope{Operation=Operation.Pickup,Targets=new ulong[]{42},Target=780};
        h.DropReplaced=true;
        Issue(s,d,poll,1,order,ResultCode.InvalidTarget);
        h.DropReplaced=false;
        var late=a.Input(move,42);
        late.Target=780;
        Check(s[1].RequestTime(SessionTimeAction.Resume),"guest resumes after pickup");
        Wait(()=>d.All(p=>!p.Paused),poll);
        h.TakeDrop();
        Wait(()=>d.All(p=>p.Drop==null && p.Stock[1]==57),poll);
        NoClick(a,late,poll,"late pointer cannot target a removed drop");
        Issue(s,d,poll,2,order,ResultCode.InvalidTarget);
        Check(h.PickupWrites==2 && d.Skip(1).All(p=>p.PickupWrites==0 && p.Gone==1 && p.LocalSteps==0) &&
            d.All(p=>p.Stock[1]==57),"one reliable drop removal and one shared seven wood reward");
        h.SpawnDrop();
        Invalid(poll,"retired drop ID cannot reappear");
    }
}
