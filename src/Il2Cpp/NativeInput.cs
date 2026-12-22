using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // The original dispatcher owns this Entity until CaptureInputs returns.
    // Keep selection, preview and queue revision from the moment of confirmation.
    internal struct NativeCommand
    {
        internal readonly ulong Serial,World,TownRevision,Token;
        internal readonly P Entity;
        internal readonly ulong[] SelectionTokens;
        internal readonly BuildRequest Preview;
        internal readonly FormationPlan Formation;
        internal readonly bool ViewUpdate,ReadSelected;

        internal NativeCommand(ulong serial,ulong world,ulong revision,P entity,ulong token,
            ulong[] selection,BuildRequest preview,FormationPlan formation,bool viewUpdate,bool readSelected=false)
        {
            Serial=serial;World=world;TownRevision=revision;Entity=entity;Token=token;
            SelectionTokens=selection;Preview=preview;Formation=formation;ViewUpdate=viewUpdate;
            ReadSelected=readSelected;
        }

        // The original synchronous dispatcher can supply just the command
        // entity. Never use this path to reconstruct a delayed UI gesture.
        internal static NativeCommand AtDispatch(ulong serial,ulong generation,ulong revision,P entity,
            BuildRequest preview,FormationPlan formation,bool viewUpdate)
        {
            using(var value=new N.Ref(N.ExactObject(entity,N.Class("Unity.Entities.Entity"))))
            {
                ulong token=N.ReadUInt64(N.Field(value.Value,"m_RawData"));
                return new NativeCommand(serial,generation,revision,entity,token,null,preview,formation,viewUpdate,true);
            }
        }
    }

    internal sealed class NativeCommandReader : IDisposable
    {
        const string Manager="Unity.Entities.EntityManager", Debug=Manager+"/EntityManagerDebug",
            Entity="Unity.Entities.Entity", Tag=NativeInput.Prefix+"CommandDataTag",
            Target=NativeInput.Prefix+"CommandTargetData", Ground=NativeInput.Prefix+"CommandGroundPositionData",
            Direction=NativeInput.Prefix+"CommandGroundDirectionData", Modifiers=NativeInput.Prefix+"CommandModifyData",
            Parameter=NativeInput.Prefix+"CommandParameterData", Prefab="Unity.Entities.Prefab",
            Drop="Components.PickableResource", Disabled="Unity.Entities.Disabled", View=NativeInput.Prefix+"CommandViewUpdateTag";
        readonly NativeComponents components;
        readonly NativeWorldBinding world;
        NativeSelection selection;

        internal NativeCommandReader(NativeWorldBinding world)
        {
            this.world=world;
            var names=new List<string>{Tag,Target,Ground,Direction,Modifiers,Parameter,Prefab,Disabled,View,Drop};
            foreach(string key in NativeInput.Markers)names.Add(NativeInput.Prefix+key);
            if(N.FieldShape(Target,"value")!=Entity || N.FieldShape(Entity,"m_RawData")!="System.UInt64")
                throw new InvalidOperationException("Unexpected command target type");
            components=new NativeComponents(names);
        }

        N.Ref Optional(P m,P debug,P e,string name)
        {
            if(!components.Has(m,e,name))return null;
            return components.Read(debug,e,name,"Unexpected command component type");
        }

        static P Box(N.Ref value) { return value==null?P.Zero:value.Value; }
        static ulong Token(P entity) { return N.ReadUInt64(N.Field(entity,"m_RawData")); }
        static bool Exists(P manager,P entity)
        {
            return N.Bool(N.ValueCall(manager,"Exists",N.Unbox(entity)));
        }

        // Only the final producer can transfer a completed, job-free event.
        // Never infer ownership by scanning a live world's command query.
        void CheckEvent(NativeCommand cmd,P m,P e,int revision,P count)
        {
            if(!world.Matches() || N.ValueCall(m,"get_World")!=world.Root.Value ||
                revision!=N.Int(N.ValueCall(m,"get_Version")) || Token(e)!=cmd.Token || !Exists(m,e) ||
                !components.Has(m,e,Tag) || components.Has(m,e,View) || components.Has(m,e,Prefab) ||
                components.Has(m,e,Disabled))
                throw new InvalidOperationException("Lost exclusive command entity");
            int markers=0;
            foreach(string key in NativeInput.Markers)
                if(components.Has(m,e,NativeInput.Prefix+key))++markers;
            int expected=2; // CommandDataTag and exactly one action.
            if(components.Has(m,e,Target))++expected;
            if(components.Has(m,e,Ground))++expected;
            if(components.Has(m,e,Direction))++expected;
            if(components.Has(m,e,Modifiers))++expected;
            if(components.Has(m,e,Parameter))++expected;
            if(markers!=1 || N.Int(N.LoadInvoke(count,N.Unbox(m),N.Unbox(e)))!=expected ||
                revision!=N.Int(N.ValueCall(m,"get_Version")) || !world.Matches())
                throw new InvalidOperationException("Unexpected command entity composition");
        }

        internal bool ConsumeOwned(NativeCommand cmd,Func<bool> copy,Action guard)
        {
            guard();
            if(!cmd.ReadSelected || cmd.ViewUpdate || cmd.Entity==P.Zero || cmd.Token==0 ||
                cmd.World!=world.Generation || !world.Matches())
                throw new InvalidOperationException("Invalid command ownership");
            P type=N.Class(Manager);
            P count=N.ExactMethod(type,"GetComponentCount",false,"System.Int32",Entity);
            P destroy=N.ExactMethod(type,"DestroyEntity",false,"System.Void",Entity);
            using(var entity=new N.Ref(N.ExactObject(cmd.Entity,N.Class(Entity))))
            using(var manager=new N.Ref(N.ExactObject(N.Call(world.Root.Value,"get_EntityManager"),type)))
            {
                P m=manager.Value,e=entity.Value;
                int revision=N.Int(N.ValueCall(m,"get_Version"));
                if(N.ValueCall(m,"get_World")!=world.Root.Value || Token(e)!=cmd.Token)
                    throw new InvalidOperationException("Foreign command owner");
                if(!Exists(m,e))return false; // Repeated delivery of a consumed event.
                CheckEvent(cmd,m,e,revision,count);
                bool queued=copy();
                // All borrowed payloads and selection queries must have closed.
                // Even a refused request must not fall through to native play.
                guard();
                CheckEvent(cmd,m,e,revision,count);
                N.LoadInvoke(destroy,N.Unbox(m),N.Unbox(e));
                guard();
                if(!world.Matches() || N.ValueCall(m,"get_World")!=world.Root.Value ||
                    Token(e)!=cmd.Token || Exists(m,e))
                    throw new InvalidOperationException("Command retirement unconfirmed");
                return queued;
            }
        }

        const string Construction="Systems.ConstructionSystems.ConstructionSystem",
            Mode=Construction+"/ConstructionModeType",ObjectId="Door407.DOTS.Core.Runtime.Components.ObjectId",
            Facing="Utility.EnumsStorage.OrientationType",Orientation="Components.RawComponents.Orientation";

        static int Recipe(P system)
        {
            using(var id=new N.Ref(N.ExactObject(N.Field(system,"_buildingObjectId"),N.Class(ObjectId))))
                return N.Int(N.ExactObject(N.Field(id.Value,"value"),N.Class("System.Int32")));
        }

        static bool SinglePlacement(P system)
        {
            using(var mode=new N.Ref(N.ExactObject(N.Field(system,"_modeType"),N.Class(Mode))))
            {
                int value=N.Int(N.ExactObject(N.Field(mode.Value,"value__"),N.Class("System.Int32")));
                return value==N.EnumInt(Mode,"Single") && !N.Bool(N.Field(system,"_isFreeConstruction")) &&
                    !N.Bool(N.Field(system,"_hasDelayDiscardBuild"));
            }
        }

        // Read a completed local preview only while its producer owns the
        // original confirmation. Never create or update ConstructionSystem.
        // Multi-part, drag and grant modes require their own full recipe.
        BuildRequest Placement(P manager,P debug,ulong command)
        {
            P root=world.Root.Value;
            P type=N.TypeOf(Construction);
            P source=N.Call(root,"GetExistingSystemManaged",type);
            if(source==P.Zero)return null;
            using(var system=new N.Ref(N.ExactObject(source,N.Class(Construction))))
            {
                if(N.Call(system.Value,"get_World")!=root)
                    throw new InvalidOperationException("Construction preview changed");
                if(N.FieldShape(Construction,"_buildingObjectId")!=ObjectId ||
                    N.FieldShape(Construction,"_constructionEntity")!=Entity ||
                    N.FieldShape(Construction,"_modeType")!=Mode ||
                    N.FieldShape(Construction,"_isFreeConstruction")!="System.Boolean" ||
                    N.FieldShape(Construction,"_hasDelayDiscardBuild")!="System.Boolean" ||
                    N.FieldShape(Mode,"value__")!="System.Int32" ||
                    N.FieldShape(Orientation,"value")!=Facing || N.FieldShape(Facing,"value__")!="System.Byte")
                    throw new InvalidOperationException("Construction preview contract");
                if(!SinglePlacement(source))return null;
                int recipe=Recipe(source);
                if(recipe<=0)return null;
                using(var preview=new N.Ref(N.ExactObject(N.Field(source,"_constructionEntity"),N.Class(Entity))))
                using(var types=new NativeComponents(new[]{Orientation,ObjectId,Prefab}))
                {
                    P e=preview.Value;
                    ulong token=Token(e);
                    if(token==0 || token==command || !Exists(manager,e) || types.Has(manager,e,Prefab) ||
                        !types.Has(manager,e,ObjectId) || !types.Has(manager,e,Orientation))return null;
                    using(var id=types.Read(debug,e,ObjectId,"Construction preview changed"))
                        if(N.Int(N.ExactObject(N.Field(id.Value,"value"),N.Class("System.Int32")))!=recipe)return null;
                    byte facing;
                    using(var orientation=types.Read(debug,e,Orientation,"Construction preview changed"))
                    using(var value=new N.Ref(N.ExactObject(N.Field(orientation.Value,"value"),N.Class(Facing))))
                        facing=N.ComponentByte(N.Field(value.Value,"value__"));
                    if(facing>3)return null;
                    if(!world.Matches() || N.Call(root,"GetExistingSystemManaged",type)!=source ||
                        N.Call(source,"get_World")!=root || !SinglePlacement(source) || Recipe(source)!=recipe ||
                        Token(N.ExactObject(N.Field(source,"_constructionEntity"),N.Class(Entity)))!=token ||
                        !Exists(manager,e))throw new InvalidOperationException("Construction preview changed");
                    return new BuildRequest{ObjectId=recipe,Orientation=facing};
                }
            }
        }

        internal bool Read(NativeCommand cmd,Func<ulong,ulong> resolve,Func<NativeInput,bool> submit,out string reason)
        {
            reason="stale-command";
            if(cmd.Entity==P.Zero || cmd.Token==0 || cmd.World!=world.Generation || !world.Matches())return false;
            using(var entity=new N.Ref(N.ExactObject(cmd.Entity,N.Class(Entity))))
            using(var manager=new N.Ref(N.ExactObject(N.Call(world.Root.Value,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value,e=entity.Value;
                if(N.ValueCall(m,"get_World")!=world.Root.Value)throw new InvalidOperationException("Foreign entity manager");
                int revision=N.Int(N.ValueCall(m,"get_Version"));
                if(Token(e)!=cmd.Token || !Exists(m,e))return false;
                reason="inactive-command";
                if(!components.Has(m,e,Tag) || components.Has(m,e,Prefab) || components.Has(m,e,Disabled))return false;
                // Command tags may have no storage. Read their type, never a
                // component payload or an assumed offset for a zero-size tag.
                P marker=P.Zero;
                bool independent=false,build=false;
                if(components.Has(m,e,View)){reason="preview";return false;}
                reason="ambiguous-command";
                foreach(string key in NativeInput.Markers)
                {
                    string name=NativeInput.Prefix+key;
                    if(!components.Has(m,e,name))continue;
                    if(marker!=P.Zero)return false;
                    marker=N.Class(name);
                    // A teammate may have removed the selected entity while
                    // paused. Time controls never operate on that selection.
                    build=key=="ConstructionCommands.ConstructionBuildCommand";
                    independent=build || key=="TimeControlCommand" || key.StartsWith("SpellCommands.",StringComparison.Ordinal) ||
                        key=="GateAllOpenCloseCommand" || key=="AutoRepairGlobalCommand";
                }
                if(marker==P.Zero){reason="unknown-command";return false;}
                using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Debug))))
                using(var point=Optional(m,debug.Value,e,Ground))
                using(var direction=Optional(m,debug.Value,e,Direction))
                using(var parameter=Optional(m,debug.Value,e,Parameter))
                using(var modifiers=Optional(m,debug.Value,e,Modifiers))
                using(var target=Optional(m,debug.Value,e,Target))
                {
                    var preview=cmd.Preview;
                    if(build && cmd.ReadSelected && preview==null)
                    {
                        reason="placement-unavailable";
                        if(point==null || target!=null || direction!=null)return false;
                        preview=Placement(m,debug.Value,cmd.Token);
                        if(preview==null)return false;
                    }
                    reason="stale-selection";
                    // Global actions and ground spells do not consume the
                    // current selection or require an unrelated unit to live.
                    var selected=independent?null:cmd.SelectionTokens;
                    if(!independent && cmd.ReadSelected)
                    {
                        if(selected!=null)return false;
                        if(selection==null)selection=new NativeSelection();
                        selected=selection.Read(world,m,revision,cmd.Token);
                    }
                    if(selected!=null && selected.Length>100000)return false;
                    var ids=new ulong[selected==null?0:selected.Length];
                    var seen=ids.Length>1?new HashSet<ulong>():null;
                    for(int i=0;i<ids.Length;i++)
                    {
                        ids[i]=resolve(selected[i]);
                        if(ids[i]==0 || (seen!=null && !seen.Add(ids[i])))return false;
                    }
                    ulong id=0;
                    bool pickable=false;
                    if(target!=null)
                    {
                        reason="stale-target";
                        using(var value=new N.Ref(N.ExactObject(N.Field(target.Value,"value"),N.Class(Entity))))
                        {
                            ulong token=Token(value.Value);
                            if(token==0 || token==cmd.Token || !Exists(m,value.Value))return false;
                            id=resolve(token);
                            if(marker==N.Class(NativeInput.Prefix+"UnitCommands.UnitMoveCommand") ||
                                marker==N.Class(NativeInput.Prefix+"UnitCommands.UnitAttackCommand"))
                                pickable=components.Has(m,value.Value,Drop);
                            if(id==0 || !Exists(m,value.Value) || Token(value.Value)!=token)return false;
                        }
                    }
                    if(!world.Matches() || N.ValueCall(m,"get_World")!=world.Root.Value ||
                        revision!=N.Int(N.ValueCall(m,"get_Version")) || !Exists(m,e) || Token(e)!=cmd.Token)
                        throw new InvalidOperationException("Command world changed");
                    reason=null;
                    return submit(new NativeInput(cmd.Serial,cmd.World,cmd.TownRevision,marker,Box(point),
                        Box(parameter),Box(modifiers),ids,id,preview,cmd.Formation,false,Box(direction)){Pickable=pickable});
                }
            }
        }

        public void Dispose() { components.Dispose(); }
    }

    // The original dispatcher owns and consumes the local CommandDataTag.
    // Borrow boxed component copies only during the callback. Never return a
    // failed request to the local simulator or forward a preview update.
    internal struct NativeInput
    {
        internal ulong Serial,World,TownRevision;
        internal P MarkerClass,Ground,Direction,Parameter,Modifiers;
        internal ulong[] Selection;
        internal ulong Target;
        internal BuildRequest Preview;
        internal FormationPlan Formation;
        internal bool ViewUpdate,Pickable;

        internal NativeInput(ulong serial,ulong world,ulong revision,P marker,P ground,P parameter,P modifiers,
            ulong[] selected,ulong target,BuildRequest preview,FormationPlan formation,bool viewUpdate,
            P direction=default(P))
        {
            Serial=serial; World=world; TownRevision=revision;
            MarkerClass=marker; Ground=ground; Direction=direction; Parameter=parameter; Modifiers=modifiers;
            Selection=selected; Target=target; Pickable=false;
            Preview=preview; Formation=formation; ViewUpdate=viewUpdate;
        }

        internal const string Prefix="Components.Commands.";
        internal const string StateType="Utility.EnumsStorage.UnitStateCommandType";
        internal const string TimeType="Utility.EnumsStorage.TimeScaleTaskType";
        internal static readonly string[] Markers={
            "TimeControlCommand","ConstructionCommands.ConstructionBuildCommand","BuildingDestroyCommand",
            "WorkersDistributionLimitChangeCommand","WorkersRadiusChangeCommand","WorkLinkSetCommand",
            "BuildingConstructionPauseCommand","BuildingQueueUpCommand","ResourceRestrictionCommand",
            "MarketDealCommand","ToggleMarketDealRepeatStateCommand",
            "BuildingUpgradeCommand","BuildingCancelUpgradeCommand",
            "BuildingRepairCommand","BuildingAutoRepairCommand","AutoRepairGlobalCommand",
            "GateToggleCommand","GateAllOpenCloseCommand",
            "UnitTrainerFlagSetCommand","UnitTrainCommand","UnitTrainCancelCommand",
            "ResearchCommands.RunResearchCommand","ResearchCommands.CloseResearchCommand",
            "BuildingCommands.TowerSwitchPlaceCommand","UnitCommands.UnitToTowerCommand",
            "UnitCommands.UnitOutTowerCommand","UnitCommands.UnitAttackPointCommand",
            "UnitCommands.UnitMoveCommand","UnitCommands.UnitMoveAttackCommand",
            "UnitCommands.UnitPatrolCommand","UnitCommands.UnitAttackCommand","UnitCommands.UnitToggleHoldCommand",
            "UnitCommands.UnitSwitchStateCommand","UnitCommands.UnitDisbandCommand","UnitCommands.UnitCastHealCommand",
            "UnitCommands.UnitAutoCastCommand","UnitCommands.UnitMassHealCommand","UnitCommands.UnitBerserkCommand",
            "UnitCommands.UnitRageCommand","UnitCommands.UnitLastStandCommand","UnitCommands.UnitSpeedsCommand",
            "UnitCommands.UnitHorseDoseCommand","UnitCommands.UnitExplosiveArrowsCommand",
            "SpellCommands.SpellCastCommand","SpellCommands.SpellTargetMoveCommand","SpellCommands.SpellCancelCommand"
        };

        internal string Key()
        {
            if(ViewUpdate || MarkerClass==P.Zero)return null;
            P type=MarkerClass;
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

        CommandEnvelope SkillSelection(CommandEnvelope order,NativeInput input,HumanSkill skill)
        {
            order.Operation=Operation.UseSkill;
            order.Skill=new SkillRequest{Skill=skill};
            return ArmySelection(order,input.TownRevision);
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
            if((key=="UnitCommands.UnitMoveCommand" || key=="UnitCommands.UnitAttackCommand") &&
                (input.Pickable || drops.ContainsKey(input.Target)))return PickupInput(c,input);
            var m=new BuildingManagementRequest();
            switch(key)
            {
                case "SpellCommands.SpellCastCommand":
                case "SpellCommands.SpellTargetMoveCommand":
                case "SpellCommands.SpellCancelCommand":return SpellInput(key,input);
                case "BuildingUpgradeCommand":return UpgradeInput(input,c,false);
                case "BuildingCancelUpgradeCommand":return UpgradeInput(input,c,true);
                case "GateToggleCommand":return MaintenanceInput(input,c,BuildingAction.Gate);
                case "GateAllOpenCloseCommand":return MaintenanceInput(input,c,BuildingAction.AllGates);
                case "BuildingRepairCommand":return MaintenanceInput(input,c,BuildingAction.Repair);
                case "BuildingAutoRepairCommand":return MaintenanceInput(input,c,BuildingAction.AutoRepair);
                case "AutoRepairGlobalCommand":return MaintenanceInput(input,c,BuildingAction.GlobalAutoRepair);
                case "MarketDealCommand":return MarketInput(c,input,false);
                case "ToggleMarketDealRepeatStateCommand":return MarketInput(c,input,true);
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
                    if(c.Formation==null)
                    {
                        if(input.Target!=0 || input.Direction!=P.Zero || c.Targets==null || c.Targets.Length!=1)
                            return null;
                        c.Formation=units.SingleFormation(c.Targets[0]);
                        if(c.Formation==null)return null;
                    }
                    return c;
                case "UnitCommands.UnitAttackCommand":
                    c.Operation=Operation.AttackTarget;c.Target=input.Target;c.Mode=input.Mode();return c;
                case "UnitCommands.UnitAutoCastCommand":
                    // Only an explicitly identified Heal toggle is mapped.
                    // Other native auto-cast buttons must keep their own meaning.
                    if(input.Argument()!=N.EnumInt(NativeBattle.SkillType,"Heal") ||
                        ArmySelection(c,input.TownRevision)==null)return null;
                    bool? enabled=units.NextAutoHeal(c.Targets);
                    if(!enabled.HasValue)return null;
                    c.Operation=Operation.SetAutoCast;
                    c.Skill=new SkillRequest{Skill=HumanSkill.Heal,Enabled=enabled.Value};
                    return c;
                case "UnitCommands.UnitMassHealCommand":return SkillSelection(c,input,HumanSkill.MassHeal);
                case "UnitCommands.UnitBerserkCommand":return SkillSelection(c,input,HumanSkill.Berserk);
                case "UnitCommands.UnitRageCommand":return SkillSelection(c,input,HumanSkill.Rage);
                case "UnitCommands.UnitLastStandCommand":return SkillSelection(c,input,HumanSkill.LastStand);
                case "UnitCommands.UnitSpeedsCommand":return SkillSelection(c,input,HumanSkill.Speeds);
                case "UnitCommands.UnitHorseDoseCommand":return SkillSelection(c,input,HumanSkill.HorseDose);
                case "UnitCommands.UnitExplosiveArrowsCommand":return SkillSelection(c,input,HumanSkill.ExplosiveArrows);
                case "UnitCommands.UnitCastHealCommand":
                    if(!units.Live(input.Target,false))return null;
                    c.Operation=Operation.HealTarget;c.Target=input.Target;c.Mode=input.Mode();
                    return ArmySelection(c,input.TownRevision);
                case "UnitCommands.UnitToggleHoldCommand":
                    c.Operation=Operation.QueueHold;c.Mode=input.Mode();return c;
                case "UnitCommands.UnitDisbandCommand":
                    if(c.Targets.Length==0)return null;
                    foreach(ulong id in c.Targets)if(!units.Live(id,false))return null;
                    c.Operation=Operation.Disband;
                    return c;
                case "UnitCommands.UnitSwitchStateCommand":
                    int state=input.Argument();
                    if(state==N.EnumInt(NativeInput.StateType,"Stop"))c.Operation=Operation.Stop;
                    else if(state==N.EnumInt(NativeInput.StateType,"Hold"))c.Operation=Operation.ToggleHold;
                    else if(state==N.EnumInt(NativeInput.StateType,"Defend"))c.Operation=Operation.Defend;
                    else if(state==N.EnumInt(NativeInput.StateType,"DefendPriority"))c.Operation=Operation.DefendPriority;
                    else return null;
                    return Protocol.IsDefense(c.Operation)?ArmySelection(c,input.TownRevision):c;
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
