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
        static P FarmRead(int v,string name)
        {
            var plot=Active.FieldRows[Active.ReadingBuilding];
            var b=plot.Building;
            if(v==708 && name=="m_RawData")return (P)(long)Active.BuildingToken(b.State.Id,b.ObjectId);
            if(v==87 && name=="value")return Number(b.ObjectId);
            if(v==129 && name=="farm"){++Active.FieldReads;return (P)709;}
            if(v==709 && name=="m_RawData")
                return (P)(long)(Active.BuildingToken(plot.Farm,334)^(Active.FarmFault=="farm-owner"?1UL<<32:0));
            if(v!=14)throw new Exception("unexpected field component");
            scalar=name=="x"?b.State.X:name=="y"?b.State.Y:b.State.Z+(Active.FarmFault=="farm-pose"?1:0);
            return (P)17;
        }

        static P FarmComponent(P receiver,P entity,int kind)
        {
            bool present=entity==(P)709?kind==130:kind==129 || kind==87 || kind==13;
            if(receiver==(P)2)return (P)(present?6401:6400);
            if(receiver!=(P)81 || !present)throw new Exception("invalid farm component");
            return (P)kind;
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        public readonly Dictionary<ulong,FarmFieldRecord> FieldRows=new Dictionary<ulong,FarmFieldRecord>();
        public string FarmFault;
        public int FieldReads;
        ulong plotSerial=800;

        public int FarmFieldPrefab(int building,out int count)
        {
            count=building==334?5:0;
            return count==0?0:335;
        }

        public void PlaceFields(ulong root,BuildPlacement[] placements)
        {
            for(int i=0;i<placements.Length;i++)
            {
                if(FarmFault=="farm-missing" && i==2)continue;
                var pos=placements[i];
                ulong id=++plotSerial;
                var b=new BuildingRecord{ObjectId=335,Orientation=pos.Orientation,Children=new[]{new BuildingChildState()},
                    State=new StateRecord{Id=id,X=pos.X,Z=pos.Z,Health=25,RotationW=1}};
                if(FarmFault=="farm-rotate" && i==1)b.Orientation=(byte)((pos.Orientation+1)%4);
                var f=new FarmFieldRecord{Farm=root,Slot=(byte)(i==2 && FarmFault=="farm-duplicate"?1:i),Building=b,HasHealth=true};
                FieldRows.Add(id,f);
                changes.Insert(0,new Packet{Kind=MessageKind.FarmField,FarmField=f});
            }
        }

        public void RemoveFields(ulong root)
        {
            foreach(var pair in FieldRows.Where(x=>x.Value.Farm==root).ToArray())
            {
                if(FarmFault=="farm-removal" && pair.Value.Slot==3)continue;
                FieldRows.Remove(pair.Key);
                changes.Add(new Packet{Kind=MessageKind.FarmDelete,Id=pair.Key});
            }
        }

        public void UpdateField(ulong id)
        {
            var row=FieldRows[id];
            row.Building.State.HostTime++;
            row.Building.State.Health-=10;
            changes.Add(new Packet{Kind=MessageKind.FarmField,FarmField=row});
        }
    }

    static NativeInput FarmInput(Driver player,float x,byte facing)
    {
        var input=player.Input("ConstructionCommands.ConstructionBuildCommand",0,0,x,3);
        var plan=new BuildRequest{ObjectId=334,Orientation=facing,Fields=new BuildPlacement[5]};
        for(int i=0;i<5;i++)plan.Fields[i]=new BuildPlacement{X=x+i,Z=5,Orientation=(byte)((i+facing)%4)};
        input.Preview=plan;
        return input;
    }

    static void FarmPlay(Driver[] d,CoopSession[] s,Action poll,string fault)
    {
        var h=d[0];var g=d[1];
        foreach(var p in d)p.TownTest=true;
        if(fault!="farm")
        {
            int side=fault=="farm-owner"?1:0;
            var observer=d[side];
            if(fault=="farm-removal")
            {
                ulong parent=Click(h,FarmInput(h,7,1),poll).Created.Single();
                Wait(()=>g.FieldReads==5,poll);
                g.NextInput=g.Input("BuildingDestroyCommand",parent);
            }
            else g.NextInput=FarmInput(g,7,2);
            observer.FarmFault=fault;
            Abort(()=>Wait(()=>observer.Stopped>0,poll),observer,fault);
            bool native=fault=="farm-pose" || fault=="farm-owner";
            string log=File.ReadAllText(s[side].TracePath);
            Check(log.Contains(native?"farm-entity":"farm-layout") && (!native || log.Contains("farm-readback-failed")) &&
                g.LocalSteps==0 && (side!=0 || (fault=="farm-removal"?g.FieldRows.Count==5 && g.Stock[1]==20:
                    g.FieldRows.Count==0 && g.Stock[1]==50)),"invalid farm batch stops "+fault);
            return;
        }
        var ally=d[2];
        var invalid=FarmInput(ally,8,1);
        invalid.Preview.Fields=new BuildPlacement[0];
        Click(ally,invalid,poll,ResultCode.InvalidTarget);
        var ordinary=FarmInput(g,8,2);
        ordinary.Preview.ObjectId=330;
        Click(g,ordinary,poll,ResultCode.InvalidTarget);
        var overlap=FarmInput(h,8,0);
        overlap.Preview.Fields[4]=overlap.Preview.Fields[0];
        Click(h,overlap,poll,ResultCode.InvalidTarget);
        var blocked=FarmInput(g,8,3);
        blocked.Preview.Fields[2].X=-1;
        Click(g,blocked,poll,ResultCode.InvalidPosition);
        Check(h.TownWrites==0 && d.All(p=>p.Stock[1]==50),"farm preflight refuses invalid layout and blocked field");
        var plan=FarmInput(g,7,3);
        ulong root=Click(g,plan,poll).Created.Single();
        Wait(()=>d.All(p=>p.FieldRows.Count==5 && p.FieldReads==5 && p.Buildings.ContainsKey(root)),poll);
        Check(d.All(p=>p.FieldRows.Values.All(f=>f.Farm==root && f.Building.State.X==7+f.Slot &&
            f.Building.Orientation==(f.Slot+3)%4) && p.Stock[1]==20 && p.Stock[2]==6),
            "five rotated fields before parent, one charge and one batch");
        NoClick(g,plan,poll,"replayed farm confirmation cannot place twice");
        Click(h,FarmInput(h,17,2),poll,ResultCode.InsufficientResources);
        Click(ally,ally.Input("BuildingDestroyCommand",801),poll);
        Wait(()=>d.All(p=>p.FieldRows.Count==0 && p.Buildings.Count==0 && p.Stock[1]==50),poll);
        NoClick(h,h.Input("BuildingDestroyCommand",801),poll,"retired farm field cannot select former parent");
        Check(h.TownWrites==2 && d.All(p=>p.Paused && p.Stock[2]==8),"teammate cancels entire farm through a field");
        root=Click(h,FarmInput(h,8,0),poll).Created.Single();
        Wait(()=>d.All(p=>p.FieldRows.Count==5 && p.FieldReads==10),poll);
        h.Finish(root);
        h.UpdateField(806);
        Wait(()=>d.All(p=>p.FieldRows[806].Building.State.Health==15 && p.FieldReads==11),poll);
        Click(g,g.Input("BuildingDestroyCommand",root),poll);
        Wait(()=>d.All(p=>p.FieldRows.Count==0 && p.Stock[1]==35 && p.Stock[2]==7),poll);
        Check(h.TownWrites==4 && d.Skip(1).All(p=>p.LocalSteps==0 && p.TownWrites==0),
            "host rebuild, reliable field damage and guest demolition refund");
        foreach(var session in s)session.Dispose();
        Check(File.ReadAllText(s[0].TracePath).Contains("farm-publish") &&
            File.ReadAllText(s[1].TracePath).Contains("farm-apply"),"farm batch traces on both ends");
    }
}
