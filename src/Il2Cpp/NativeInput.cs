using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // The original dispatcher owns and consumes the local CommandDataTag.
    // Borrow boxed component copies only during the callback. Never return a
    // failed request to the local simulator or forward a preview update.
    internal struct NativeInput
    {
        internal ulong Serial,World,TownRevision;
        internal P Marker,Ground,Direction,Parameter,Modifiers;
        internal ulong[] Selection;
        internal ulong Target;
        internal BuildRequest Preview;
        internal FormationPlan Formation;
        internal bool ViewUpdate;

        internal NativeInput(ulong serial,ulong world,ulong revision,P marker,P ground,P parameter,P modifiers,
            ulong[] selected,ulong target,BuildRequest preview,FormationPlan formation,bool viewUpdate,
            P direction=default(P))
        {
            Serial=serial; World=world; TownRevision=revision;
            Marker=marker; Ground=ground; Direction=direction; Parameter=parameter; Modifiers=modifiers;
            Selection=selected; Target=target;
            Preview=preview; Formation=formation; ViewUpdate=viewUpdate;
        }

        internal const string Prefix="Components.Commands.";
        internal const string TimeType="Utility.EnumsStorage.TimeScaleTaskType";
        internal static readonly string[] Markers={
            "TimeControlCommand","ConstructionCommands.ConstructionBuildCommand","BuildingDestroyCommand",
            "WorkersDistributionLimitChangeCommand","WorkersRadiusChangeCommand","WorkLinkSetCommand",
            "BuildingConstructionPauseCommand","BuildingQueueUpCommand","ResourceRestrictionCommand",
            "UnitTrainerFlagSetCommand","UnitTrainCommand","UnitTrainCancelCommand",
            "ResearchCommands.RunResearchCommand","ResearchCommands.CloseResearchCommand",
            "BuildingCommands.TowerSwitchPlaceCommand","UnitCommands.UnitToTowerCommand",
            "UnitCommands.UnitOutTowerCommand","UnitCommands.UnitAttackPointCommand",
            "UnitCommands.UnitMoveCommand","UnitCommands.UnitMoveAttackCommand",
            "UnitCommands.UnitPatrolCommand","UnitCommands.UnitAttackCommand","UnitCommands.UnitToggleHoldCommand",
            "UnitCommands.UnitSwitchStateCommand"
        };

        internal string Key()
        {
            if(ViewUpdate || Marker==P.Zero)return null;
            P type=N.ObjectClass(Marker);
            foreach(string key in Markers)if(type==N.Class(Prefix+key))return key;
            return null;
        }

        internal int Argument()
        {
            if(Parameter==P.Zero)throw new InvalidDataException("Missing command parameter");
            var p=N.ExactObject(Parameter,N.Class(Prefix+"CommandParameterData"));
            return N.Int(N.ExactObject(N.Field(p,"parameter"),N.Class("System.Int32")));
        }

        internal SessionTimeAction Time(SessionTimeState state)
        {
            int v=Argument();
            if(v==N.EnumByte(TimeType,"Pause"))return SessionTimeAction.Pause;
            if(v==N.EnumByte(TimeType,"TogglePause"))return state.Paused?SessionTimeAction.Resume:SessionTimeAction.Pause;
            if(v==N.EnumByte(TimeType,"FirstSpeed"))return SessionTimeAction.Normal;
            if(v==N.EnumByte(TimeType,"SecondSpeed"))return SessionTimeAction.Double;
            if(v==N.EnumByte(TimeType,"ThirdSpeed"))return SessionTimeAction.Quadruple;
            if(v==N.EnumByte(TimeType,"Increase"))return state.Speed==0?SessionTimeAction.Normal:
                state.Speed==1?SessionTimeAction.Double:SessionTimeAction.Quadruple;
            if(v==N.EnumByte(TimeType,"Decrease"))return state.Speed>2?SessionTimeAction.Double:
                state.Speed>1?SessionTimeAction.Normal:SessionTimeAction.Pause;
            throw new InvalidDataException("Invalid time action");
        }

        internal bool Shift()
        {
            if(Modifiers==P.Zero)return false;
            var m=N.ExactObject(Modifiers,N.Class(Prefix+"CommandModifyData"));
            return N.Bool(N.ExactObject(N.Field(m,"HasShift"),N.Class("System.Boolean")));
        }

        // Unit commands carry the dispatcher's resolved queue mode. Shift on
        // its own cannot distinguish a normal move from an army speed limit.
        internal CommandMode Mode()
        {
            int value=Parameter==P.Zero?0:Argument();
            if(value<0 || value>2)throw new InvalidDataException("Invalid unit order mode");
            return (CommandMode)value;
        }

        static void ReadVector(P component,string type,float limit,out float x,out float z)
        {
            if(component==P.Zero)throw new InvalidDataException("Missing command vector");
            P data=N.ExactObject(component,N.Class(Prefix+type));
            using(var point=new N.Ref(N.ExactObject(N.Field(data,"value"),N.Class("Unity.Mathematics.float2"))))
            {
                x=N.Float(N.ExactObject(N.Field(point.Value,"x"),N.Class("System.Single")));
                z=N.Float(N.ExactObject(N.Field(point.Value,"y"),N.Class("System.Single")));
            }
            if(float.IsNaN(x) || float.IsNaN(z) || Math.Abs(x)>limit || Math.Abs(z)>limit)
                throw new InvalidDataException("Invalid command vector");
        }

        internal void Point(CommandEnvelope c)
        {
            ReadVector(Ground,"CommandGroundPositionData",10000,out c.X,out c.Z);
        }

        internal void Movement(CommandEnvelope c)
        {
            Point(c);
            if(Direction!=P.Zero)
                ReadVector(Direction,"CommandGroundDirectionData",1,out c.DirectionX,out c.DirectionZ);
            c.Formation=Formation;
        }
    }

    internal sealed partial class TownSession
    {
        // The panel selects buildings, not units. Bind the visible seat(s) to
        // stable IDs now, before a new town revision can replace the occupants.
        CommandEnvelope FromTowers(CommandEnvelope c,NativeInput input)
        {
            if(input.TownRevision!=revision || c.Targets.Length==0 || c.Targets.Length>GarrisonFrame.MaxTowers)
                return null;
            int seat=input.Parameter==P.Zero?-1:input.Argument();
            if(seat < -1 || seat>=GarrisonFrame.MaxSlots)return null;
            var occupants=new List<ulong>();
            ulong previous=0;
            foreach(ulong id in c.Targets)
            {
                GarrisonTower tower;
                if(id==previous || !towers.TryGetValue(id,out tower) || seat>=tower.Slots.Length)return null;
                previous=id;
                for(int i=seat<0?0:seat;i<(seat<0?tower.Slots.Length:seat+1);++i)
                {
                    ulong unit=tower.Slots[i].Unit;
                    if(unit!=0)occupants.Add(unit);
                }
            }
            if(occupants.Count==0)return null;
            c.Targets=occupants.ToArray();
            if(input.Target!=0)
            {
                c.Operation=Operation.EnterTower;
                c.Target=input.Target;
            }
            else if(input.Ground!=P.Zero)
            {
                c.Operation=Operation.LeaveTowerMove;
                input.Movement(c);
            }
            else c.Operation=Operation.LeaveTower;
            return c;
        }

        // Resolve queue indices and tower seats against the displayed snapshot
        // BEFORE Poll can replace it. The host checks the frozen identities again.
        internal CommandEnvelope Translate(string key,NativeInput input)
        {
            var c=new CommandEnvelope();
            if(input.Selection!=null)
            {
                if(input.Selection.Length>100000)return null;
                c.Targets=(ulong[])input.Selection.Clone();
                Array.Sort(c.Targets);
            }
            var m=new BuildingManagementRequest();
            switch(key)
            {
                case "ConstructionCommands.ConstructionBuildCommand":
                    if(input.Preview==null || input.Preview.FreeGrant)return null;
                    input.Preview.Validate();
                    if(input.Preview.Sections.Length==0)input.Point(c);
                    c.Targets=new ulong[0];
                    c.Operation=Operation.Build;
                    c.Build=input.Preview.Freeze();
                    return c;
                case "UnitTrainerFlagSetCommand":
                    c.Operation=Operation.SetRally;
                    input.Point(c);
                    return c;
                case "UnitTrainCommand":
                    c.Operation=Operation.Train;
                    c.Training=new TrainingRequest{Recipe=input.Argument(),Count=(byte)(input.Shift()?5:1)};
                    return c;
                case "UnitTrainCancelCommand":
                    TrainingRecord queue;
                    int index=input.Argument();
                    if(input.TownRevision!=revision || c.Targets.Length!=1 ||
                        !trainers.TryGetValue(c.Targets[0],out queue) || index<0 || index>=queue.Entries.Length)return null;
                    var entry=queue.Entries[index];
                    c.Operation=Operation.CancelTraining;
                    c.Training=new TrainingRequest{Recipe=entry.Recipe,Ticket=entry.Ticket,Count=(byte)(input.Shift()?5:1)};
                    return c;
                case "ResearchCommands.RunResearchCommand":
                case "ResearchCommands.CloseResearchCommand":
                    bool cancel=key=="ResearchCommands.CloseResearchCommand";
                    if(cancel && (input.TownRevision!=revision || research.Current<=0))return null;
                    c.Operation=cancel?Operation.CancelResearch:Operation.StartResearch;
                    c.Research=new ResearchRequest{Id=cancel?research.Current:input.Argument()};
                    c.Targets=new ulong[0];
                    return c;
                case "BuildingCommands.TowerSwitchPlaceCommand":
                    int pair=input.Argument();
                    GarrisonTower tower;
                    if(input.TownRevision!=revision || pair<0 || pair>65535 || c.Targets.Length!=1 ||
                        !towers.TryGetValue(c.Targets[0],out tower))return null;
                    byte first=(byte)(pair>>8),second=(byte)(pair&255);
                    if(first==second || first>=tower.Slots.Length || second>=tower.Slots.Length)return null;
                    c.Operation=Operation.SwapTowerSlots;
                    c.TowerSwap=new TowerSwapRequest{First=first,Second=second,FirstUnit=tower.Slots[first].Unit,
                        SecondUnit=tower.Slots[second].Unit};
                    return c;
                case "UnitCommands.UnitToTowerCommand":
                    c.Operation=Operation.EnterTower;c.Target=input.Target;c.Mode=input.Mode();return c;
                case "UnitCommands.UnitOutTowerCommand":
                    return FromTowers(c,input);
                case "UnitCommands.UnitAttackPointCommand":
                    // The game has InAttackPoint but no queued attack-point
                    // operation. Shift cannot turn this into an append.
                    c.Operation=Operation.AttackPoint;input.Point(c);return c;
                case "UnitCommands.UnitMoveCommand":
                case "UnitCommands.UnitMoveAttackCommand":
                case "UnitCommands.UnitPatrolCommand":
                    c.Operation=key=="UnitCommands.UnitPatrolCommand"?Operation.Patrol:
                        key=="UnitCommands.UnitMoveCommand"?Operation.Move:Operation.AttackMove;
                    input.Movement(c);
                    c.Mode=input.Mode();
                    return c;
                case "UnitCommands.UnitAttackCommand":
                    c.Operation=Operation.AttackTarget;c.Target=input.Target;c.Mode=input.Mode();return c;
                case "UnitCommands.UnitToggleHoldCommand":
                    c.Operation=Operation.QueueHold;c.Mode=input.Mode();return c;
                case "UnitCommands.UnitSwitchStateCommand":
                    int state=input.Argument();
                    if(state!=2 && state!=3)return null;
                    c.Operation=state==2?Operation.Stop:Operation.ToggleHold;
                    return c;
                case "BuildingDestroyCommand":m.Action=BuildingAction.Demolish;break;
                case "WorkersDistributionLimitChangeCommand":m.Action=BuildingAction.Workers;m.Value=input.Argument();break;
                case "WorkersRadiusChangeCommand":
                    int radius=input.Argument();
                    m.Action=BuildingAction.Radius;m.Value=radius==1?-1:radius==0?1:0;break;
                case "BuildingConstructionPauseCommand":m.Action=BuildingAction.Pause;m.Value=input.Argument();break;
                case "BuildingQueueUpCommand":m.Action=BuildingAction.Prioritize;break;
                case "ResourceRestrictionCommand":
                    int choice=input.Argument();
                    if(choice<1 || choice>3)return null;
                    m.Action=choice==1?BuildingAction.RestrictWood:choice==2?BuildingAction.RestrictStone:BuildingAction.RestrictIron;
                    break;
                case "WorkLinkSetCommand":
                    input.Point(c);
                    m.Action=BuildingAction.WorkTarget;
                    m.WorkTarget=new WorkTargetState{HasPoint=true,X=c.X,Z=c.Z,Target=input.Target};
                    c.X=c.Z=0;
                    break;
                default:return null;
            }
            c.Operation=Operation.ManageBuilding;
            c.Management=m;
            return c;
        }
    }
}
