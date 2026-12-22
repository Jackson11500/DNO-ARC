using System;
using System.Linq;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Synthetic engine objects. The production reader selects exact boxed
    // overloads and checks actual entity and world identity on both peers.
    internal static partial class Native
    {
        internal const string FogType="Systems.FogOfWarCalculationSystem";
        internal const string GridType="Unity.Collections.NativeArray`1<System.Int32>";
        internal static P FogField(string member)
        {
            if((Active.Host?!Active.Frozen:!Active.Replica.IsolatedAtBoundary || Active.LocalSteps!=0) ||
                Active.CurrentBoundary!=RootBoundary.Simulation)throw new Exception("fog outside simulation boundary");
            if(member=="StaticFogComputeBuffer")return (P)691;
            if(member=="DynamicFogComputeBuffer")return Active.FogFault=="guest-alias"?(P)691:
                Active.FogFault=="guest-swap" && Active.FogUploads>0?(P)693:(P)692;
            if(member=="FogMapDynamicDependency")return (P)680;
            if(member=="FogMapStatic")return (P)681;
            if(member=="FogMapDynamic")return (P)682;
            throw new Exception(member);
        }
        internal sealed class FogPage : IDisposable
        {
            readonly TestCoopSession.Driver owner=Active;
            readonly Ref scratch;
            readonly int length;

            internal FogPage(P view,int length)
            {
                if(!owner.Host || owner.FogFences==0 || length<1 || length>NativeFogSource.PageCells)
                    throw new Exception("bad page allocation");
                scratch=new Ref((P)697);
                this.length=length;
                ++owner.PageAllocations;
                ++owner.PagePins;
            }
            internal void Read(P view,int[] target)
            {
                bool live=view==(P)682 || view==(P)686;
                int i=live?1:0;
                if(owner!=Active || !owner.Host || scratch.Value==P.Zero || target.Length!=length ||
                    ((int)view>=685 && length!=owner.FogLengths[i]))throw new Exception("foreign or stale fog page");
                int start=(int)view>=685?owner.FogStarts[i]:0;
                if(owner.FogFault=="page-copy")throw new InvalidOperationException("Native fog copy failed");
                Array.Copy(live?owner.Visible:owner.Explored,start,target,0,length);
                owner.PageCells+=length;
                if(owner.FogFault=="page-world")owner.Pointer=(P)90;
            }
            public void Dispose(){scratch.Dispose();--owner.PagePins;}
        }
        internal static P FogObject(P value,string name)
        {
            if(Active.Host && value==(P)690 && name=="get_World" && Active.CurrentBoundary==RootBoundary.Simulation)
                return Active.Pointer;
            if(Active.Host || !Active.Bound || Active.LocalSteps!=0 ||
                Active.CurrentBoundary!=RootBoundary.Simulation || !Active.Replica.IsolatedAtBoundary)
                throw new Exception("unsafe replica fog call");
            string f=Active.FogFault;
            if(value==(P)690)
            {
                if(name=="get_World")return f=="guest-world"?(P)11:Active.Pointer;
                if(name=="get_Enabled")return f=="guest-enabled"?(P)1:P.Zero;
                if(name=="RefreshFogOfWarRenderFeature"){++Active.FogRefresh;return P.Zero;}
            }
            else if(value==(P)691 || value==(P)692)
            {
                bool live=value==(P)692;
                if(name=="get_count")return (P)(live && f=="guest-count"?5:4);
                if(name=="get_stride")return (P)(!live && f=="guest-stride"?8:4);
                if(name=="IsValid")return live && f=="guest-invalid"?P.Zero:(P)1;
            }
            throw new Exception(name);
        }
        internal static Ref FogValues(int[] data)
        {
            if(Active.Host || data.Length<1 || data.Length>4)throw new Exception("unsafe fog values");
            int slot=Active.NextFogValue++%2;
            Active.FogArrays[slot]=(int[])data.Clone();
            return new Ref((P)(695+slot));
        }
        internal static void WriteFog(P view,P buffer,P data,int offset,int count)
        {
            bool live=buffer==(P)692;
            int i=live?1:0;
            if(Active.Host || Active.GuestWaits==0 || Active.LocalSteps!=0 || !Active.Replica.IsolatedAtBoundary ||
                (int)view!=(count==4?681:685)+i || (int)buffer!=691+i || (int)data!=695+i ||
                Active.FogArrays[i].Length!=count || offset<0 || offset+count>4 ||
                (count<4 && (Active.FogStarts[i]!=offset || Active.FogLengths[i]!=count)))
                throw new Exception("wrong fog region");
            if(live && Active.FogFault=="guest-upload")throw new InvalidOperationException("Native fog upload failed");
            Array.Copy(Active.FogArrays[i],0,live?Active.Visible:Active.Explored,offset,count);
            Array.Copy(Active.FogArrays[i],0,live?Active.RenderVisible:Active.RenderExplored,offset,count);
            ++Active.FogUploads;
            if(live && Active.FogUploads>2)
            {
                ++Active.FogWrites;
                if(Active.FailFog)Active.Visible[offset]^=1;
            }
        }
        internal static unsafe P FogCall(P value,string member,P[] args)
        {
            if(value==(P)680)
            {
                if(member=="Complete"){if(Active.Host)++Active.FogFences;else ++Active.GuestWaits;return P.Zero;}
                if(member=="get_IsCompleted")return (P)(Active.FogFault=="job"?0:1);
            }
            if(Active.FogFences+Active.GuestWaits==0)throw new Exception("fog dependency not drained");
            bool live=value==(P)682 || value==(P)686;
            int i=live?1:0;
            if(member=="GetSubArray")
            {
                Active.FogStarts[i]=*(int*)args[0];
                Active.FogLengths[i]=*(int*)args[1];
                return (P)(685+i);
            }
            if(member=="get_Length" && (int)value>=685)return (P)Active.FogLengths[i];
            if(member=="get_IsCreated")return (P)(live && Active.FogFault=="disposed"?0:1);
            if(member=="get_Length")return (P)(!live && Active.FogFault=="size"?5:Active.Explored.Length);
            if(member=="ToArray")return (P)(live?684:683);
            throw new Exception(member);
        }
        internal static int[] CopyFog(P p,int cells)
        {
            if(cells<1 || cells>4 || (p!=(P)683 && p!=(P)684))throw new Exception("fog array");
            bool live=p==(P)684;
            int[] grid=new int[cells];
            Array.Copy(live?Active.Visible:Active.Explored,cells==4?0:Active.FogStarts[live?1:0],grid,0,cells);
            if(live)
            {
                if(Active.FogFault=="copy")throw new InvalidOperationException("Native fog copy failed");
                if(Active.FogFault=="late" && Active.FogFences==3)grid[3]^=1;
                if(Active.FogFault=="version")++Active.Version;
                if(!Active.Host)
                {
                    ++Active.FogReads;
                    if(Active.FogFault=="guest-late" && Active.FogReads==2)grid[3]^=1;
                    if(Active.FogFault=="guest-size")return new int[3];
                }
            }
            return grid;
        }

        internal const string PlacementSystem="Systems.ConstructionSystems.ConstructionSystem";
        internal static readonly string[] VisualNames={"Components.MmAnimationPropertyType","Components.MmAnimationPropertyTime",
            "Components.MmAnimationPropertyLoop","Components.MmAnimationPropertyAttackSpeedModifier",
            "Components.MmAnimationPropertyEmission","Unity.Rendering.DisableRendering","Components.RawComponents.InHold",
            "Components.RawComponents.ArmyMoveLimiter","Components.Structs.NavigationAgentBaseData"};

        internal static void ValueClass(P k){if(k==P.Zero)throw new Exception("missing type");}
        internal static P ReadOnlyComponent(string name){return (P)(1000+(int)Class(name));}
        const string PrefabRegistry="Door407.DOTS.Core.Runtime.Components.PrefabsMapSingleton";
        const string PrefabTable="Unity.Collections.NativeParallelHashMap`2<Door407.DOTS.Core.Runtime.Components.ObjectId,Unity.Entities.Entity>";
        internal static Ref AtomInteger(string type,int value)
        {
            if(type!="Utility.EnumsStorage.OrientationType" || value<0 || value>3 || !Active.SiteCreating)
                throw new Exception("unexpected facing box");
            Active.NextFacing=(byte)value;
            return new Ref((P)3201);
        }
        internal static Ref AtomObjectId(int key)
        {
            Active.CatalogKey=key;
            return new Ref((P)980);
        }
        static P PrefabCall(P value,string name,P[] args)
        {
            var d=Active;
            string fault=d.CatalogFault;
            if(value==(P)987 && d.RegistryOpen)
            {
                if(name=="CalculateEntityCount")return (P)(fault=="missing" || fault=="lost" && d.RegistryQueries>1?0:1);
                if(name=="GetSingletonEntity")return (P)981;
                if(name=="Dispose"){d.RegistryOpen=false;return P.Zero;}
            }
            if(value==(P)983 && !d.RegistryOpen)
            {
                if(name=="get_IsCreated")return fault=="uncreated"?P.Zero:(P)1;
                if(name=="Count")return fault=="empty"?P.Zero:(P)200;
                if(args.Length!=1 || args[0]!=(P)980)throw new Exception("wrong local ObjectId key");
                if(name=="ContainsKey")return fault=="unknown"?P.Zero:(P)1;
                if(name=="get_Item")return (P)982;
            }
            throw new Exception("invalid prefab registry access");
        }

        internal static string FieldShape(string type,string name)
        {
            string shape=SessionCapture.Shape(type,name);
            if(shape!=null)return shape;
            if(type=="Systems.FightSystems.UnitCommandSystem" && name=="_formationUtility")return DestType;
            if(type=="Systems.FightSystems.UnitCommandSystem/QueueCommandJob" && name=="FormationUtility")return DestType+"/Reader";
            if(type==DestType && name=="_initializeData")return DestType+"/InitializeData";
            if(type==DestType && name=="CurrentSettings")return DestType+"/Settings";
            if(type==DestType+"/Settings" && (name=="targetPosition" || name=="targetDirection"))return "Unity.Mathematics.float2";
            if(type==DestType+"/Settings" && name=="hasDirection")return "System.Boolean";
            if(type=="UnityEngine.SceneManagement.SceneHandle" && name=="m_Value")return "UnityEngine.EntityId";
            if(type=="UnityEngine.EntityId" && name=="m_rawData")return "System.UInt64";
            if(type==LayoutComponent && name=="Container")return LayoutData;
            if((type=="Systems.GameStateSystems.GameState" || type=="Systems.FightSystems.UnitCommandSystem/QueueCommandJob")
                && name=="RayState")return "Unity.Collections.NativeReference`1<Systems.GameStateSystems.RayState>";
            if((type==LayoutData || type==LayoutData+"/GetGroupIdJob") && name=="GroupId")return GroupReference;
            if(type==LayoutData && name=="SubGroupMap")return SubgroupShape;
            if(type==LayoutData)return LayoutShapes[Array.IndexOf(LayoutFields,name)];
            if(type=="Unity.Mathematics.int2" && (name=="x" || name=="y"))return "System.Int32";
            if(type=="Unity.Entities.WorldTime" && name=="Time")return "Unity.Core.TimeData";
            if(type=="Unity.Core.TimeData" && name=="DeltaTime")return "System.Single";
            if(type==PrefabRegistry && name=="PrefabsMap")return PrefabTable;
            if(type==ClockType && (name=="timeSpeed" || name=="lastTimeSpeed"))return SpeedType;
            if(type=="Systems.FightSystems.UnitCommandSystem" && name=="_selectedUnitQueue")return "Unity.Entities.EntityQuery";
            if(type=="Systems.GameWorldUnloaderSystem" && name=="_unloadPending")return "System.Boolean";
            if(type=="Systems.GameWorldLoaderSystem" && name=="_worldLoadState")
                return "Utility.EnumsStorage.WorldLoadState";
            if(type=="Utility.EnumsStorage.WorldLoadState")return name=="value__"?"System.Int32":type;
            if(type==ClockType && name=="dirty")return "System.Boolean";
            if(type==SpeedType && name=="value__")return "System.Byte";
            if(type==ClockType && name=="elapsedTime")return Active.ClockFault=="shape"?"System.Double":"System.Single";
            if(type=="Systems.GameStateSystems.GameState" && name=="CommonState")return "Systems.GameStateSystems.CommonState";
            if(type=="Systems.GameStateSystems.CommonState" && Array.IndexOf(counts,name)>=0)
                return Active.CountFault=="shape" && name=="populationValue"?"System.Single":"System.Int32";
            if(type=="Systems.GameStateSystems.GameState" && name=="ResourceState")return "Systems.GameStateSystems.ResourceState";
            if(type=="Systems.GameStateSystems.ResourceState")
                return Active.HudFault=="shape" && name=="foodMaxValue"?"System.Single":"System.Int32";
            if(type=="Systems.GameStateSystems.GameStateUpdateHandler" && name=="_unemployedCitizensQuery")
                return Active.PopulationFault=="shape"?"Unity.Entities.Entity":"Unity.Entities.EntityQuery";
            if(type=="Utility.ResourceUtility" && name=="EntityContainer")return type+"/CurrentResourceEntityContainer";
            if(type=="Utility.ResourceUtility/CurrentResourceEntityContainer")
                return name=="IsInitialized"?"System.Boolean":"Unity.Entities.Entity";
            if(type==PlacementSystem)
            {
                if(name=="_buildingObjectId")return "Door407.DOTS.Core.Runtime.Components.ObjectId";
                if(name=="_modeType")return PlacementSystem+"/ConstructionModeType";
                if(name=="_constructionEntity")return "Unity.Entities.Entity";
                if(name=="_isFreeConstruction" || name=="_hasDelayDiscardBuild")return "System.Boolean";
            }
            if(type==PlacementSystem+"/ConstructionModeType" && name=="value__")return "System.Int32";
            int visual=Array.IndexOf(VisualNames,type);
            if(visual>=0 && visual<=4 && name=="Value" || visual==8)return "System.Single";
            if(visual==7 && name=="navigationLimiter")return VisualNames[8];
            if(type=="Components.RawComponents.HideUnitInFog" && name=="Value")return "System.Single";
            if(type=="Components.HealthBarReference" && name=="Bar")return "Unity.Entities.Entity";
            if(type=="Components.BarFillPercent" && name=="Value" || name=="underAttackTimerEnd")return "System.Single";
            if(type=="Utility.EnumsStorage.UnitTowerSize" && name=="value__")return "System.Byte";
            if(type==FogType && name.EndsWith("FogComputeBuffer"))return "UnityEngine.ComputeBuffer";
            if(type==FogType)return name=="FogMapDynamicDependency"?"Unity.Jobs.JobHandle":GridType;
            switch(name)
            {
                case "value":return Class(type)==(P)93?"Unity.Entities.Entity":Class(type)==(P)87?"System.Int32":"Utility.EnumsStorage.OrientationType";
                case "Value":case "Unit":case "PlacesHolder":return "Unity.Entities.Entity";
                case "UnitTowerSize":return "Utility.EnumsStorage.UnitTowerSize";
                case "Place":return "Unity.Mathematics.float3";
                case "PositionIndex":case "UnitOnTowerCount":return "System.Int32";
                case "TargetEntity":case "MergeEntity":case "AdditionalMergeEntity":
                case "ghost":case "rootUnit":case "farm":return "Unity.Entities.Entity";
                case "opened":case "toOpen":return "System.Boolean";
                case "time":case "timeToEnd":return "System.Single";
                case "isFixed":return "System.Boolean";
                case "m_RawData":return "System.UInt64";
                case "currentHealth":return "System.Single";
                case "Position":return "Unity.Mathematics.float3";
                case "value__":return "System.Byte";
                default:throw new Exception("unexpected component field");
            }
        }

        internal static Ref NewRecordArray(P type,int length)
        {
            var d=Active;
            if(type==(P)11 && length==128 && d.SiteItems==null && (d.Host && d.ReadingBuilding!=0 ||
                !d.Host && d.SiteCreating && d.Replica.IsolatedAtBoundary && d.LocalSteps==0))
            {
                d.SiteItems=new ulong[length];
                return new Ref((P)2971);
            }
            if(type!=(P)11 || length!=256 || d.SpawnItems!=null ||
                !d.Host && (!d.Replica.IsolatedAtBoundary || d.LocalSteps!=0))throw new Exception("unsafe spawn array");
            d.SpawnItems=new ulong[length];
            return new Ref((P)2970);
        }

        internal static unsafe P SiteCall(string name,P[] args)
        {
            var d=Active;
            if(d.CurrentBoundary!=RootBoundary.Simulation || d.SiteItems==null ||
                !d.Host && (!d.Replica.FrozenAndBound || !d.Replica.IsolatedAtBoundary || d.LocalSteps!=0))
                throw new Exception("unfenced construction array");
            if(name=="get_Length")return (P)d.SiteItems.Length;
            if(name=="SetValueImpl" && args.Length==2 && args[0]==(P)(d.Host?708:3200))
            {
                int index=*(int*)args[1];
                ulong old=d.SiteItems[index];
                if(old!=0)
                {
                    if(d.Host?d.Buildings.ContainsKey(old-1000):d.ReplicaSites.ContainsValue(old))
                        throw new Exception("overwritten live site");
                    ++d.SiteReuses;
                }
                d.SiteItems[index]=ReadUInt64(Field(args[0],"m_RawData"));
                if(d.SiteFault=="index")d.SiteItems[index]^=1UL<<33;
                return P.Zero;
            }
            if(name!="GetValueImpl" || args.Length!=1)throw new Exception("unexpected construction access");
            ulong token=d.SiteItems[*(int*)args[0]];
            if(d.ReadingBuilding!=0 || d.SiteCreating)
            {
                d.SiteReadback=token;
                return (P)3203;
            }
            if(d.Host)
            {
                if(d.SiteBoxToken!=0)throw new Exception("overlapping host entity copies");
                d.SiteBoxToken=token;
                d.ReadingBuilding=token-1000;
                ++d.SiteIndexReads;
                return (P)708;
            }
            if(d.RemovingSite!=0 || d.SpawnFences!=d.Instances+d.SiteInstances+d.SiteReads+d.RemovalRequests+1)
                throw new Exception("construction read without job fence");
            ++d.SiteReads;
            ulong id=d.ReplicaSites.Single(p=>p.Value==token).Key;
            d.RemovingSite=id;
            d.RemovingPrefab=d.Buildings[id].ObjectId;
            d.SiteFacing=d.SiteFacings[id];
            d.SiteHp=d.SiteHealth[id];
            d.SiteSerial=token^(d.SiteFault=="swapped"?1UL<<40:0);
            d.SiteDestroyed=false;
            return (P)3200;
        }

        internal static unsafe P SpawnCall(string name,P[] args)
        {
            var d=Active;
            if(d.CurrentBoundary!=RootBoundary.Simulation ||
                !d.Host && (!d.Replica.FrozenAndBound || !d.Replica.IsolatedAtBoundary || d.LocalSteps!=0))
                throw new Exception("unfenced spawn array");
            if(name=="get_Length")return (P)d.SpawnItems.Length;
            if(name=="SetValueImpl" && args.Length==2 && (d.Host?
                args[0]==(P)3102 || args[0]==(P)3103:args[0]==(P)2962))
            {
                int index=*(int*)args[1];
                if(d.SpawnItems[index]!=0)throw new Exception("reused replica slot");
                d.SpawnItems[index]=ReadUInt64(Field(args[0],"m_RawData"));
                return P.Zero;
            }
            if(name!="GetValueImpl" || args.Length!=1)throw new Exception("unexpected spawn access");
            ++d.SpawnReads;
            ulong token=d.SpawnItems[*(int*)args[0]];
            // The selection job holds several Entity copies concurrently.
            // Preserve each token instead of sharing the scalar test box.
            if(d.Host && token==d.EnemyToken && d.NoEnemyRoot)return (P)3102;
            if(d.SelectedForJob!=null)return d.PinSelection(token);
            if(token==d.EnemyToken && d.Enemy)d.Subject=71;
            else if(token==(d.Host?1700UL:1900UL) && d.Recruit)d.Subject=420;
            else throw new Exception("unregistered or retired replica");
            if(d.BirthFault=="swapped")d.Subject=42;
            return (P)11;
        }

        internal static Ref PinnedArray(string type,P[] items)
        {
            if(type!="Unity.Entities.Entity" || Active.IndexItems!=null)throw new Exception("unexpected array");
            Active.IndexItems=(P[])items.Clone();
            Active.IndexCopies=items.Length;
            return new Ref((P)850);
        }

        internal static unsafe P IndexCall(string name,P[] args)
        {
            var d=Active;
            if(d.IndexItems==null)throw new Exception("released index");
            if(name=="get_Length")return (P)(d.IndexItems.Length+(d.IndexFault=="length"?1:0));
            if(name!="GetValueImpl" || args.Length!=1)throw new Exception("invalid entity array access");
            int slot=*(int*)args[0];
            var item=d.IndexItems[slot];
            if(d.IndexCopies>0)
            {
                --d.IndexCopies;
                if(d.IndexFault=="element")return (P)33;
                if(d.IndexFault=="swap")return d.IndexItems[1-slot];
                return item;
            }
            if(!d.Host && d.Replica.ApplyingBaseline)
            {
                if(d.CurrentBoundary!=RootBoundary.Simulation || d.LocalSteps!=0 || d.OpeningActors!=null ||
                    d.World.Starts!=0 || d.Replica.IsolatedAtBoundary)throw new Exception("unguarded map bind");
                ++d.BindingReads;
                return item;
            }
            if(d.CurrentBoundary!=RootBoundary.Simulation || !d.Host && (!d.Replica.IsolatedAtBoundary || d.LocalSteps!=0))
                throw new Exception("index outside guarded world");
            ++d.IndexReads;
            if(item==(P)940)
            {
                if(!d.Host || !d.OpeningCrew)throw new Exception("guest touched live passenger");
                d.CrewInspection=true;
                return item;
            }
            // The enemy may already be pinned in the scalar box while the
            // selection and queue readers visit an opening friendly.
            if(item==(P)701 && d.SelectedForJob!=null)return d.PinSelection(d.Friendly);
            if(item==(P)701){d.Subject=42;return d.Friendly==0 && d.OpeningCrew?item:(P)11;}
            if(d.ReadingBuilding!=0)throw new Exception("nested building read");
            d.ReadingBuilding=item==(P)702?57UL:item==(P)893?58UL:(ulong)((int)item+91);
            return (P)708;
        }

        internal static string BoxShape(P p)
        {
            if(p==(P)195)return "Unity.Collections.NativeReference`1<Systems.GameStateSystems.RayState>";
            if(p==(P)190)return GroupReference;
            if(p==(P)186)return SubgroupShape;
            if(p==(P)188)return SubgroupIterator;
            if((int)p>=181 && (int)p<=184)return LayoutShapes[(int)p-181];
            if(p==(P)983)return Active.CatalogFault=="shape"?"System.Int32":PrefabTable;
            if(p==(P)2971)return "Unity.Entities.Entity[]";
            if(p==(P)2970)return Active.BirthFault=="array"?"System.Int32[]":"Unity.Entities.Entity[]";
            if(p==(P)850)return Active.IndexFault=="shape"?"System.UInt64[]":"Unity.Entities.Entity[]";
            if(p==(P)681 || p==(P)682)return Active.FogFault=="shape"?"System.Int32[]":GridType;
            if(p!=(P)700 || Active.Host || Active.CurrentBoundary!=RootBoundary.Initialization)
                throw new Exception("mapping outside loader");
            return Active.OpeningFault=="map-type"?"System.Int32":
                "Unity.Collections.NativeParallelHashMap`2<System.Int32,Unity.Entities.Entity>";
        }

        internal static unsafe P Loaded(P value,string name,P[] args)
        {
            BoxShape(value);
            if(name=="get_IsCreated")return (P)1;
            if(name=="Count")return (P)(Active.OpeningFault=="map-count" && Active.MapReads!=0?0:Active.OpeningFarm?7:Active.OpeningWalls || Active.OpeningCrew && Active.OpeningBuilding?3:2);
            if(args.Length!=1)throw new Exception("key");
            int id=*(int*)args[0];
            if(Active.OpeningCrew && id==31)
            {
                if(name=="ContainsKey")return Active.CrewFault=="map"?P.Zero:(P)1;
                if(name!="get_Item")throw new Exception("illegal passenger mapping");
                ++Active.MapReads;
                return (P)940;
            }
            if(Active.OpeningFarm && id>=801 && id<=805)
            {
                if(name=="ContainsKey")return (P)(Active.FarmFault=="field-missing" && id==803?0:1);
                if(name!="get_Item")throw new Exception("bad field key");
                ++Active.MapReads;
                return (P)(id-91);
            }
            if(id!=42 && (id!=57 || !Active.OpeningBuilding) && (id!=58 || !Active.OpeningWalls))throw new Exception("unknown entity");
            if(name=="ContainsKey")return (P)(Active.OpeningFault=="missing"?0:1);
            if(name!="get_Item")throw new Exception("borrowed map changed");
            ++Active.MapReads;
            return (P)(id==42 || Active.OpeningFault=="duplicate"?701:id==58?893:702);
        }

        internal static P ComponentCall(P method,P receiver,P entity,P component)
        {
            if(((int)entity==3102 || (int)entity==3103) && method==receiver && Active.Host)
            {
                if(Active.InQuery || Active.InArray)throw new Exception("borrowed unit query not released");
                int key=(int)component-1000;
                bool present=key==89 || key==13 || key==12 || (key==87 && Active.DiscoveryIssue!="incomplete") ||
                    key==86 && entity==(P)3102;
                if(receiver==(P)2)return (P)(present?6401:6400);
                if(receiver==(P)81 && key==87 && present)
                {
                    Active.QueryPrefab=entity==(P)3102?19:17;
                    return (P)3111;
                }
                throw new Exception("unrelated host unit read");
            }
            if(entity==(P)3200 && method==receiver && (Active.SiteCreating || Active.RemovingSite!=0))
            {
                int key=(int)component-1000;
                bool present=key==90 || key==87 || key==13 || key==12 ||
                    key==198 && Active.RemovingSite!=0 && (Active.SiteFault=="linked" || Active.SiteFault=="linked-retained") ||
                    key==83 && Active.SiteFault!="missing" || key==89 && Active.SiteFault=="unit";
                if(receiver==(P)2)return (P)(present?6401:6400);
                if(receiver==(P)81 && present)return (P)(key==87?984:key);
                throw new Exception("unknown construction component");
            }
            if(entity==(P)394 && method==receiver && Active.Dispatching)
            {
                int kind=(int)component-1000;
                bool present=kind==83?Active.PreviewIssue!="facing":kind==87 || kind==91 && Active.PreviewIssue=="prefab";
                if(receiver==(P)2)return (P)(present?6401:6400);
                if(receiver==(P)81 && present && (kind==87 || kind==83))return (P)kind;
                throw new Exception("invalid preview read");
            }
            if((entity==(P)2962 || entity==(P)2966) && method==receiver)
            {
                int key=(int)component-1000;
                bool present=entity==(P)2966?key==138:key==89 || key==87 || key==13 ||
                    key==86 && Active.CatalogKey==19 || (key==137 || key==198) && Active.LiveBars ||
                    key==198 && Active.BirthFault=="linked";
                if(receiver==(P)2)
                {
                    if(key==198 && present && Active.LiveBars) {Active.LinkedRead=true;Active.ReadingRetirement=false;}
                    return (P)(present?6401:6400);
                }
                if(receiver!=(P)81 || !present)throw new Exception("unknown instance component");
                if(key==87)return (P)984;
                if(key==137)return (P)2964;
                if(key==138)return (P)2969;
                throw new Exception("unexpected instance field");
            }
            if((entity==(P)981 || entity==(P)982) && method==receiver)
            {
                int key=(int)component-1000;
                bool present=entity==(P)981?key==143:key==91 && Active.CatalogFault!="live" || key==87 ||
                    key==13 || key==137 && Active.LiveBars && !Active.KnownBuilding(Active.CatalogKey) ||
                    key==86 && Active.CatalogKey==19 && Active.BirthFault!="template" ||
                    key==(Active.CatalogKey==17 || Active.CatalogKey==19?89:90) && Active.CatalogFault!="kind" ||
                    key==90 && Active.CatalogFault=="ambiguous";
                if(receiver==(P)2)return (P)(present?6401:6400);
                if(receiver!=(P)81 || !present)throw new Exception("unknown prefab component");
                if(key==137)return (P)2963;
                if(key==143)return (P)143;
                if(key==87)return (P)984;
                throw new Exception("unexpected prefab payload");
            }
            if(entity==(P)940 && method==receiver && (Active.CrewAccess || Active.CrewInspection || Active.TrainedCrew))
            {
                int key=(int)component-1000;
                bool exists=key==104 && Active.CrewFault!="citizen" || key==141 && Active.CrewFault!="ghost" && ((Active.TrainedCrew?Active.Recruit:Active.Friendly!=0) || Active.CrewFault=="sticky") ||
                    key==87 || key==91 && Active.CrewFault=="prefab" || key==98 && Active.CrewFault=="marked";
                if(receiver==(P)2)return (P)(exists?6401:6400);
                if(receiver==(P)81 && exists)return (P)key;
                throw new Exception("wrong crew component");
            }
            if(entity==(P)180 && method==receiver && component==(P)1176 && Active.Dispatching && !Active.LayoutQuery)
            {
                if(receiver==(P)2)return (P)6401;
                if(receiver==(P)81)return (P)176;
            }
            if(entity==(P)169 && method==receiver && Active.SceneQuery)
            {
                int key=Active.QueryUnload?167:166;
                if(component!=(P)(1000+key))throw new Exception("wrong scene request");
                return receiver==(P)2?(P)6401:(P)key;
            }
            if(entity==(P)997 && method==receiver)
            {
                if(!Active.JobOpen || !Active.Host)throw new Exception("wrong world time");
                if(receiver==(P)2)return (P)(component==(P)1144 && Active.JobFault!="time-missing"?6401:6400);
                if(receiver==(P)81 && component==(P)1144)return (P)144;
                throw new Exception("unexpected world time component");
            }
            if(entity==(P)932 && method==receiver)
            {
                if(receiver==(P)2)return (P)(component==(P)1140 && Active.ClockFault!="missing" ||
                    component==(P)1091 && Active.ClockFault=="prefab"?6401:6400);
                if(receiver==(P)81 && component==(P)1140)return (P)140;
                throw new Exception("unexpected time component");
            }
            if((int)entity>=861 && (int)entity<=866 && method==receiver)
                return StockComponent(receiver,(int)entity,(int)component-1000);
            if(entity==(P)891 && method==receiver)
            {
                string barIssue=Active.BarFault;
                bool present=component==(P)1138 && barIssue!="missing" || component==(P)1091 && barIssue=="prefab" ||
                    component==(P)1089 && barIssue=="unit" || component==(P)1085 && barIssue=="parent";
                if(receiver==(P)2)return (P)(present?6401:6400);
                if(receiver==(P)81 && present)return (P)((int)component-1000);
                throw new Exception("unexpected combat bar read");
            }
            if(entity==(P)851 && method==receiver)
            {
                bool present=component==(P)1138 && Active.VisualFault!="missing" ||
                    component==(P)1091 && Active.VisualFault=="prefab";
                if(receiver==(P)2)return (P)(present?6401:6400);
                if(receiver==(P)81 && present)return (P)138;
                throw new Exception("unexpected health bar read");
            }
            if((entity==(P)708 || entity==(P)709) && method==receiver && Active.FieldRows.ContainsKey(Active.ReadingBuilding))
                return FarmComponent(receiver,entity,(int)component-1000);
            if(entity==(P)750 && method==receiver)return HolderComponents(receiver,(int)component-1000);
            if(entity==(P)708 && method==receiver)return BuildingComponent(receiver,(int)component-1000);
            if(entity==(P)707 && method==receiver)
            {
                int kind=(int)component-1000;
                if(!Active.RayRead || (kind==122 && !Active.Host))throw new Exception("guest reading ray simulation");
                bool present=kind==87 || kind==13 || kind==122 || (kind==85 && Active.SpellFault=="ray-parent");
                if(receiver==(P)2)return (P)(present?6401:6400);
                if(receiver!=(P)81 || !present)throw new Exception("wrong ray component");
                if(kind==13 && Active.SpellFault=="ray-drift")++Active.Version;
                return (P)kind;
            }
            if(Active.JobOpen && component==(P)1139 && method==receiver && receiver==(P)2)
            {
                if(!Active.Host || !Active.DirectJob || (!Active.EnqueueTarget &&
                    (Active.AfterJob? !Active.Allocated || !Active.CheckedPoint : Active.Allocated)) || Active.OrderAccess ||
                    !Active.IsMoveActor(entity))
                    throw new Exception("unowned move read");
                if(Active.JobFault=="move-no-buffer")return (P)6400;
                Active.OrderAccess=true;
                Active.OrderStarted=false;
                return (P)6401;
            }
            if(entity==(P)11 && method==receiver)
            {
                int type=(int)component-1000;
                string issue=Active.CombatFault;
                if(type==87)
                {
                    if(receiver==(P)2)return (P)(Active.BirthFault=="missing"?6400:6401);
                    if(receiver==(P)81)return (P)2961;
                }
                if(type==86 && receiver==(P)2 && Active.BirthFault=="side")return (P)6400;
                if(type==198 && receiver==(P)2)
                {
                    if(Active.LiveBars) {Active.LinkedRead=true;Active.ReadingRetirement=true;}
                    return (P)(Active.LiveBars || Active.BirthFault=="linked" ||
                        Active.DetachedToken!=0 && Active.BirthFault=="regroup"?6401:6400);
                }
                if(type==108 && receiver==(P)2 && !Active.Host && Active.TrainedCrew && Active.Subject==420)return (P)6401;
                if(type==108 && (Active.OpeningCrew && Active.Subject==42 || Active.TrainedCrew && Active.Subject==420))
                {
                    if(!Active.Host || receiver!=(P)2 || Active.CrewAccess)throw new Exception("invalid disband lookup");
                    Active.CrewAccess=true;
                    Active.CrewStarted=false;
                    return (P)6401;
                }
                if(type>=380 && type<=387)
                {
                    if(!Active.Host)throw new Exception("guest read simulation");
                    bool present=Active.Subject==42 && Active.ReadVisuals;
                    if(receiver==(P)2)return (P)(present?6401:6400);
                    if(receiver==(P)81 && present && type!=385 && type!=386)return (P)type;
                    throw new Exception("invalid visual read");
                }
                if(type==197)
                {
                    bool present=Active.Subject==71 && Active.UnitFogIssue!="missing" && Active.UnitFogIssue!="absent";
                    if(receiver==(P)2)return (P)(present?6401:6400);
                    if(receiver==(P)81 && present)return (P)197;
                    throw new Exception("foreign visibility read");
                }
                if(type==137)
                {
                    if(receiver==(P)2)return (P)(Active.LiveBars && Active.BarFault!="absent"?6401:6400);
                    Active.LiveBar=true;
                    return (P)137;
                }
                if(type>=110 && type<=118)
                {
                    bool skill=Active.HasSkills && Active.Subject==42 &&
                        (type==118 || (Active.AvailableSkills&(1<<(type-110)))!=0);
                    if(receiver==(P)2)return (P)(skill?6401:6400);
                    if(receiver==(P)81 && skill && Active.Host)return (P)type;
                    throw new Exception("unauthorized skill read");
                }
                if(receiver==(P)2)
                {
                    bool present=type==109?Active.HealerId==Active.Subject:
                        type==98?Active.DeadAlly && Active.Subject==42:
                        type==102 || type==104?true:
                        type==105?Active.DisbandFault=="summoned" || Active.SummonMarker && Active.Subject==420:type==106?Active.DisbandFault=="exploded":
                        type==107?Active.Seat>=0 && Active.Subject==42:type==108?Active.DisbandFault=="crew":
                        type==96?!Active.NoFilter:type==89?issue!="not-unit":type==91?issue=="prefab":type==85?issue=="parent":
                        type==86?Active.Subject==71 && issue!="friendly":type==12?issue!="missing-hp" && Active.HealthFault!="missing":type==13;
                    return (P)(present?6401:6400);
                }
                if(receiver==(P)81 && (type==96 || type==102 || type==107) && Active.Host)return (P)type;
                if(receiver!=(P)81 || (type!=13 && (type!=12 || !Active.Host &&
                    (!Active.TransformReady || !Active.Replica.IsolatedAtBoundary || Active.LocalSteps!=0))))
                    throw new Exception("unsafe combat copy");
                if(type==12 && issue=="changed")++Active.Version;
                return (P)(type==12 && issue=="wrong-copy"?13:type);
            }
            if(entity==(P)704 && method==(P)2 && receiver==method && component==(P)1119)
                return (P)(Active.Drop!=null && Active.CommandTargetToken==Active.DropToken &&
                    Active.CommandFault!="not-pickable"?6401:6400);
            if(entity==(P)703 && method==receiver)return Active.CommandComponent(receiver,(int)component-1000);
            if(method!=receiver || (entity!=(P)701 && entity!=(P)702 && entity!=(P)893) ||
                Active.CurrentBoundary!=RootBoundary.Simulation || !Active.Frozen ||
                (!Active.Paused && !(Active.Host && SessionCapture.Open==1)) ||
                (!Active.Host && !Active.Replica.IsolatedAtBoundary && !Active.Replica.ApplyingBaseline))
                throw new Exception("component read outside frozen boundary");
            int k=(int)component-1000;
            string fault=Active.OpeningFault;
            if(receiver==(P)2)
            {
                bool unit=entity==(P)701;
                if(k==98)return (P)(Active.CrewFault=="marked"?6401:6400);
                if(k==108)
                {
                    if(!unit || !Active.Paused || Active.CrewAccess)throw new Exception("invalid crew access");
                    if(!Active.OpeningCrew || Active.CrewFault=="missing")return (P)6400;
                    Active.CrewAccess=true;
                    Active.CrewStarted=false;
                    return (P)6401;
                }
                if(k==139)
                {
                    if(!unit || !Active.Paused || !Active.Frozen || Active.OrderAccess)
                        throw new Exception("unexpected command buffer lookup");
                    if(!Active.OpeningOrders && Active.OrderFault!="extra" || Active.OrderFault=="missing")return (P)6400;
                    Active.OrderAccess=true;
                    Active.OrderStarted=false;
                    return (P)6401;
                }
                bool present=k==85?fault=="parent":k==86?fault=="enemy":
                    k==89?unit && fault!="kind":k==90?!unit:k==91?fault=="template":
                    k==137?unit:k==94?Active.VisualFault=="disabled":k!=12 || fault!="component";
                return (P)(present?6401:6400);
            }
            if(receiver!=(P)81 || (k!=87 && k!=13 && k!=12 && k!=83 && k!=137))
                throw new Exception("unexpected component overload");
            bool building=entity==(P)702 || entity==(P)893;
            Active.Subject=entity==(P)893?58UL:building?57UL:42UL;
            if(k==137)Active.LiveBar=false;
            if(building && k==87)Active.ReadFrozenBuilding(Active.Subject,Active.BuildingToken(Active.Subject,0));
            if(k==12 && fault=="version")Active.Version++;
            if(k==12 && fault=="wrong-box")return (P)13;
            return (P)k;
        }

        static P CrewBuffer(string name)
        {
            var d=Active;
            if((!d.Host && (!d.Paused || !d.Frozen)) || d.CurrentBoundary!=RootBoundary.Simulation ||
                !d.Host && (!d.Replica.IsolatedAtBoundary || d.LocalSteps!=0))throw new Exception("unguarded crew");
            if(name=="get_IsCreated")return (P)1;
            if(name=="get_Length")
            {
                if(d.CrewStarted)d.CrewAccess=false;else d.CrewStarted=true;
                return (P)(d.CrewFault=="double"?2:d.CrewFault=="overflow"?8:1);
            }
            if(name!="get_Item")throw new Exception("mutable crew");
            if(d.CrewFault=="version")++d.Version;
            return (P)108;
        }

        static unsafe P OrderBuffer(string name,P[] args)
        {
            var d=Active;
            if(d.JobOpen)return d.EnqueueTarget?AttackBuffer(name,args):MoveBuffer(name,args);
            if(!d.OrderAccess || !d.Paused || !d.Frozen || d.CurrentBoundary!=RootBoundary.Simulation ||
                !d.Host && (!d.Replica.IsolatedAtBoundary || d.LocalSteps!=0))throw new Exception("unguarded queue");
            if(name=="get_IsCreated")return (P)1;
            if(name=="get_Length")
            {
                if(d.OrderStarted)d.OrderAccess=false;else d.OrderStarted=true;
                return (P)(d.OrderFault=="short"?1:d.OrderFault=="overflow"?129:2);
            }
            if(name!="get_Item")throw new Exception("mutable opening queue");
            int i=*(int*)args[0];
            if(i<0 || i>1)throw new Exception("queue overrun");
            d.OrderIndex=d.OrderFault=="reverse"?1-i:i;
            if(d.OrderFault=="world")++d.Version;
            return (P)139;
        }

        internal static P OrderValue(int v,string name)
        {
            var d=Active;
            if(d.JobOpen)return d.EnqueueTarget?AttackValue(v,name):MoveValue(v,name);
            bool first=d.OrderIndex==0;
            string issue=d.OrderFault;
            if(v==139)
            {
                switch(name)
                {
                    case "entity":return (P)920;
                    case "groupId":return Number(first?11:issue=="group"?13:12);
                    case "commandType":return (P)921;
                    case "sourceSkill":return (P)922;
                    case "point":return (P)923;
                    case "direction":return (P)924;
                }
            }
            if(v==920 && name=="m_RawData")
            {
                ulong token=first?0:d.BuildingToken(57,0);
                if(!first && (issue=="target" || issue=="late" && d.OrderReads==2))token+=1UL<<32;
                return (P)(long)token;
            }
            if(v==921 && name=="value__")return Number(first?3:issue=="kind"?2:0);
            if(v==922 && name=="value__")return Number(first?0:issue=="skill"?4:2);
            if((v==923 || v==924) && (name=="x" || name=="y"))
            {
                bool x=name=="x";
                scalar=v==923?(first?(x?7f:-3f):(x?17f:issue=="point"?21f:22f)):
                    first?(x?.6f:issue=="direction"?.8f:-.8f):0f;
                return (P)17;
            }
            throw new Exception("unexpected frozen command field");
        }

        internal static P ActorField(int v,string name)
        {
            if(v==701 && name=="m_RawData" && Active.OpeningCrew && Active.Friendly==0)return (P)9;
            if(v==701 && name=="m_RawData")return (P)(long)(Active.Friendly+(Active.OpeningFault=="raw"?1UL:0UL));
            if(v==893 && name=="m_RawData")return (P)(Active.Host?1058:2058);
            if(v==702 && name=="m_RawData")return (P)(Active.Host?1057:2057);
            if(v==87 && name=="value")
                return Number(Active.OpeningFault=="prefab"?809:Active.Subject==57 || Active.Subject==58?Active.Buildings[Active.Subject].ObjectId:17);
            if(v==83 && name=="value")return (P)84;
            if(v==84 && name=="value__")return (P)88;
            if(Active.Subject==57 || Active.Subject==58)
            {
                var b=Active.Buildings[Active.Subject].State;
                if(v==12 && name=="currentHealth")scalar=b.Health;
                else if(v==14 && name=="x")scalar=b.X;
                else if(v==14 && name=="y")scalar=Active.VisualFault=="height"?3:2;
                else if(v==14 && name=="z")scalar=b.Z;
                else throw new Exception("bad building field");
                return (P)17;
            }
            throw new Exception("unknown actor field");
        }

        internal static byte ComponentByte(P v)
        {
            if((int)v>=951 && (int)v<=954)return (byte)(70+(int)v-951);
            if(v==(P)755)return (byte)(Active.SeatFault=="size"?1:2);
            if(v==(P)625)return (byte)EnumByte("Utility.EnumsStorage.SpellType",Active.SpellSelection);
            if(v==(P)623)return (byte)marketResource;
            if(v==(P)101 && Active.Host)return (byte)(7+(Active.Subject==42?Active.Primary:Active.Secondary));
            if(v==(P)88 && Active.ReadingBuilding!=0)
                return Active.SiteFault=="orientation"?(byte)0:Active.Buildings[Active.ReadingBuilding].Orientation;
            if(v==(P)88 && (Active.SiteCreating || Active.RemovingSite!=0))return Active.SiteFacing;
            if(v==(P)88 && Active.Dispatching && Active.PreviewFacing!=0)return Active.PreviewFacing;
            if(v!=(P)88 || Active.Subject!=57 && Active.Subject!=58)throw new Exception("orientation");
            return Active.Buildings[Active.Subject].Orientation;
        }
    }
}

static partial class TestCoopSession
{
    static void IndexFailures()
    {
        int pins=Native.Pins;
        var d=new Driver(true,true){Friendly=(1UL<<44)+9};
        using(d.WorldBinding)
        {
            var facts=TestSessionMap.Facts(true);
            NativeOpening.Index index;
            using(var source=new NativeOpening(d.WorldBinding,()=>{}))
            {
                source.Add(42,(P)701);
                source.Add(57,(P)702);
                source.Seal(facts,d.Version);
                index=new NativeOpening.Index(source,facts);
            }
            using(index)
            {
                ++d.Version;
                IOpeningActors actors=index;
                Check(actors.Generation==d.WorldSequence && actors.UnitToken(42)==d.Friendly &&
                    actors.MatchesUnit(42,d.Friendly,17,false) && !actors.MatchesUnit(42,d.Friendly,17,true) &&
                    !actors.MatchesUnit(42,d.Friendly,18,false) && !actors.MatchesUnit(42,9,17,false) &&
                    actors.UnitToken(57)==0 && actors.BuildingToken(42,0)==0 && actors.BuildingToken(57,330)==1057 &&
                    actors.BuildingToken(57,1)==0 && actors.UnitToken(419)==0,
                    "local generations, prefabs and faction remain distinct after opening release");
                using(var copy=index.Find(42,d.Friendly,"units"))
                    Check(Native.ReadUInt64(Native.Field(copy.Value,"m_RawData"))==d.Friendly &&
                        index.Find(419,123,"units")==null,"original local actor survives opening release and subsequent world revisions");
                Action<Action> reject=action=>{
                    try{action();throw new Exception("unverified opening lookup");}
                    catch(InvalidOperationException ex){Check(ex.Message=="Opening index mismatch","no fallback for stale or mismatched initial actor");}
                };
                d.AddOpeningBuilding();
                int before=d.IndexReads;
                using(var foreign=new NativeWorldBinding())
                    reject(()=>index.CheckReplica(foreign,facts));
                Check(d.IndexReads==before,"a second binding to the same Unity world cannot claim this map");
                reject(()=>index.CheckReplica(d.WorldBinding,TestSessionMap.Facts(false)));
                reject(()=>index.CheckReplica(d.WorldBinding,TestSessionMap.Facts(true,false,false,true)));
                var original=d.IndexItems[0];
                d.IndexItems[0]=d.IndexItems[1];
                reject(()=>index.CheckReplica(d.WorldBinding,facts));
                d.IndexItems[0]=original;
                index.CheckReplica(d.WorldBinding,facts);
                reject(()=>index.Find(42,9,"units"));
                reject(()=>index.Find(57,1057,"farms"));
                reject(()=>index.Find(42,d.Friendly,"buildings"));
                d.Pointer=(P)90;
                reject(()=>index.Find(42,d.Friendly,"units"));
                index.Dispose();
                reject(()=>index.Find(419,123,"units"));
                reject(()=>actors.UnitToken(42));
                reject(()=>actors.BuildingToken(57,0));
            }
        }
        Check(Native.Pins==pins && d.IndexItems==null && d.IndexReads==7,"index and original boxes released exactly once");
    }

    internal sealed partial class Driver
    {
        internal int BindingReads;
        internal string OpeningFault,IndexFault,VisualFault;
        internal int BarReads;
        internal ulong[] SiteItems;
        internal ulong SiteReadback,SiteBoxToken;
        internal int SiteIndexReads,SiteReuses;
        internal ulong[] SpawnItems;
        internal int SpawnReads;
        internal P[] IndexItems;
        internal bool OpeningCrew,CrewAccess,CrewStarted,CrewInspection,ReportDriver;
        internal int CrewReads;
        internal string CrewFault;
        internal bool CombatLoss,PassengerGone,TrainedCrew;
        internal int CrewBoxes;
        internal bool OrderAccess,OrderStarted;
        internal int OrderReads,OrderIndex;
        internal string OrderFault;
        internal int IndexCopies,IndexReads;
        internal int MapReads,PageAllocations,PageCells,PagePins;
        internal void LoadActors(DnoCoop.Il2Cpp.ReplicaLifecycle c)
        {
            ulong seq=World.SequenceNumber;
            c.BeforeLoadPickableResources(seq,()=>{});
            c.AfterLoadNavigations(seq,(P)700,()=>{});
            c.AfterPrepareSystems(seq);
            c.AfterWorldLoadingFinished(seq,()=>{
                ++World.Starts;
                if(ClockFault=="reset-on-start" || ClockFault=="reset-write" || ClockFault=="reset-time")
                {
                    NextSpeed=SavedSpeed=953;
                    NextLast=SavedLast=953;
                    Paused=false;
                    if(ClockFault=="reset-write")ClockFault="ignored";
                    if(ClockFault=="reset-time")SkillTime+=1;
                }
            });
        }
    }
}
