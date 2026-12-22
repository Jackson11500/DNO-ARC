using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Text.Json;
using DnoCoop.Il2Cpp;
using DnoCoop.Core;

// Replace Unity operations only. NativeWorldDriver, the coordinator, map
// staging, replica lifecycle and all network packets use production code.
namespace DnoCoop.Il2Cpp
{
    internal static partial class Native
    {
        internal static TestCoopSession.Driver Active;
        internal static int Pins,ComponentPins;
        static bool ComponentBox(IntPtr p)
        {
            long id=(long)p-1000;
            return id>=380 && id<=387 || id==198 || id==197 || id==176 || id==175 || id==143 || id==144 || id==166 || id==167 || (id>0 && id<=119) || (id>=122 && id<=141) || (id>=200 && id<200+NativeInput.Markers.Length);
        }
        internal sealed class Ref : IDisposable
        {
            internal IntPtr Value;
            readonly bool component;
            readonly TestCoopSession.Driver indexOwner;
            internal Ref(IntPtr p)
            {
                if(p==IntPtr.Zero)throw new Exception("null pin");
                Value=p;
                if(p==(IntPtr)SessionCapture.Collected)++SessionCapture.Open;
                if(p==(IntPtr)850)indexOwner=Active;
                ++Pins;
                // Synthetic read-only ComponentType boxes are the only
                // descriptors cached by the live command and battle readers.
                component=ComponentBox(p);
                if(component)++ComponentPins;
            }
            public void Dispose()
            {
                if(Value==IntPtr.Zero)throw new Exception("double release");
                if(Value==(IntPtr)SessionCapture.Collected)--SessionCapture.Open;
                if(indexOwner!=null)indexOwner.IndexItems=null;
                // A rejected queue item exits before the second length
                // check. The borrowed buffer still closes with its box.
                if(Value==(IntPtr)993 && Active.DirectJob)
                    Active.JobOpen=Active.DirectJob=false;
                if(Value==(IntPtr)740 && Active.JobOpen)Active.OrderAccess=false;
                if(Value==(IntPtr)11)Active.DetachedToken=0;
                if(Value==(IntPtr)3200)Active.RemovingSite=0;
                if(Value==(IntPtr)708){Active.ReadingBuilding=0;Active.SiteBoxToken=0;}
                if(Value==(IntPtr)707)Active.RayRead=false;
                Value=IntPtr.Zero;
                --Pins;
                if(component)--ComponentPins;
            }
        }
        internal static IntPtr Class(string type)
        {
            int di=Array.IndexOf(DestNames,type);
            if(di>=0)return (IntPtr)(2800+di);
            if(type=="Utility.EnumsStorage.SpellType")return (IntPtr)624;
            if(type=="Components.SingletonComponents.SpellsSettingSingleton")return (IntPtr)626;
            if(type=="Systems.GameStateSystems.GameStateUpdateHandler")return (IntPtr)894;
            if(type==FogType)return (IntPtr)690;
            if(type=="UnityEngine.ComputeBuffer")return (IntPtr)691;
            if(type=="Systems.FightSystems.UnitCommandSystem")return (IntPtr)991;
            if(type=="Systems.FightSystems.UnitCommandSystem/Context")return (IntPtr)992;
            if(type=="Systems.FightSystems.UnitCommandSystem/EnqueueCommand")return (IntPtr)990;
            if(type==LayoutData+"/GetGroupIdJob")return (IntPtr)189;
            if(type=="Systems.GameStateSystems.RayState")return (IntPtr)191;
            if(type==LayoutComponent)return (IntPtr)176;
            if(type==LayoutData)return (IntPtr)177;
            if(type=="Unity.Mathematics.int2")return (IntPtr)178;
            if(type=="Unity.Entities.WorldTime")return (IntPtr)144;
            if(type=="Unity.Core.TimeData")return (IntPtr)145;
            if(type=="Unity.Entities.EntityCommandBuffer")return (IntPtr)146;
            if(type=="Unity.Jobs.JobHandle")return (IntPtr)680;
            if(type=="Components.RawComponents.GhostCitizen")return (IntPtr)141;
            if(type=="Components.SingletonComponents.GameRunningSingleton")return (IntPtr)175;
            if(type=="Components.RawComponents.LoadSceneData")return (IntPtr)166;
            if(type=="Components.RawComponents.UnloadSceneData")return (IntPtr)167;
            if(type=="UnityEngine.SceneManagement.SceneManager")return (IntPtr)2950;
            if(type=="UnityEngine.SceneManagement.SceneHandle")return (IntPtr)2951;
            if(type=="UnityEngine.EntityId")return (IntPtr)2952;
            if(type=="UnityEngine.SceneManagement.Scene")return (IntPtr)171;
            if(type=="Systems.SceneLoadingSystem")return (IntPtr)958;
            if(type=="Systems.InputSystems.PlayerInputSystem")return (IntPtr)971;
            if(type=="Systems.ObjectSelectionSystem")return (IntPtr)973;
            if(type=="Systems.GameStateSystems.UIInputHandler")return (IntPtr)972;
            if(type=="Systems.GameStateSystems.UIUpdateHandler")return (IntPtr)396;
            if(type==PlacementSystem)return (IntPtr)392;
            if(type==PlacementSystem+"/ConstructionModeType")return (IntPtr)393;
            if(type=="Systems.GameWorldUnloaderSystem")return (IntPtr)977;
            if(type=="Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper")return (IntPtr)160;
            if(type=="ScriptableObjectDefinitions.MissionConfiguration")return (IntPtr)161;
            if(type=="ScriptableObjectDefinitions.ConfigOverrides.EndlessOverride")return (IntPtr)162;
            if(type=="ScriptableObjectDefinitions.ConfigOverrides.EndlessOverrideSaveData")return (IntPtr)163;
            if(type=="Systems.SaveLoadSystem")return (IntPtr)SessionCapture.SystemId;
            if(type=="Components.RawComponents.EntityMappingRef")return (IntPtr)SessionCapture.Mapping;
            if(type=="Systems.GameWorldLoaderSystem")return (IntPtr)956;
            if(type=="Unity.Entities.WorldUnmanagedImpl")return (IntPtr)2900;
            if(type=="Unity.Entities.SystemBase")return (IntPtr)957;
            if(type==ClockType)return (IntPtr)140;
            if(type==SpeedType)return (IntPtr)142;
            if(type=="System.Object")return (IntPtr)897;
            if(type=="Unity.Entities.World")return (IntPtr)1;
            if(type=="Unity.Entities.EntityManager")return (IntPtr)2;
            if(type=="Utility.SaveContainer")return (IntPtr)3;
            if(type=="Unity.Collections.FixedString64Bytes")return (IntPtr)96;
            if(type=="Unity.Entities.Entity")return (IntPtr)11;
            if(type=="Components.TowerPlaceReference")return (IntPtr)132;
            if(type=="Components.PlaceTowerReference")return (IntPtr)133;
            if(type=="Components.PlaceElementsMetadata")return (IntPtr)134;
            if(type=="Components.PlaceElement")return (IntPtr)135;
            if(type=="Utility.EnumsStorage.UnitTowerSize")return (IntPtr)136;
            if(type=="Components.RawComponents.FightComponents.UnitQueueCommand")return (IntPtr)139;
            if(type=="Components.WallMergeGroup")return (IntPtr)131;
            int visual=Array.IndexOf(VisualNames,type);
            if(visual>=0)return (IntPtr)(380+visual);
            if(type=="Components.RawComponents.HideUnitInFog")return (IntPtr)197;
            if(type=="Components.HealthBarReference")return (IntPtr)137;
            if(type=="Components.BarFillPercent")return (IntPtr)138;
            if(type=="Components.Health")return (IntPtr)12;
            if(type=="Components.RawComponents.InAttackPoint")return (IntPtr)65;
            if(type=="Unity.Transforms.LocalTransform")return (IntPtr)13;
            if(type=="Unity.Mathematics.float3")return (IntPtr)14;
            if(type=="Unity.Mathematics.quaternion")return (IntPtr)15;
            if(type=="Unity.Mathematics.float4")return (IntPtr)16;
            if(type=="System.Single")return (IntPtr)17;
            if(type=="Unity.Entities.EntityManager/EntityManagerDebug")return (IntPtr)81;
            if(type=="Unity.Entities.ComponentType")return (IntPtr)82;
            if(type=="Components.RawComponents.Orientation")return (IntPtr)83;
            if(type=="Utility.EnumsStorage.OrientationType")return (IntPtr)84;
            if(type=="Unity.Transforms.Parent")return (IntPtr)85;
            if(type=="Components.Enemy")return (IntPtr)86;
            if(type==PrefabRegistry)return (IntPtr)143;
            if(type=="Door407.DOTS.Core.Runtime.Components.ObjectId")return (IntPtr)87;
            if(type=="System.Byte")return (IntPtr)88;
            if(type=="Components.Unit")return (IntPtr)89;
            if(type=="Components.BuildingBase")return (IntPtr)90;
            if(type=="Unity.Entities.LinkedEntityGroup")return (IntPtr)198;
            if(type=="Unity.Entities.Prefab")return (IntPtr)91;
            if(type=="Systems.GameStateSystems.CommonState")return (IntPtr)601;
            if(type=="Systems.InputSystems.PlayerInputState")return (IntPtr)602;
            if(type=="UnityEngine.Vector3")return (IntPtr)603;
            if(type=="DNO.Input.PlayerDevices")return (IntPtr)604;
            if(type=="Components.Skills.Healer")return (IntPtr)109;
            if(type=="Components.RawComponents.InUpgrade")return (IntPtr)127;
            if(type=="Components.RawComponents.OverrideNextLevel")return (IntPtr)128;
            if(type=="Components.FarmField")return (IntPtr)129;
            if(type=="Components.Farm")return (IntPtr)130;
            if(type=="Components.GateState")return (IntPtr)123;
            if(type=="Components.RawComponents.OpenCloseGateProcess")return (IntPtr)124;
            if(type=="Components.RawComponents.InRepair")return (IntPtr)125;
            if(type=="Components.RawComponents.AutoRepair")return (IntPtr)126;
            if(type=="Components.RawComponents.DeathRay")return (IntPtr)122;
            if(type=="Components.PickableResource")return (IntPtr)119;
            if(type=="Utility.EnumsStorage.UnitQueueCommandType")return (IntPtr)800;
            if(type==NativeBattle.SkillType)return (IntPtr)120;
            if(type=="Utility.EnumsStorage.UnitSkillAddType")return (IntPtr)121;
            int slot=Array.IndexOf(NativeBattle.SkillComponents,type);
            if(slot>=0)return (IntPtr)(110+slot);
            if(type=="Systems.GameStateSystems.UIState")return (IntPtr)620;
            if(type=="Components.Structs.MarketDeal")return (IntPtr)621;
            if(type=="Utility.EnumsStorage.ResourceType")return (IntPtr)622;
            if(type=="Unity.Entities.EntityQuery")return (IntPtr)650;
            if(type=="Components.RawComponents.Selected")return (IntPtr)651;
            return TownClass(type);
        }
        internal static IntPtr ExactMethod(IntPtr type,string name,bool isStatic,string result,params string[] args)
        {
            if(type==(IntPtr)SessionCapture.SystemId && name=="BuildMapping")++Active.CaptureChecks;
            if(type==(IntPtr)SessionCapture.Map && name=="get_Item")return (IntPtr)SessionCapture.Mapping;
            if(type==(IntPtr)956)
            {
                int i=Array.IndexOf(new[]{"LoadPickableResources","LoadNavigations","PrepareSystems","WorldLoadingFinished","RunGame"},name);
                if(i>=0)return (IntPtr)(2901+i);
            }
            if(name=="GetComponentOrderVersion")
            {
                if(type!=(IntPtr)2 || isStatic || result!="System.Int32" || args.Length!=1 ||
                    args[0]!="Unity.Entities.ComponentType")throw new Exception("wrong marker overload");
                return (IntPtr)1176;
            }
            if(name=="GetComponentCount" || name=="DestroyEntity")
            {
                if(type!=(IntPtr)2 || isStatic || result!=(name=="DestroyEntity"?"System.Void":"System.Int32") ||
                    args.Length!=1 || args[0]!="Unity.Entities.Entity")
                    throw new Exception("wrong event operation overload");
                if(Active.CommandFault=="overload")throw new InvalidOperationException("unavailable operation");
                return name=="DestroyEntity"?(IntPtr)970:(IntPtr)971;
            }
            return type;
        }
        internal static IntPtr LoadInvoke(IntPtr method,IntPtr manager,IntPtr entity)
        {
            var d=Active;
            if(d.Host && method==(IntPtr)1176 && entity==(IntPtr)1089 && manager==(IntPtr)2 &&
                d.CurrentBoundary==RootBoundary.Simulation)
            {
                ++d.OrderReadsUnits;
                return Number(d.UnitRevision);
            }
            if(!d.Host && d.CurrentBoundary==RootBoundary.Simulation && manager==(IntPtr)2 && d.LocalSteps==0)
            {
                if(method==(IntPtr)970 && entity==(IntPtr)11)
                {
                    if(!d.Replica.IsolatedAtBoundary || !d.Replica.FrozenAndBound || d.DetachedToken==0 ||
                        d.UnitGeneration(d.Subject)!=0 || d.VisualDestroyed || !d.DetachOnly ||
                        d.BirthFault=="regroup" || d.BirthFault=="linked" || d.LinkedRead ||
                        d.LiveBars && (d.LinkedReads<3 || d.BirthFault=="relinked"))
                        throw new Exception("unsafe infantry removal");
                    ++d.VisualDeletes;
                    ++d.Version;
                    d.VisualDestroyed=d.BirthFault!="survives";
                    d.BarDestroyed=d.VisualDestroyed && d.LiveBars && d.BirthFault!="orphan";
                    return IntPtr.Zero;
                }
                if(method==(IntPtr)970 && entity==(IntPtr)3200)
                {
                    if(!d.Replica.IsolatedAtBoundary || !d.Replica.FrozenAndBound || d.RemovingSite==0 ||
                        d.BuildingToken(d.RemovingSite,0)!=0 || d.SiteDestroyed || d.SiteFault=="linked")
                        throw new Exception("unsafe building removal");
                    ++d.SiteDeletes;
                    ++d.Version;
                    d.SiteDestroyed=d.SiteFault!="survives";
                    return IntPtr.Zero;
                }
                if(method==(IntPtr)1176 && entity==(IntPtr)1175)return Number(d.MarkerOrder);
                if(method==(IntPtr)971 && entity==(IntPtr)965)return Number(d.LoaderFault=="marker-components"?2:1);
            }
            if(manager!=(IntPtr)2 || entity!=(IntPtr)703 || d.CommandRetired || d.InArray || d.InQuery ||
                !d.Confirming || !d.ConfirmationWindow)
                throw new Exception("event outside exclusive dispatch");
            if(method==(IntPtr)971)return (IntPtr)d.EventCount();
            if(method!=(IntPtr)970)throw new Exception("wrong event operation");
            ++d.RetireCalls;
            ++d.Version;
            d.CommandRetired=d.CommandFault!="ignored";
            return IntPtr.Zero;
        }
        internal static IntPtr ExactObject(IntPtr value,IntPtr type)
        {
            if(type==(IntPtr)3 && (value==(IntPtr)SessionCapture.Built || value==(IntPtr)SessionCapture.Collected))return value;
            if(type==(IntPtr)2800 && value==(IntPtr)2806 ||
                type==(IntPtr)63 && (value==(IntPtr)2807 || value==(IntPtr)2811 || value==(IntPtr)2812) ||
                type==(IntPtr)680 && (value==(IntPtr)2809 || value==(IntPtr)2810))return value;
            if(type==(IntPtr)691 && value==(IntPtr)692 || type==(IntPtr)681 && value==(IntPtr)685 ||
                type==(IntPtr)682 && value==(IntPtr)686)return value;
            if(type==(IntPtr)11 && (int)value>=940 && (int)value<=942)return value;
            if(type==(IntPtr)11 && (value==(IntPtr)932 || value==(IntPtr)965))return value;
            if(type==(IntPtr)142 && (int)value>=951 && (int)value<=954)return value;
            if(type==(IntPtr)11 && (value==(IntPtr)981 || value==(IntPtr)982))return value;
            if(type==(IntPtr)11 && value==(IntPtr)920 || type==(IntPtr)800 && value==(IntPtr)921 ||
                type==(IntPtr)120 && value==(IntPtr)922 || type==(IntPtr)63 && (value==(IntPtr)923 || value==(IntPtr)924))return value;
            if(type==(IntPtr)601 && (int)value>=910 && (int)value<=913)return value;
            if(type==(IntPtr)11 && (int)value>=2100 && (int)value<2200 && Active.SelectedForJob!=null)return value;
            if(type==(IntPtr)11 && value==(IntPtr)180 || type==(IntPtr)87 && value==(IntPtr)185)return value;
            if(type==(IntPtr)191 && (int)value>=192 && (int)value<=194)return value;
            if(type==(IntPtr)11 && value==(IntPtr)169)return value;
            if(type==(IntPtr)2951 && (int)value>=2953 && (int)value<=2954 ||
                type==(IntPtr)2952 && (int)value>=2955 && (int)value<=2956)return value;
            if(type==(IntPtr)171 && (int)value>=172 && (int)value<=174)return value;
            if(type==(IntPtr)160 && value==(IntPtr)165)return value;
            if(type==(IntPtr)146 && (value==(IntPtr)995 || value==(IntPtr)996))return value;
            if(type==(IntPtr)11 && value==(IntPtr)997)return value;
            if(type==(IntPtr)680 && (value==(IntPtr)993 || value==(IntPtr)994))return value;
            if(type==(IntPtr)650 && value==(IntPtr)895)return value;
            if(type==(IntPtr)11 && value==(IntPtr)394 || type==(IntPtr)87 && value==(IntPtr)395)return value;
            if(type==(IntPtr)51 && value==(IntPtr)52)return value;
            if(type==(IntPtr)880 && (int)value>=881 && (int)value<=883)return value;
            if(type==(IntPtr)11 && (int)value>=861 && (int)value<=867)return value;
            if(type==(IntPtr)11 && (int)value>=3101 && (int)value<=3103)return value;
            if(type==(IntPtr)11 && (value==(IntPtr)3200 || value==(IntPtr)3203))return value;
            if(type==(IntPtr)11 && (value==(IntPtr)2962 || value==(IntPtr)2965 || value==(IntPtr)2966))return value;
            if(type==(IntPtr)198 && (value==(IntPtr)2967 || value==(IntPtr)2968))return value;
            if(type==(IntPtr)11 && (value==(IntPtr)851 || value==(IntPtr)891 || value==(IntPtr)892 || value==(IntPtr)893))return value;
            if(type==(IntPtr)11 && value==(IntPtr)811 || type==(IntPtr)63 && (value==(IntPtr)812 || value==(IntPtr)813) ||
                type==(IntPtr)800 && value==(IntPtr)814 || type==(IntPtr)120 && value==(IntPtr)815)return value;
            if(type==(IntPtr)120 && value==(IntPtr)801 || type==(IntPtr)11 && value==(IntPtr)802 ||
                type==(IntPtr)63 && value==(IntPtr)803)return value;
            if(type==(IntPtr)63 && (value==(IntPtr)66 || value==(IntPtr)68))return value;
            if(type==(IntPtr)11 && (int)value>=750 && (int)value<=753 || type==(IntPtr)14 && value==(IntPtr)754)return value;
            if(type==(IntPtr)11 && ((int)value>=701 && (int)value<=717))return value;
            if(type==(IntPtr)82 && ComponentBox(value))return value;
            if(type==(IntPtr)64 && (value==(IntPtr)6401 || value==(IntPtr)6400))return value;
            if(value!=type)throw new InvalidOperationException("wrong class");
            return value;
        }
        internal static IntPtr Static(string type,string name,params IntPtr[] args)
        {
            if(type=="UnityEngine.SceneManagement.SceneManager" && name=="GetSceneByBuildIndex")
                return (IntPtr)(170+System.Runtime.InteropServices.Marshal.ReadInt32(args[0]));
            if(type=="UnityEngine.SceneManagement.SceneManager" && name=="GetActiveScene")return (IntPtr)172;
            if(type=="System.Object" && name=="Equals" && args.Length==2 && args[0]==(IntPtr)140 && args[1]==(IntPtr)140)
                return (IntPtr)(Active.Dirty && Active.SavedSpeed==Active.NextSpeed &&
                    Active.SavedLast==Active.NextLast && Active.ClockFault!="ignored"?1:0);
            if(type=="System.Object" && name=="Equals" && args.Length==2 &&
                (int)args[0]>=192 && (int)args[0]<=194 && (int)args[1]>=192 && (int)args[1]<=194)
                return (IntPtr)(args[0]==args[1]?1:0);
            if(type=="System.Object" && name=="Equals" && args.Length==2)
                return (IntPtr)(Active.CountCopies[args[0]].SequenceEqual(Active.CountCopies[args[1]])?1:0);
            if(name=="CurrentThreadIsMainThread")return (IntPtr)1;
            if(name=="get_DefaultGameObjectInjectionWorld")return Active.Pointer;
            return PingStatic(type,name,args);
        }
        internal static IntPtr Call(IntPtr value,string name,params IntPtr[] args)
        {
            if(value==Active.Pointer && name=="GetExistingSystemManaged" && args[0]==(IntPtr)SessionCapture.SystemId)
            {
                if(!Active.Host || !Active.Frozen || Active.Jobs!=2)throw new Exception("unfenced save system");
                if(Active.Save==null)Active.Save=new SessionCapture(Active);
                return args[0];
            }
            if(value==(IntPtr)SessionCapture.SystemId || value==(IntPtr)SessionCapture.Array || value==(IntPtr)961)
                return Active.Save.Call((int)value,name,args);
            if(value==(IntPtr)992 && name=="get_ChangeEcb")return (IntPtr)995;
            if(value==(IntPtr)992 && name=="get_DestroyEcb")return (IntPtr)996;
            if(value==Active.Pointer && name=="get_TimeSingleton")return (IntPtr)997;
            if(value==(IntPtr)992 && name=="get_System")return (IntPtr)(Active.JobFault=="context"?99:991);
            if(value==Active.Pointer && name=="GetExistingSystemManaged" && args[0]==(IntPtr)3960)
                return (IntPtr)396;
            if(value==(IntPtr)396)
            {
                if(name=="get_World")return Active.Pointer;
                if(name=="get_Enabled")return Active.NoHud?IntPtr.Zero:(IntPtr)1;
                if(name=="get_SystemHandle")return (IntPtr)397;
                if(name=="Update"){Active.PausedHud();return IntPtr.Zero;}
                throw new Exception("unexpected paused HUD method");
            }
            if(value==Active.Pointer && name=="GetExistingSystemManaged" && args[0]==(IntPtr)3920)
            {
                if(!Active.Dispatching || !Active.Bound)throw new Exception("retained local preview");
                return (IntPtr)(Active.PreviewIssue=="missing"?0:392);
            }
            if(value==(IntPtr)392 && name=="get_World")return Active.Pointer;
            if(value==Active.Pointer && name=="GetExistingSystemManaged" && args[0]==(IntPtr)9910)
                return (IntPtr)(Active.JobFault=="replaced"?0:991);
            if(value==(IntPtr)991)
            {
                if(name=="get_World")return Active.JobFault=="foreign"?(IntPtr)99:Active.Pointer;
                if(name=="get_Enabled")return (IntPtr)(Active.JobFault=="disabled"?0:1);
                if(name=="get_Dependency")
                {
                    if(!Active.JobOpen)Active.BeginDirectJob();
                    return (IntPtr)993;
                }
                if(name=="CreateContext")
                {
                    if(!Active.JobOpen || !Active.BeforeJob || Active.AfterJob || args.Length!=1 || args[0]!=value ||
                        Active.InQuery || Active.InArray || !Active.Host)
                        throw new Exception("unowned context factory");
                    ++Active.Contexts;
                    return (IntPtr)992;
                }
                if(name=="ProcessFormations" || name=="ScheduleParallelPrepareFormationJob")return DestinationCall(value,name,args);
                if(name=="ScheduleParallelQueueCommandJob")return Active.QueueJob(args);
                throw new Exception("unexpected native queue call");
            }
            if((value==(IntPtr)164 || value==(IntPtr)166) && name=="get_Length")return (IntPtr)2;
            if((value==(IntPtr)164 || value==(IntPtr)166) && name=="GetValueImpl")
            {
                int slot=System.Runtime.InteropServices.Marshal.ReadInt32(args[0]);
                if(value==(IntPtr)166 && Active.LoaderFault=="settings-duplicate")return Number(21);
                if(value==(IntPtr)166 && Active.LoaderFault=="reordered" ||
                    value==(IntPtr)164 && Active.LoaderFault=="wrong-order")slot=1-slot;
                return Number(slot==0?21:Active.LoaderFault=="wrong-perks"?57:56);
            }
            if(value==(IntPtr)969 && name=="get_Length")return (IntPtr)(Active.LoaderFault=="wrong-grid"?5:4);
            if(value==Active.Pointer && name=="GetExistingSystemManaged" && args[0]==(IntPtr)9770)return (IntPtr)977;
            if(value==(IntPtr)977)
            {
                if(name=="get_World")return Active.Pointer;
                if(name=="get_Enabled")return (IntPtr)(Active.World.State[14]?1:0);
                if(name=="get_SystemHandle")return (IntPtr)978;
                if(name=="Update"){Active.UpdateUnload(value);return IntPtr.Zero;}
                throw new Exception("unknown unload call");
            }
            if(value==Active.Pointer && name=="GetExistingSystemManaged" && args[0]==(IntPtr)9580)
                return (IntPtr)(Active.LoaderFault=="scene-lost" && Active.SceneUpdates>0?0:958);
            if(value==(IntPtr)958)
            {
                if(name=="get_World")return Active.LoaderFault=="scene-foreign"?(IntPtr)99:Active.Pointer;
                if(name=="get_Enabled")return (IntPtr)(Active.LoaderFault=="scene-disabled" ||
                    Active.Launch!=null && !Active.World.State[15]?0:1);
                if(name=="get_SystemHandle")return (IntPtr)170;
                if(name=="Update"){Active.UpdateScene(value);return IntPtr.Zero;}
                throw new Exception("unknown scene call");
            }
            if(value==Active.Pointer && name=="GetExistingSystemManaged" &&
                (args[0]==(IntPtr)9710 || args[0]==(IntPtr)9720 || args[0]==(IntPtr)9730))
                return (IntPtr)((int)args[0]/10);
            if((int)value>=971 && (int)value<=973)
            {
                if(name=="get_World")return Active.Pointer;
                if(name=="get_Enabled")return (IntPtr)(Active.NoRawInput && (int)value==971?0:1);
                if(name=="get_SystemHandle")return (IntPtr)((int)value+3);
                if(name=="Update"){Active.PausedUpdate((int)value);return IntPtr.Zero;}
                throw new Exception("unexpected host input call");
            }
            if(value==Active.Pointer && name=="GetExistingSystemManaged" && args[0]==(IntPtr)9560)
                return (IntPtr)(Active.LoaderFault=="missing" || Active.LoaderFault=="lost" &&
                    Active.LoaderUpdates>0 ? 0 : 956);
            if(value==(IntPtr)956)
            {
                if(name=="get_World")return Active.LoaderFault=="foreign"?(IntPtr)99:Active.Pointer;
                if(name=="get_SystemHandle")return (IntPtr)959;
                if(name=="get_Enabled")return (IntPtr)(Active.LoaderFault=="disabled" ||
                    Active.Launch!=null && !Active.World.State[9]?0:1);
                if(name=="Update"){Active.UpdateLoader(value);return IntPtr.Zero;}
                if(name=="RunGame"){Active.RunGame(value);return IntPtr.Zero;}
                throw new Exception("unknown loader call");
            }
            if(value==Active.Pointer && name=="GetExistingSystemManaged" && args[0]==(IntPtr)8940)
            {
                if(!Active.Host || Active.CurrentBoundary!=RootBoundary.Simulation)
                    throw new Exception("unsafe population query");
                return (IntPtr)(Active.PopulationFault=="swapped" && Active.PopulationQueries!=0?896:894);
            }
            if(value==(IntPtr)894 && name=="get_World")
                return Active.PopulationFault=="foreign"?(IntPtr)99:Active.Pointer;
            if(value==(IntPtr)2971)return SiteCall(name,args);
            if(value==(IntPtr)2970)return SpawnCall(name,args);
            if(value==(IntPtr)850)return IndexCall(name,args);
            if((int)value>=720 && (int)value<=740)return BufferCall((int)value,name,args);
            if((int)value>=690 && (int)value<=692)return FogObject(value,name);
            if(value==Active.Pointer && name=="GetExistingSystemManaged" && args[0]==(IntPtr)6900)return (IntPtr)690;
            if((int)value>=610 && (int)value<=612 || (int)value>=6000)return PingCall(value,name,args);
            if(value!=Active.Pointer)throw new Exception("stale generation");
            if(name=="get_SequenceNumber")return (IntPtr)(long)Active.RawSequence;
            if(name=="get_IsCreated")return (IntPtr)1;
            if(name=="get_EntityManager")return (IntPtr)2;
            throw new Exception(name);
        }
        internal static IntPtr ValueCall(IntPtr value,string name,params IntPtr[] args)
        {
            if(value==(IntPtr)653 && name=="get_ToAllocator")return (IntPtr)2;
            if(value==(IntPtr)SessionCapture.Map || value==(IntPtr)SessionCapture.Iterator || value==(IntPtr)SessionCapture.Pair)
                return Active.Save.Value((int)value,name,args);
            if(value==(IntPtr)2 && name=="CompleteAllTrackedJobs" && Active.Host && Active.ReadingBuilding!=0)
            {
                if(Active.CurrentBoundary!=RootBoundary.Simulation || Active.JobOpen)
                    throw new Exception("unsafe host site capture");
                ++Active.SiteDrains;
                return IntPtr.Zero;
            }
            if(value==(IntPtr)2 && name=="CompleteAllTrackedJobs" && Active.Host &&
                Active.OrderReadsUnits>0 && Active.UnitRevision!=Active.LastUnitScan)
            {++Active.QueryDrains;return IntPtr.Zero;}
            if(value==(IntPtr)2 && name=="Exists" && args.Length==1 && (int)args[0]>=3101 && (int)args[0]<=3103)
            {
                if(args[0]==(IntPtr)3102 && Active.NoEnemyRoot)
                {
                    ++Active.GoneChecks;
                    return IntPtr.Zero;
                }
                return (IntPtr)1;
            }
            if((int)value>=2800 && (int)value<=2810 || value==(IntPtr)995 && name=="AsParallelWriter")
                return DestinationCall(value,name,args);
            if(value==(IntPtr)2 && name=="CompleteAllTrackedJobs" && Active.JobOpen &&
                Active.DirectJob && !Active.EnqueueTarget)
            {Active.PendingDestination=false;return IntPtr.Zero;}
            if(value==(IntPtr)2 && !Active.Host && (name=="CompleteAllTrackedJobs" || name=="Instantiate"))
            {
                if(Active.CurrentBoundary!=RootBoundary.Simulation || !Active.Replica.FrozenAndBound ||
                    !Active.Replica.IsolatedAtBoundary || Active.LocalSteps!=0 || Active.RegistryOpen)
                    throw new Exception("unsafe replica instantiation");
                if(name=="CompleteAllTrackedJobs"){++Active.SpawnFences;return IntPtr.Zero;}
                if(args.Length!=1 || args[0]!=(IntPtr)982 || Active.SpawnFences!=Active.Instances+Active.SiteInstances+Active.SiteReads+Active.RemovalRequests+1)
                    throw new Exception("invalid prefab");
                if(Active.KnownBuilding(Active.CatalogKey))return Active.NewSite();
                if(Active.CatalogKey!=17 && Active.CatalogKey!=19)throw new Exception("invalid unit prefab");
                ++Active.Instances;
                ++Active.Version;
                return (IntPtr)(Active.BirthFault=="instantiate"?982:2962);
            }
            if(value==(IntPtr)2 && name=="Exists" && args.Length==1 && args[0]==(IntPtr)3200)
                return (IntPtr)(Active.SiteSerial==0 || Active.SiteDestroyed?0:1);
            if(value==(IntPtr)2 && name=="Exists" && args.Length==1 &&
                (args[0]==(IntPtr)2962 || args[0]==(IntPtr)2966))return (IntPtr)1;
            if(value==(IntPtr)2 && name=="CompleteAllTrackedJobs" && Active.SelectedForJob==null)
            {
                if(!Active.Host || Active.JobOpen)throw new Exception("invalid group allocation boundary");
                ++Active.OrderDrains;
                return IntPtr.Zero;
            }
            if((int)value>=179 && (int)value<=184 || value==(IntPtr)186 ||
                value==(IntPtr)189 || value==(IntPtr)190)return LayoutCall(value,name,args);
            if(value==(IntPtr)2 && name=="Exists" && args[0]==(IntPtr)180)return (IntPtr)1;
            if(value==(IntPtr)170 && name=="ToUlong")return (IntPtr)15;
            if(value==(IntPtr)168 && Active.SceneQuery)
            {
                if(name=="GetSingletonEntity")return (IntPtr)169;
                if(name=="CalculateEntityCount")return (IntPtr)1;
                if(name=="Dispose"){Active.SceneQuery=false;return IntPtr.Zero;}
            }
            if(value==(IntPtr)2 && name=="Exists" && args[0]==(IntPtr)965)return (IntPtr)Active.RunMarker;
            if(value==(IntPtr)2 && name=="Exists" && args[0]==(IntPtr)169)return (IntPtr)1;
            if((value==(IntPtr)2955 || value==(IntPtr)2956) && name=="IsValid")return (IntPtr)1;
            if((int)value>=172 && (int)value<=174)
            {
                if(name=="get_handle" && (int)value<=173)return (IntPtr)((int)value+2781);
                if(name=="Equals")return (IntPtr)(args[0]==value?1:0);
                if(name=="IsValid")return (IntPtr)1;
                if(name=="get_isLoaded")return (IntPtr)((value==(IntPtr)172?Active.GameScene:
                    value==(IntPtr)173?Active.HudScene:!Active.LeftLoader)?1:0);
            }
            if((int)value>=974 && (int)value<=976 && name=="ToUlong")return value;
            if(value==(IntPtr)987 || value==(IntPtr)983)return PrefabCall(value,name,args);
            if(name=="Exists" && args.Length==1 && (args[0]==(IntPtr)981 || args[0]==(IntPtr)982))
                return (IntPtr)(args[0]==(IntPtr)982 && Active.CatalogFault=="gone"?0:1);
            if(value==(IntPtr)195)
            {
                if(!Active.Host || !Active.JobOpen || !Active.BeforeJob)throw new Exception("foreign ray");
                if(name=="get_IsCreated")return (IntPtr)(Active.JobFault=="ray-uncreated"?0:1);
                if(name=="get_Value")return (IntPtr)Active.CursorRay;
                if(name=="set_Value")
                {
                    if(Active.CursorRay==194 || (int)args[0]==194)throw new Exception("clobbered newer cursor");
                    ++Active.RayWrites;
                    if(Active.JobFault!="ray-ignore" && (Active.JobFault!="ray-stuck" || args[0]!=(IntPtr)192))
                        Active.CursorRay=(int)args[0];
                    return IntPtr.Zero;
                }
                throw new Exception("unexpected native ray operation");
            }
            if(value==(IntPtr)2 && name=="CompleteAllTrackedJobs" && Active.JobOpen &&
                (Active.JobFault=="unfinished" || Active.JobFault=="ray-throw" ||
                 Active.DirectJob && Active.EnqueueTarget && Active.BeforeJob && !Active.InQuery &&
                 !Active.InArray && !Active.OrderAccess && Active.CursorRay==193))
            {
                ++Active.RayDrains;
                return IntPtr.Zero;
            }
            if(value==(IntPtr)2 && name=="CompleteAllTrackedJobs" && Active.SelectedForJob!=null)
            {
                if(Active.JobOpen || Active.InArray || Active.InQuery)throw new Exception("unsafe host job drain");
                ++Active.ProjectionDrains;
                return IntPtr.Zero;
            }
            if(value==(IntPtr)2 && name=="Exists" && args.Length==1 && (int)args[0]>=2100 &&
                (int)args[0]<2100+Active.SelectionBoxes.Count)
                return (IntPtr)(Active.JobFault=="time-retired" && Active.QueueSamples!=0?0:1);
            if(value==(IntPtr)995 || value==(IntPtr)996)
            {
                if(!Active.JobOpen || !Active.BeforeJob || Active.AfterJob)throw new Exception("unowned job buffer");
                if(name=="get_IsCreated")return (IntPtr)(value==(IntPtr)995 && Active.JobFault=="buffer"?0:1);
                if(name=="get_ShouldPlayback")return (IntPtr)(value==(IntPtr)996 && Active.JobFault=="playback"?0:1);
            }
            if(value==(IntPtr)2 && name=="Exists" && args[0]==(IntPtr)997)return (IntPtr)1;
            if(value==(IntPtr)993 || value==(IntPtr)994)
            {
                if(!Active.JobOpen)throw new Exception("unowned dependency");
                if(name=="Complete")
                {
                    if(value==(IntPtr)993)Active.BeforeJob=true;
                    else
                    {
                        if(Active.CursorRay!=193)throw new Exception("ray restored before completion");
                        Active.AfterJob=true;
                        if(Active.DirectJob && Active.EnqueueTarget && Active.JobFault!="unfinished")
                        {
                            Active.Strike=true;
                            ++Active.Applied;
                            if(Active.JobFault=="attack-hidden")Active.Hidden=true;
                        }
                        if(Active.JobFault=="ray-drift")Active.CursorRay=194;
                    }
                    return IntPtr.Zero;
                }
                if(name=="get_IsCompleted")return (IntPtr)((value==(IntPtr)993?
                    Active.BeforeJob && Active.JobFault!="busy":Active.AfterJob && Active.JobFault!="unfinished")?1:0);
                throw new Exception("unknown dependency");
            }
            if(value==(IntPtr)2 && name=="IsQueryValid" && args.Length==1 && args[0]==(IntPtr)650)
                return (IntPtr)(Active.JobOpen && Active.JobFault!="query"?1:0);
            if(value==(IntPtr)397 && name=="ToUlong")return (IntPtr)16;
            if(value==(IntPtr)978 && name=="ToUlong")return (IntPtr)14;
            if(value==(IntPtr)959 && name=="ToUlong")
                return (IntPtr)(Active.LoaderFault=="handle-swap" && Active.LoaderUpdates>0?10:9);
            if(name=="Exists" && args.Length==1 && args[0]==(IntPtr)394)
                return (IntPtr)(Active.PreviewIssue=="gone"?0:1);
            if(name=="Exists" && args.Length==1 && args[0]==(IntPtr)891)
                return (IntPtr)(Active.BarFault=="gone" || Active.DetachedToken!=0 && Active.BarDestroyed?0:1);
            if(value==(IntPtr)2 && name=="IsQueryValid" && args.Length==1 && args[0]==(IntPtr)895)
            {
                ++Active.PopulationChecks;
                return (IntPtr)(Active.PopulationFault=="invalid" ||
                    Active.PopulationFault=="stale" && Active.PopulationQueries!=0?0:1);
            }
            if(value==(IntPtr)895)
            {
                if(name!="CalculateEntityCount" || Active.PopulationChecks!=2*Active.PopulationQueries+1)
                    throw new Exception("borrowed query disposed or used without a guard");
                ++Active.PopulationQueries;
                if(Active.PopulationFault=="version")++Active.Version;
                return Number(Active.PopulationFault=="negative"?-1:Active.People);
            }
            if(value==(IntPtr)964)
            {
                if(!Active.GameQuery)throw new Exception("game marker query already released");
                if(name=="CalculateEntityCount")return Number(Active.GameFault=="missing"?0:1);
                if(name=="GetSingletonEntity")return (IntPtr)965;
                if(name=="Dispose")
                {
                    Active.GameQuery=false;
                    ++Active.GameReads;
                    if(Active.GameFault=="drift")++Active.Version;
                    return IntPtr.Zero;
                }
                throw new Exception("unknown marker query");
            }
            if(value==(IntPtr)931)return ClockQuery(name);
            if(name=="Exists" && args.Length==1 && args[0]==(IntPtr)940)return Active.CrewFault=="gone" || Active.CrewFault=="killed"?IntPtr.Zero:(IntPtr)1;
            if(value==(IntPtr)2 && name=="Exists" && args.Length==1 && args[0]==(IntPtr)932)
                return (IntPtr)(Active.ClockFault=="gone"?0:1);
            if(value==(IntPtr)868)return StockQuery(name);
            if(name=="Exists" && args.Length==1 && (int)args[0]>=861 && (int)args[0]<=866)
                return (IntPtr)(Active.StockFault=="gone"?0:1);
            if((int)value==740)return BufferValue(name,args);
            if((int)value>=680 && (int)value<=686)return FogCall(value,name,args);
            if(value==(IntPtr)102 && name=="GetData")return (IntPtr)103;
            if(value==(IntPtr)700)return Loaded(value,name,args);
            if(value==(IntPtr)650 || value==(IntPtr)652)return SelectionArray(value,name,args);
            if(name=="Exists" && args.Length==1 && (args[0]==(IntPtr)705 || args[0]==(IntPtr)706))
                return (IntPtr)(Active.SelectionIssue=="gone"?0:1);
            if(name=="CurrentAmount" && (int)value>=870 && (int)value<=875)
            {
                int i=(int)value-870;
                if(Active.Host || Active.HudTemp[0]!=Active.Stock[i]+7 || Active.HudTemp[1]!=Active.Stock[i] ||
                    Active.HudTemp[2]!=Active.Income[i] || Active.HudTemp[3]!=Active.Spent[i])
                    throw new Exception("wrong resource checkpoint");
                return Number(Active.HudTemp[1]);
            }
            if(name=="CurrentAmount")return Number(Active.Stock[(int)value-30]);
            if(value==(IntPtr)14 && name=="get_xz")return (IntPtr)18;
            if(value!=(IntPtr)2)throw new Exception("not a manager");
            if(name=="Exists" && args.Length==1 && (int)args[0]>=750 && (int)args[0]<=753)
                return (IntPtr)(Active.SeatFault=="destroyed" && args[0]==(IntPtr)750?0:1);
            if(name=="Exists" && args.Length==1 && (int)args[0]>=715 && (int)args[0]<=717)
                return (IntPtr)(Active.WallFault=="walls-buffer-gone"?0:1);
            if(name=="Exists" && args.Length==1 && (int)args[0]>=710 && (int)args[0]<=714)return (IntPtr)1;
            if(name=="Exists" && args.Length==1 && args[0]==(IntPtr)851)
                return (IntPtr)(Active.VisualFault=="gone"?0:1);
            if(name=="Exists" && args.Length==1 && args[0]==(IntPtr)709)return (IntPtr)1;
            if(name=="Exists" && args.Length==1 && args[0]==(IntPtr)708 && Active.SiteBoxToken!=0)
                return Active.Buildings.ContainsKey(Active.ReadingBuilding) ||
                    Active.SiteFault=="live" || Active.SiteFault=="delayed" || Active.SiteFault=="requested"?(IntPtr)1:IntPtr.Zero;
            if(name=="Exists" && args.Length==1 && args[0]==(IntPtr)708)
                return Active.ControlFault=="maintenance-gone"?IntPtr.Zero:(IntPtr)1;
            if(name=="Exists" && args.Length==1 && args[0]==(IntPtr)707)
                return Active.SpellFault=="ray-gone"?IntPtr.Zero:(IntPtr)1;
            if(name=="Exists" && args.Length==1 && args[0]==(IntPtr)11)
                return Active.Missing || Active.DetachedToken!=0 && Active.VisualDestroyed ? IntPtr.Zero : (IntPtr)1;
            if(name=="Exists" && args.Length==1 && args[0]==(IntPtr)703)
                return (IntPtr)(Active.CommandRetired || Active.CommandFault=="retired"?0:1);
            if(name=="Exists" && args.Length==1 && args[0]==(IntPtr)704)
                return (IntPtr)(Active.CommandFault=="retired-target"?0:1);
            if(name=="get_Debug")return (IntPtr)81;
            if(name=="Exists" && args.Length==1 && args[0]==(IntPtr)701 && Active.Friendly==0 && Active.CombatLoss)
                return (IntPtr)(Active.CrewFault=="alive" || Active.CrewFault=="marked"?1:0);
            if(name=="Exists" && args.Length==1 && (args[0]==(IntPtr)701 || args[0]==(IntPtr)702 || args[0]==(IntPtr)893))
                return (IntPtr)(Active.OpeningFault=="gone"?0:1);
            if(name=="get_World")return Active.ForeignManager ? (IntPtr)80 : Active.Pointer;
            if(name=="CompleteAllJobs")
            {
                ++Active.Jobs;
                if(Active.ChangeAtDrain)Active.Pointer=(IntPtr)90;
                if(Active.DriftAtDrain)Active.Version++;
                return IntPtr.Zero;
            }
            if(name=="get_Version")return (IntPtr)Active.Version;
            throw new Exception(name);
        }
        static float scalar;
        internal static IntPtr Unbox(IntPtr value){return value;}
        internal static IntPtr Field(IntPtr value,string name)
        {
            int v=(int)value;
            if(v==991 && name=="_formationUtility" || v>=2800 && v<=2812)return DestinationField(v,name);
            if((v==2953 || v==2954) && name=="m_Value")return (IntPtr)(v+2);
            if(v==2955 && name=="m_rawData")return (IntPtr)Active.GameSceneId;
            if(v==2956 && name=="m_rawData")return (IntPtr)Active.HudSceneId;
            if(v>=3101 && v<=3103 && name=="m_RawData")
                return (IntPtr)(long)(v==3101?Active.Friendly:v==3102?Active.EnemyToken:1700UL);
            if(v==3111 && name=="value")return Number(Active.QueryPrefab);
            if(v==3203 && name=="m_RawData")return (IntPtr)(long)Active.SiteReadback;
            if(v==708 && name=="m_RawData" && Active.SiteBoxToken!=0)return (IntPtr)(long)Active.SiteBoxToken;
            if(v==3200 && name=="m_RawData")return (IntPtr)(long)Active.SiteSerial;
            if((Active.SiteCreating || Active.RemovingSite!=0) && v==12)
            {
                if(name=="currentHealth")scalar=Active.SiteHp;
                else if(name=="underAttackTimerEnd")scalar=Active.SiteTimer;
                else throw new Exception("unexpected construction health field");
                return (IntPtr)17;
            }
            if(v==2962 && name=="m_RawData")return (IntPtr)(Active.CatalogKey==19?805:1900);
            if(v==2965 && name=="m_RawData")return (IntPtr)7100;
            if(v==2966 && name=="m_RawData")return (IntPtr)(Active.BirthFault=="shared"?(long)Active.Friendly:
                Active.BirthFault=="alias"?7100:Active.CatalogKey==19?10071:10420);
            if((v==2963 || v==2964) && name=="Bar")return (IntPtr)(v+2);
            if(v==2967 && name=="Value")return (IntPtr)(Active.ReadingRetirement?11:2962);
            if(v==2968 && name=="Value" && Active.ReadingRetirement)
                return (IntPtr)(Active.DetachedToken!=0 && Active.BirthFault=="relinked"?2965:891);
            if(v==2968 && name=="Value")return (IntPtr)(Active.BirthFault=="outside"?2965:2966);
            if(v==2969 && name=="Value"){scalar=1;return (IntPtr)17;}
            if(v==2961 && name=="value")return Number(Active.BirthFault=="wrong"?888:Active.Subject==71?19:17);
            if(v==392 && name=="_buildingObjectId")return (IntPtr)395;
            if(v==392 && name=="_constructionEntity")return (IntPtr)394;
            if(v==392 && name=="_modeType")return (IntPtr)393;
            if(v==392 && name=="_isFreeConstruction")return (IntPtr)(Active.PreviewIssue=="grant"?1:0);
            if(v==392 && name=="_hasDelayDiscardBuild")return (IntPtr)(Active.PreviewIssue=="discard"?1:0);
            if(v==393 && name=="value__")return Number(Active.PreviewIssue=="multi"?28:27);
            if(v==394 && name=="m_RawData")return (IntPtr)(Active.PreviewIssue=="alias"?(long)Active.CommandToken:394);
            if(v==395 && name=="value")return Number(Active.PreviewIssue=="recipe"?331:330);
            if(v==87 && name=="value" && Active.Dispatching && Active.PreviewFacing!=0)return Number(330);
            if(v==940 && name=="m_RawData")return (IntPtr)(Active.CrewFault=="alias"?1700:Active.Host?1031:2031);
            if(v==941 && name=="m_RawData")return (IntPtr)(Active.CrewFault=="foreign"?1031:Active.Host?1031:2031);
            if(v==942 && name=="m_RawData")return (IntPtr)(long)(Active.CrewFault=="reverse" ||
                Active.CrewFault=="late" && Active.CrewReads==2?1UL:Active.TrainedCrew?1700UL:Active.Friendly);
            if(v==108 && name=="ghost")return (IntPtr)941;
            if(v==141 && name=="rootUnit")return (IntPtr)942;
            if(v==87 && name=="value" && (Active.CrewAccess || Active.CrewInspection || Active.TrainedCrew && Active.CrewBoxes>0))
            {
                Active.CrewInspection=false;
                return Number(Active.CrewFault=="kind"?22:21);
            }
            if(v>=2100 && v<2200 && name=="m_RawData")return (IntPtr)(long)Active.SelectionBoxes[v-2100];
            if(v==176 && name=="Container")return (IntPtr)177;
            if((v==177 || v==189 && Active.GroupAttached) && name=="GroupId")return (IntPtr)190;
            if(v==177 && name=="SubGroupMap")return (IntPtr)186;
            if(v==177 && name=="FormationFactor" && Active.JobFault=="layout-replaced" && Active.Processed)
                return (IntPtr)2814;
            if(v==187 && name=="value")return Number(Active.SubgroupResult);
            if(v==177)return (IntPtr)(181+Array.IndexOf(LayoutFields,name));
            if(v==178 && name=="x")return Number(Active.LayoutWidth);
            if(v==178 && name=="y")return Number(Active.LayoutCount);
            if(v==185 && name=="value")return Number(Active.PriorityKey);
            if(v==169 && name=="m_RawData")return (IntPtr)(100+Active.Stream+(Active.QueryUnload && Active.LoaderFault!="same-event"?100:0));
            if((v==166 || v==167) && name=="sceneIndex")
                return (IntPtr)(Active.LoaderFault=="transition-foreign"?6:v==167?4:Active.Stream==1?2:3);
            if(v==166 && name=="sceneLoadMode")return (IntPtr)(Active.LoaderFault=="transition-mode"?7:1);
            if(v==997 && name=="m_RawData")return value;
            if(v==144 && name=="Time")return (IntPtr)145;
            if(v==145 && name=="DeltaTime")
            {
                ++Active.QueueSamples;
                scalar=Active.JobFault=="delta"?float.NaN:.016f;
                if(Active.JobFault=="time-change" || Active.JobFault=="time-retired")++Active.Version;
                return (IntPtr)17;
            }
            if(v==991 && name=="_selectedUnitQueue")return (IntPtr)650;
            if(v==990)
            {
                string fault=Active.EnqueueTarget?Active.CombatFault:Active.MoveFault;
                if(name=="IsEnqueue")return (IntPtr)(Active.EnqueueAppend!=(fault=="queue-mode")?6401:6400);
                if(name=="HasCommand")return (IntPtr)(fault=="queue-empty"?6400:6401);
                if(name=="CommandTarget")return (IntPtr)(Active.EnqueueTarget!=(fault=="queue-target")?802:811);
                if(name=="CommandType")return (IntPtr)(Active.EnqueueTarget?800:814);
                if(name=="SourceSkill")return (IntPtr)(Active.EnqueueTarget?801:815);
                throw new Exception("unexpected enqueue field");
            }
            if(v==143 && name=="PrefabsMap")return (IntPtr)983;
            if(v==982 && name=="m_RawData")return (IntPtr)(Active.CatalogFault=="alias"?7000:7000+Active.CatalogKey);
            if(v==984 && name=="value")
            {
                if(Active.RemovingSite!=0)return Number(Active.RemovingPrefab);
                if(Active.CatalogFault=="drift")++Active.Version;
                return Number(Active.CatalogFault=="identity"?99:Active.CatalogKey);
            }
            if(Active.Host && v==956 && name=="_currentSettings")return (IntPtr)961;
            if(Active.Host && v==956 && name=="_defaultSettings")return (IntPtr)SessionCapture.Defaults;
            if(Active.Host && (v>=SessionCapture.SystemId && v<=SessionCapture.Row || v==961 ||
                v==161 && name!="missionId"))return Active.Save.Field(v,name);
            if(v==956 && name=="_currentSettings")return (IntPtr)(Active.LoaderFault=="settings-replaced"?165:160);
            if(v==160 && name=="missionConfiguration")return (IntPtr)161;
            if(v==161 && name=="missionId")return (IntPtr)(Active.LoaderFault=="loaded-map"?-120:-119);
            if(v==160 && name=="difficultyIndex")return (IntPtr)5;
            if((v==3 || v==160) && name=="activePerks")
                return (IntPtr)(Active.TestLoader==null || v==160 && Active.LoaderFault=="settings-perks"?0:v==160?166:164);
            if(v==3 && name=="endlessOverrideSaveData")return (IntPtr)163;
            if(v==160 && name=="endlessOverride")return (IntPtr)162;
            if((v==162 || v==163) && name=="waveUnitsHealthIncrease")
                return (IntPtr)(Active.LoaderFault=="wrong-growth" || Active.LoaderFault=="settings-growth"?1:0);
            if(v==956 && name=="_loadData")return (IntPtr)968;
            if(v==968 && name=="LoadedData")return (IntPtr)3;
            if(v==3 && name=="saveVersion")return (IntPtr)14;
            if(v==3 && name=="missionIndex")return (IntPtr)(Active.LoaderFault=="wrong-map"?-112:-119);
            if(v==3 && name=="difficultyIndex")return (IntPtr)(Active.LoaderFault=="wrong-difficulty"?3:5);
            if(v==3 && name=="mapSeed")return (IntPtr)(Active.LoaderFault=="wrong-seed"?392:381);
            if(v==3 && name=="fogMapStatic")
            {
                if(Active.LoaderFault=="swap-save")Active.LoaderFault="changed-save";
                return (IntPtr)969;
            }
            if(v==977 && name=="_unloadPending")return (IntPtr)(Active.UnloadUpdates==1?1:0);
            if(v==956 && name=="_worldLoadState")return (IntPtr)(Active.LoaderFault=="run-state"?24:27);
            if(v==965 && name=="m_RawData")return (IntPtr)(Active.GameFault=="changed"?965:Active.Host?966:967);
            if(v==932 && name=="m_RawData")return (IntPtr)(Active.ClockFault=="replaced"?950:Active.Host?948:949);
            if(v>=951 && v<=954 && name=="value__")return value;
            if(v==140 && name=="timeSpeed")return (IntPtr)Active.NextSpeed;
            if(v==140 && name=="lastTimeSpeed")return (IntPtr)Active.NextLast;
            if(v==140 && name=="dirty")return (IntPtr)(Active.Dirty?6401:6400);
            if(v==140 && name=="elapsedTime")return Elapsed();
            if(v==139 || v>=920 && v<=924)return OrderValue(v,name);
            if(v>=910 && v<=913)return Number(Active.CountCopies[value][Array.IndexOf(counts,name)]);
            if(v==894 && name=="_unemployedCitizensQuery")return (IntPtr)895;
            if(v==13 && name=="Scale")
            {
                scalar=Active.TransformReady && Active.TransformFault=="scale"?1f:.25f;
                return (IntPtr)17;
            }
            if(Active.RemovingSite!=0 && (v==14 || v==16) && "xyzw".Contains(name))
            {
                int index=(v==14?0:3)+"xyzw".IndexOf(name);
                scalar=Active.SitePoses[Active.RemovingSite][index];
                if(Active.SiteFault=="moved" && index==0)++scalar;
                return (IntPtr)17;
            }
            if(Active.TransformReady && (v==14 || v==16) && "xyzw".Contains(name))
            {
                int index=(v==14?0:3)+"xyzw".IndexOf(name);
                scalar=Active.ShownPose[index];
                if(index==0 && (Active.TransformFault=="position" || Active.WaitingForPose!=0 && Active.BirthFault=="pose") ||
                    index==6 && Active.TransformFault=="rotation")++scalar;
                return (IntPtr)17;
            }
            if(v>=810 && v<=815)return MoveField(v,name);
            if(v==19 || v>=800 && v<=803)
            {
                string fault=Active.CombatFault;
                if(v==19 && name=="entity")return (IntPtr)802;
                if(v==19 && name=="groupId")return Number(fault=="attack-group"?Active.OrderGroup+1:Active.OrderGroup);
                if(v==19 && name=="commandType")return (IntPtr)800;
                if(v==19 && name=="sourceSkill")return (IntPtr)801;
                if(v==19 && name=="point")return (IntPtr)803;
                if(v==800 && name=="value__")return Number(fault=="attack-kind"?479:478);
                if(v==801 && name=="value__")return Number(fault=="attack-skill"?76:75);
                if(v==802 && name=="m_RawData")
                    return (IntPtr)(long)(Active.EnemyToken^(fault=="attack-generation"?1UL<<32:0UL));
                if(v==803 && (name=="x" || name=="y"))
                {
                    scalar=name=="x"?(fault=="attack-x"?84:83):(fault=="attack-z"?3:2);
                    return (IntPtr)17;
                }
                throw new Exception("unexpected attack value");
            }
            if(v>=881 && v<=883)return Number(Active.HudCopies[value][Array.IndexOf(hud,name)]);
            if(v>=860 && v<=867)return StockField(v,name);
            if(v>=380 && v<=384 && name=="Value")
            {
                scalar=v==380?3:v==381?.625f:v==382?1:v==383?1.25f:.75f;
                return (IntPtr)17;
            }
            if(v==387 && name=="navigationLimiter")return (IntPtr)388;
            if(v==388)
            {
                scalar=name=="speed"?2:name=="rotationSpeed"?3:name=="acceleration"?4:name=="speedRotationSlowdown"?.5f:float.NaN;
                return (IntPtr)17;
            }
            if(v==197 && name=="Value")
            {
                scalar=Active.UnitFogIssue=="range"?1.25f:Active.UnitFog;
                return (IntPtr)17;
            }
            if(v==137 && name=="Bar")return (IntPtr)(Active.LiveBar?891:851);
            if(v==891 && name=="m_RawData")
                return (IntPtr)(long)(Active.BarFault=="self"?Active.UnitGeneration(Active.Subject):
                    Active.Subject+(Active.Host?9000UL:10000UL)+(Active.BarFault=="replaced" && Active.BarWrites>0?1UL<<38:0));
            if(v==85 && name=="Value")return (IntPtr)892;
            if(v==892 && name=="m_RawData")return (IntPtr)303;
            if(v==138 && name=="Value" && Active.LiveBar)
            {
                if(Active.Host)scalar=(Active.Subject==71?Active.EnemyHp:Active.Hp)/125f;
                else if(!Active.BarValues.TryGetValue(Active.Subject,out scalar))scalar=.8f;
                if(Active.BarFault=="range")scalar=1.1f;
                return (IntPtr)17;
            }
            if(v==851 && name=="m_RawData")return (IntPtr)(long)(Active.VisualFault=="self"?Active.Friendly:
                Active.Host?1101UL:2101UL);
            if(v==138 && name=="Value")
            {
                ++Active.BarReads;
                scalar=Active.VisualFault=="range"?1.5f:Active.VisualFault=="late" && Active.BarReads>1?.3f:Active.OpeningBar;
                return (IntPtr)17;
            }
            if(v==12 && name=="underAttackTimerEnd")
            {
                scalar=Active.VisualFault=="timer"?0:Active.Subject==42?Active.OpeningTimer:7.25f;
                return (IntPtr)17;
            }
            if(v==107 || v>=132 && v<=136 || v>=750 && v<=754)return PlaceField(v,name);
            if(v==131 || v>=715 && v<=717)return BufferField(v,name);
            if(v>=710 && v<=714 && name=="m_RawData")return (IntPtr)(long)((ulong)(v+91)+
                (Active.Host?1000UL:2000UL)+(Active.FarmFault=="field-generation"?1UL<<32:0));
            if((v==705 || v==706) && name=="m_RawData")return (IntPtr)(long)Active.Selected[v-705];
            if(Active.ReadingBuilding!=0 && Active.FieldRows.ContainsKey(Active.ReadingBuilding) &&
                (v==708 || v==87 || v==129 || v==709 || v==14))return FarmRead(v,name);
            if(Active.ReadingBuilding!=0 && (v==708 || v==87 || v==123 || v==124 || v==128 || v==14 || v==16 || v==12))return BuildingField(v,name);
            if(Active.RayRead && (v==707 || v==87 || v==122 || v==14))return RayField(v,name);
            if(v==624 || v==626 || v==601 && name=="activeSpellType")return SpellField(v,name);
            if(v>=620 && v<=622)return MarketField(v,name);
            if(v>=110 && v<=121)return SkillField(v,name);
            if(v>=601 && v<=603)return PingField(v,name);
            if(v==103 && name=="disbandDisabled")return (IntPtr)(Active.Subject==42 && (!Active.OpeningCrew || Active.CrewFault=="protected")?6401:6400);
            if(v==96 && name=="currentFilter")return (IntPtr)97;
            if(v==97 && name=="value__")return (IntPtr)101;
            if(v==93 && name=="value")return (IntPtr)704;
            if(v==703 && name=="m_RawData")return (IntPtr)(long)Active.CommandToken;
            if(v==704 && name=="m_RawData")return (IntPtr)(long)Active.CommandTargetToken;
            if(v==60 && name=="value")return (IntPtr)63;
            if(v==65 && name=="targetPoint")return (IntPtr)66;
            if(v==66 && (name=="x" || name=="y")){scalar=name=="x"?Active.GroundX:Active.GroundZ;return (IntPtr)17;}
            if(v==67 && name=="value")return (IntPtr)68;
            if(v==68 && (name=="x" || name=="y")){scalar=name=="x"?Active.UiDirX:Active.UiDirZ;return (IntPtr)17;}
            if(v==61 && name=="parameter")return Number(Active.UiArgument);
            if(v==62 && name=="HasShift")return (IntPtr)64;
            if(v==63 && (name=="x" || name=="y")){scalar=name=="x"?Active.UiX:Active.UiZ;return (IntPtr)17;}
            if(v>=30 && v<=50)return TownField(v,name);
            if(v==11 && name=="m_RawData")return (IntPtr)(long)((Active.DetachedToken!=0?Active.DetachedToken:Active.UnitGeneration(Active.Subject))+(Active.BadRaw?1UL:0UL));
            if(v==13 && name=="Position")return (IntPtr)14;
            if(v==13 && name=="Rotation")return (IntPtr)15;
            if(v==15 && name=="value")return (IntPtr)16;
            if(v==701 || v==702 || v==893 || v==87 || v==83 || v==84 ||
                ((Active.Subject==57 || Active.Subject==58) && (v==12 || v==14)))return ActorField(v,name);
            if(v==12 && name=="currentHealth")scalar=Active.DirectJob && Active.EnqueueTarget &&
                Active.JobFault=="attack-dead"?0:Active.UnitHp;
            else if(v==14 && name=="x")scalar=Active.Subject==42?Active.Position:83;
            else if(v==14 && name=="y")scalar=Active.Subject==42?1:2;
            else if(v==14 && name=="z")scalar=Active.Subject==42?4:2;
            else if(v==16 && "xyzw".Contains(name))scalar=name=="w"?1:0;
            else throw new Exception("unexpected field "+name);
            return (IntPtr)17;
        }
        internal static float Float(IntPtr value){if(value!=(IntPtr)17)throw new Exception();return scalar;}
        internal static void PutFloat(IntPtr obj,string name,float value)
        {
            if(obj==(IntPtr)2807 && Active.Allocated && (name=="x" || name=="y"))
            {if(name=="x")Active.EndX=value;else Active.EndZ=value;return;}
            if(obj==(IntPtr)2811 && Active.Allocated && (name=="x" || name=="y"))
            {if(name=="x")Active.FaceX=value;else Active.FaceZ=value;return;}
            if(obj==(IntPtr)197 && name=="Value" && !Active.Host && Active.Subject==71)
            {Active.NextUnitFog=value;return;}
            if(!Active.Host && Active.Replica.ApplyingBaseline && Active.Subject==42)
            {
                if(obj==(IntPtr)12 && name=="underAttackTimerEnd"){Active.NextOpeningTimer=value;return;}
                if(obj==(IntPtr)138 && name=="Value" && !Active.LiveBar){Active.NextOpeningBar=value;return;}
                throw new Exception("unrelated opening mutation");
            }
            if(obj==(IntPtr)12 && name=="currentHealth" && !Active.Host && (Active.TransformReady || Active.RemovingSite!=0))
            {Active.NextHp=value;return;}
            if(obj==(IntPtr)138 && name=="Value" && !Active.Host && Active.LiveBar)
            {Active.NextBar=value;return;}
            if(Active.Host || (obj!=(IntPtr)14 && obj!=(IntPtr)16))throw new Exception("unsafe component write");
            Active.NextPose[(obj==(IntPtr)14?0:3)+"xyzw".IndexOf(name)]=value;
            ++Active.Writes;
        }
        internal static void PutBool(IntPtr obj,string name,bool value)
        {
            if(obj==(IntPtr)2802 && name=="isMoveCommand" && Active.Allocated){Active.IsMove=value;return;}
            if(obj==(IntPtr)2802 && name=="hasDirection" && Active.Allocated){Active.HasFacing=value;return;}
            if(obj!=(IntPtr)140 || name!="dirty" || !value)throw new Exception("unexpected clock flag");
            Active.Dirty=Active.ClockFault!="dirty";
        }
        internal static void PutValue(IntPtr obj,string name,IntPtr value)
        {
            if(obj==(IntPtr)83 && Active.SiteCreating && value==(IntPtr)3201 && name=="value")return;
            if(obj==(IntPtr)2802 && name=="targetPosition" && value==(IntPtr)2807 && Active.Allocated)
            {Active.HasPoint=true;return;}
            if(obj==(IntPtr)2802 && name=="targetDirection" && value==(IntPtr)2811 && Active.Allocated)
            {Active.FacingSet=true;return;}
            if(obj==(IntPtr)991 && name=="_formationUtility" && Active.Allocated &&
                (value==(IntPtr)2800 || value==(IntPtr)2806))
            {
                if(Active.JobFault!="ignored-swap")Active.Preview=(int)value;
                return;
            }
            if(obj==(IntPtr)189 && value==(IntPtr)190 && name=="GroupId" && Active.Host)
            {
                Active.GroupAttached=true;return;
            }
            if(obj==(IntPtr)140 && name=="timeSpeed"){Active.NextSpeed=(int)value;return;}
            if(obj==(IntPtr)140 && name=="lastTimeSpeed"){Active.NextLast=(int)value;return;}
            if(!Active.Host && (int)obj>=870 && (int)obj<=875 && value==(IntPtr)876 && name=="valueContainer")return;
            if(Active.Host || Field(obj,name)!=value)throw new Exception("unexpected presentation");
            ++Active.Writes;
        }
        internal static Ref CreateGroundAttack(float x,float z)
        {
            if(!Active.Host || !Active.SiegeReady)throw new Exception("invalid ground factory");
            ++Active.GroundCopies;
            Active.GroundX=x;
            Active.GroundZ=z+(Active.BadPoint?1:0);
            if(Active.LostSiege)Active.SiegeReady=false;
            return new Ref((IntPtr)65);
        }
        internal static Ref CreateMovement(int group,string operation,float x,float z,float dx,float dz)
        {
            if(!Active.Host || group!=Active.OrderGroup || group<=0 || operation!=Active.MoveAction)
                throw new Exception("wrong movement invocation");
            ++Active.MoveCopies;
            Active.MovePoint=new[]{x,z,dx,dz};
            if(Active.MoveFault=="changed")Active.MovedGroup=true;
            return new Ref((IntPtr)810);
        }

        static IntPtr MoveField(int v,string name)
        {
            string fault=Active.MoveFault;
            if(v==810 && name=="entity")return (IntPtr)811;
            if(v==810 && name=="groupId")return Number(fault=="group"?Active.OrderGroup+1:Active.OrderGroup);
            if(v==810 && name=="point")return (IntPtr)812;
            if(v==810 && name=="direction")return (IntPtr)813;
            if(v==810 && name=="commandType")return (IntPtr)814;
            if(v==810 && name=="sourceSkill")return (IntPtr)815;
            if(v==811 && name=="m_RawData")return (IntPtr)(fault=="target"?1:0);
            if(v==814 && name=="value__")
                return Number(fault=="kind"?478:EnumInt("Utility.EnumsStorage.UnitQueueCommandType",Active.MoveAction));
            if(v==815 && name=="value__")return Number(fault=="skill"?76:75);
            if((v==812 || v==813) && (name=="x" || name=="y"))
            {
                int i=(v==813?2:0)+(name=="y"?1:0);
                scalar=Active.MovePoint[i]+(fault=="vector"+i?1:0);
                return (IntPtr)17;
            }
            throw new Exception("unexpected movement field");
        }

        internal static Ref CreateEnqueue(bool append,string operation,IntPtr target)
        {
            if(!Active.Host || (target==IntPtr.Zero?operation!=Active.MoveAction:
                target!=(IntPtr)11 || operation!="Attack"))throw new Exception("wrong enqueue overload");
            Active.EnqueueTarget=target!=IntPtr.Zero;
            Active.EnqueueAppend=append;
            return new Ref((IntPtr)990);
        }
        internal static IntPtr CreateAttack(int group,IntPtr entity,IntPtr point)
        {
            if(!Active.Host || Active.Subject!=71 || entity!=(IntPtr)11 || point!=(IntPtr)18 || group!=Active.OrderGroup || group<=0)
                throw new Exception("wrong attack factory arguments");
            ++Active.Built;
            if(Active.CombatFault=="despawn")Active.Missing=true;
            if(Active.CombatFault=="convert")Active.CombatFault="friendly";
            if(Active.CombatFault=="factory-change")Active.Version++;
            return (IntPtr)19;
        }
        internal static bool Bool(IntPtr value){return value!=IntPtr.Zero && value!=(IntPtr)6400;}
        internal static int Int(IntPtr value){return value==(IntPtr)52?number:(int)value;}
        internal static ulong ReadUInt64(IntPtr value){return (ulong)(long)value;}
    }
    internal static class NativeStart
    {
        internal struct WorldSchema {internal int SaveVersion,FogCells;}
        internal static bool PendingStart {get{return Native.Active.Started!=0;}}
        internal static IntPtr SubmittedSettings(LobbySelection selected)
        {
            return Native.Active.Started==1 && selected.Map==-119?(IntPtr)961:IntPtr.Zero;
        }
        internal static WorldSchema Preflight(IntPtr menu,LobbySelection selected)
        {
            if(menu!=Native.Active.Menu)throw new Exception("menu");
            return new WorldSchema{SaveVersion=14,FogCells=Native.Active.WrongSchema ? 7 : 4};
        }
        internal static void BeginHost(IntPtr menu,Room room,LobbySelection selected,Func<bool> guard)
        {
            if(!guard() || menu!=Native.Active.Menu)throw new Exception("unfenced start");
            var d=Native.Active;
            if(d.LastHostPoll!=null)d.LastHostPoll();
            if(!guard())throw new InvalidOperationException("lost frame before StartNewGame");
            d.BeginHost(room,selected);
        }
        internal static bool ReleaseAfterUnload(IntPtr menu){return menu==(IntPtr)200;}
    }
    internal static class NativeLoad
    {
        internal static IntPtr CurrentMenu(){return Native.Active.Menu;}
        internal static bool ReturnedMenu(IntPtr prior,ulong sequence)
        {
            var d=Native.Active;
            if(prior!=d.Pointer || d.WorldBinding.Root.Value!=prior || d.RawSequence!=sequence || !d.Unloaded)
                throw new Exception("lost unload world");
            return !d.MenuBusy && d.Menu==(IntPtr)200;
        }
        internal static bool PendingSubmission {get{return Native.Active.Loads!=0;}}
        internal static void VerifyContract(){++Native.Active.LoadChecks;}
        internal static bool ReadingSubmission(IntPtr world,ulong sequence,IntPtr loader)
        {
            var d=Native.Active;
            return world==d.Pointer && d.RawSequence==sequence && d.SceneUpdates==2 && loader==(IntPtr)956 &&
                d.LoaderFault!="foreign-save" && d.LoaderFault!="changed-save";
        }
        internal static bool? ScenePending(IntPtr world,ulong sequence,bool dispatched,Action<IntPtr> verifyMap)
        {
            var d=Native.Active;
            if(world!=d.Pointer || sequence!=d.RawSequence || dispatched!=(d.SceneUpdates>0) ||
                d.Launch!=null && d.Loads!=1)throw new Exception("unowned scene request");
            if(d.LoaderFault=="inactive-scene" && d.SceneUpdates==2)
                throw new InvalidDataException("Native replica load: game loader scene not active");
            if(d.SceneUpdates==2 && d.ActivationWait>0)
            {
                if(d.Host || d.LoaderUpdates!=0 || d.World.Starts!=0 || d.LocalSteps!=0 || !d.World.InputFiltered)
                    throw new Exception("guest escaped isolation before scene activation");
                --d.ActivationWait;
                return null;
            }
            if(d.SceneUpdates==2 && d.LoaderFault=="repeated-after-wait")return true;
            if(d.SceneUpdates<2)return true;
            verifyMap((IntPtr)3);
            return false;
        }
        internal static bool IdleMenu(IntPtr menu,IntPtr world,ulong sequence)
        {
            return !Native.Active.MenuBusy && CanSubmit(menu,world,sequence);
        }
        internal static bool CanSubmit(IntPtr menu,IntPtr world,ulong sequence)
        {
            var d=Native.Active;
            return !d.MenuChanged && menu==(IntPtr)7 && world==d.Pointer && sequence==d.RawSequence;
        }
        internal static Native.Ref TimeSetter()
        {
            if(++Native.Active.TimeSetters!=1)throw new Exception("uncached native clock setter");
            return new Native.Ref((IntPtr)955);
        }
        internal static void WriteTime(Native.Ref setter,IntPtr manager,IntPtr entity,IntPtr value,Action fence)
        {
            var d=Native.Active;
            if(!d.OwnsWorld || setter.Value!=(IntPtr)955 || manager!=(IntPtr)2 || entity!=(IntPtr)932 ||
                value!=(IntPtr)140 || !d.Dirty || d.CurrentBoundary!=RootBoundary.Simulation ||
                !d.Host && (!d.Replica.FrozenAndBound || !d.Replica.IsolatedAtBoundary || d.LocalSteps!=0))
                throw new Exception("unsafe clock target");
            fence();
            if(d.TimeChanges==0 && (d.NextSpeed!=951 || d.NextLast!=952))
                throw new Exception("initial state is not paused at first speed");
            d.SavedSpeed=d.NextSpeed;
            d.SavedLast=d.NextLast;
            ++d.TimeChanges;
            d.Paused=d.SavedSpeed==951;
            if(d.Paused && d.OnFreeze!=null)d.OnFreeze();
            if(d.DriftOnPause)++d.Tick;
            if(d.ClockFault=="write-drift")++d.Version;
            fence();
        }
        internal static Native.Ref UnitFogSetter()
        {
            if(Native.Active.Host || ++Native.Active.UnitFogSetters!=1)throw new Exception("unit fog method lifetime");
            return new Native.Ref((IntPtr)884);
        }
        internal static void WriteUnitFog(Native.Ref setter,IntPtr manager,IntPtr entity,IntPtr value,Action fence)
        {
            var d=Native.Active;
            if(setter.Value!=(IntPtr)884 || manager!=(IntPtr)2 || entity!=(IntPtr)11 || value!=(IntPtr)197 ||
                d.Host || d.Subject!=71 || !d.Enemy || d.CurrentBoundary!=RootBoundary.Simulation ||
                !d.Replica.FrozenAndBound || !d.Replica.IsolatedAtBoundary || d.LocalSteps!=0)
                throw new Exception("unsafe unit fog invocation");
            fence();
            ++d.UnitFogWrites;
            if(d.UnitFogIssue!="ignored")d.UnitFog=d.NextUnitFog;
            if(d.UnitFogIssue=="drift")++d.Version;
            fence();
        }
        static void CheckBinder(IntPtr manager)
        {
            var d=Native.Active;
            if(d.Host || !d.Replica.ApplyingBaseline || d.Replica.IsolatedAtBoundary ||
                d.LocalSteps!=0 || d.World.Starts!=0 || d.ActorRegistrations!=0 || d.Subject!=42 ||
                d.CurrentBoundary!=RootBoundary.Simulation || manager!=(IntPtr)2 || d.Launch.Game.ReplicaHooks.BoundActors==null)
                throw new Exception("outside exclusive opening binder");
        }
        internal static Native.Ref HealthSetter()
        {
            var d=Native.Active;
            if(!d.Host && d.Replica.ApplyingBaseline)return new Native.Ref((IntPtr)2941);
            if(d.Host || ++d.HealthSetters!=1)throw new Exception("invalid health setter lifetime");
            return new Native.Ref((IntPtr)2943);
        }
        internal static void WriteHealth(Native.Ref setter,IntPtr manager,IntPtr entity,IntPtr value,Action fence)
        {
            var d=Native.Active;
            if(setter.Value==(IntPtr)2943 && (d.SiteCreating || d.RemovingSite!=0))
            {
                if(entity!=(IntPtr)3200 || value!=(IntPtr)12 || manager!=(IntPtr)2 || d.Host ||
                    d.LocalSteps!=0 || !d.Replica.IsolatedAtBoundary || d.TransformReady!=d.SiteCreating ||
                    d.SiteHp==d.NextHp)throw new Exception("unsafe construction health");
                fence();
                ++d.SiteHpWrites;
                if(d.SiteFault!="ignored")d.SiteHp=d.NextHp;
                if(d.RemovingSite!=0)d.SiteHealth[d.RemovingSite]=d.SiteHp;
                if(d.SiteFault=="timer")++d.SiteTimer;
                fence();
                return;
            }
            if(setter.Value==(IntPtr)2943)
            {
                if(manager!=(IntPtr)2 || entity!=(IntPtr)11 || value!=(IntPtr)12 || d.Host ||
                    d.CurrentBoundary!=RootBoundary.Simulation || !d.Replica.FrozenAndBound ||
                    !d.Replica.IsolatedAtBoundary || d.LocalSteps!=0 || !d.TransformReady || d.NextHp==d.UnitHp)
                    throw new Exception("unsafe or redundant health write");
                fence();
                ++d.HealthWrites;
                if(d.HealthFault!="ignored")d.UnitHp=d.NextHp;
                if(d.HealthFault=="timer")d.OpeningTimer=0;
                if(d.HealthFault=="drift")++d.Version;
                fence();
                return;
            }
            CheckBinder(manager);
            if(setter.Value!=(IntPtr)2941 || entity!=(IntPtr)701 || value!=(IntPtr)12 ||
                d.NextOpeningTimer!=7.25f || ++d.OpeningTimerWrites!=1)throw new Exception("wrong timer target");
            fence();
            if(d.LoaderFault!="display-timer")d.OpeningTimer=d.NextOpeningTimer;
            if(d.LoaderFault=="display-hp")d.Hp--;
            fence();
        }
        internal static Native.Ref BarSetter()
        {
            if(!Native.Active.Host && Native.Active.Replica.ApplyingBaseline)return new Native.Ref((IntPtr)2942);
            if(Native.Active.Host || ++Native.Active.BarSetters!=1)throw new Exception("invalid bar method lifetime");
            return new Native.Ref((IntPtr)890);
        }
        internal static void WriteBar(Native.Ref setter,IntPtr manager,IntPtr entity,IntPtr value,Action fence)
        {
            var d=Native.Active;
            if(setter.Value==(IntPtr)2942)
            {
                CheckBinder(manager);
                if(entity!=(IntPtr)851 || value!=(IntPtr)138 || ++d.OpeningBarWrites!=1 ||
                    d.OpeningTimer!=7.25f || d.NextOpeningBar!=.8f)throw new Exception("wrong initial fill");
                fence();
                if(d.LoaderFault!="display-bar")d.OpeningBar=d.NextOpeningBar;
                if(d.LoaderFault=="display-version")++d.Version;
                fence();
                return;
            }
            if(setter.Value!=(IntPtr)890 || manager!=(IntPtr)2 || entity!=(IntPtr)891 || value!=(IntPtr)138 ||
                d.Host || d.CurrentBoundary!=RootBoundary.Simulation || !d.Replica.FrozenAndBound ||
                !d.Replica.IsolatedAtBoundary || d.LocalSteps!=0 || !d.TransformReady)
                throw new Exception("unsafe health bar invocation");
            fence();
            ++d.BarWrites;
            if(d.BarFault!="ignored")d.BarValues[d.Subject]=d.NextBar;
            fence();
        }
        internal static Native.Ref OrientationSetter()
        {
            if(Native.Active.Host || !Native.Active.SiteCreating || ++Native.Active.SiteSetters!=1)
                throw new Exception("wrong construction method lifetime");
            return new Native.Ref((IntPtr)3202);
        }
        internal static void WriteOrientation(Native.Ref setter,IntPtr manager,IntPtr entity,IntPtr value,Action fence)
        {
            var d=Native.Active;
            if(d.Host || !d.SiteCreating || !d.TransformReady || d.LocalSteps!=0 || !d.Replica.IsolatedAtBoundary ||
                manager!=(IntPtr)2 || setter.Value!=(IntPtr)3202 || entity!=(IntPtr)3200 || value!=(IntPtr)83)
                throw new Exception("invalid construction orientation");
            fence();
            if(d.SiteFault!="orientation")d.SiteFacing=d.NextFacing;
            ++d.SiteTurns;
            fence();
        }
        internal static Native.Ref TransformSetter()
        {
            if(Native.Active.Host || ++Native.Active.TransformSetters!=1)throw new Exception("invalid transform method lifetime");
            return new Native.Ref((IntPtr)889);
        }
        internal static void WriteTransform(Native.Ref setter,IntPtr manager,IntPtr entity,IntPtr value,Action fence)
        {
            var d=Native.Active;
            if(setter.Value!=(IntPtr)889 || manager!=(IntPtr)2 || entity!=(IntPtr)(d.SiteCreating?3200:11) || value!=(IntPtr)13 ||
                d.Host || d.CurrentBoundary!=RootBoundary.Simulation || !d.Replica.FrozenAndBound ||
                !d.Replica.IsolatedAtBoundary || d.LocalSteps!=0 || d.Writes!=10 || d.TransformReady)
                throw new Exception("unsafe transform invocation");
            if(d.TransformFault=="before")++d.Version;
            fence();
            ++d.TransformWrites;
            d.ShownPose=(float[])d.NextPose.Clone();
            d.TransformReady=true;
            if(d.SiteCreating && d.SiteFault=="position")++d.ShownPose[0];
            if(d.SiteCreating && d.SiteFault=="drift")++d.Version;
            if(d.TransformFault=="after")++d.Version;
            if(d.TransformFault=="gone")d.Missing=true;
            fence();
        }
        internal static void Begin(IntPtr menu,IntPtr container,LobbySelection selected,Func<bool> guard)
        {
            if(!guard() || container!=(IntPtr)3 || menu!=Native.Active.Menu ||
                (Native.Active.Match==null && Native.Active.Received==null))
                throw new Exception("unfenced replica load");
            if(Native.Active.Match!=null)
            {
                var d=Native.Active;
                if(d.Host || d.Validated!=0 || d.Received!=null || !d.Replica.IsolatedAtBoundary ||
                    d.LocalSteps!=0 || d.Loads!=0 || d.World.Systems.Any(d.Replica.AllowUpdate))
                    throw new Exception("unisolated registered loader");
                d.Explored=new int[4];
                d.Visible=new int[4];
            }
            if(Native.Active.LoaderFault=="preflight-fault")throw new InvalidDataException("rejected guest preset");
            ++Native.Active.Loads;
            if(Native.Active.LoaderFault=="submitted-fault")throw new InvalidOperationException("owned native request");
        }
        internal static bool ReleaseAfterUnload(IntPtr menu){return menu==(IntPtr)200;}
    }
    internal static class NativeSaveCodec
    {
        internal static void Contract(){++Native.Active.CodecChecks;}
        internal static byte[] RewriteReplica(IntPtr root){return NativeRecordTarget.Write(root);}
        internal static byte[] EncodeForTransfer(NativeCapture capture,int version,LobbySelection selected,out NativeSaveFacts facts,
            Action<int,WorldTransfer.Order[]> orders)
        {
            if(capture==null || SessionCapture.Open!=1 || version!=14 || selected.Map!=-119)throw new Exception("encoding");
            var root=Native.Active.Save.Read(capture);
            var bytes=TestSessionMap.Frame(root);
            facts=TestSessionMap.Facts(Native.Active.OpeningBuilding,Native.Active.OpeningFarm,Native.Active.OpeningWalls,Native.Active.OpeningCrew);
            WorldTransfer.Check(bytes,facts,(id,values)=>{
                if(Native.Active.QueueFault=="capture")values[0].Group=78;
                orders(id,values);
            });
            Native.Active.EncodedWorld(capture,facts);
            return bytes;
        }
    }
}

static partial class TestCoopSession
{
    static int checks;
    static void Check(bool ok,string detail)
    {
        if(!ok) throw new Exception(detail);
        ++checks;
        Console.WriteLine("PASS "+detail);
    }
    static void Wait(Func<bool> done,Action tick)
    {
        var sw=Stopwatch.StartNew();
        while(!done())
        {
            if(sw.ElapsedMilliseconds>12000)throw new TimeoutException("session boundary");
            tick();
            Thread.Sleep(4);
        }
    }
    internal sealed partial class Driver:IWorldHooks,INativeMapWorld,INativeLocalGame,IVisibilityWorld
    {
        internal static bool FailLocalSetup=false;
        internal bool MenuChanged,SwapOnConnect,IgnoreActors;
        internal int ActorRegistrations,UnitLookups,BuildingLookups;
        IOpeningActors actors;
        public IOpeningActors OpeningActors
        {
            get{return actors;}
            set
            {
                if(value!=null)
                {
                    if(++ActorRegistrations!=1 || value.Generation!=WorldSequence || !OwnsWorld || !Frozen ||
                        !Host && (!Replica.FrozenAndBound || LocalSteps!=0))throw new Exception("premature actor map");
                    if(IgnoreActors)return;
                }
                actors=value;
            }
        }
        internal int CodecChecks,LoadChecks,CaptureChecks;
        public INativeReplicaHooks ReplicaHooks {get{return Host?null:World;}}
        public void Connect(NativeLaunch launch)
        {
            BindLaunch(launch);
            if(SwapOnConnect)MenuChanged=true;
        }
        public INativeGameplay Gameplay {get{return this;}}
        public NativeSites ReadSites()
        {
            var sites=NativeSites.Resolve(Host);
            if(WrongSite && Installs>0)sites.Input=IntPtr.Zero;
            if(!Host)
            {
                if(!World.ManagedHookReady)sites.Managed=IntPtr.Zero;
                if(!World.UnmanagedHookReady)sites.Unmanaged=IntPtr.Zero;
                if(!World.LifecycleHooksReady)sites.Mapped=IntPtr.Zero;
                if(!World.RunGameHookReady)sites.RunGame=IntPtr.Zero;
            }
            return sites;
        }
        public bool RecoveryInitialization {get{return !Host && World.RecoveryInitialization;}}
        public bool NoPendingPlayerLoopWrites {get{return !Host && World.NoPendingPlayerLoopWrites;}}
        public bool ConfirmedUnload(ulong generation){return !Host && World.Unloaded(generation);}
        public void RequestUnload(){World.RequestUnload();}
        public INativeMapWorld Game {get{return this;}}
        public bool InputIntercepted {get{return Host ? !LostFilter : World.InputFiltered;}}
        public bool RegistryOpen;
        public int CatalogKey,RegistryQueries;
        public string CatalogFault;
        public bool LostFilter,DriftAtDrain,OpeningBuilding;
        public int? FrozenRevision {get{return Host ? (int?)Version : null;}}
        public string Received;
        public TestReplicaGuard.World World;
        public ReplicaLifecycle Replica { get; private set; }
        public ulong WorldSequence { get { return Host ? Generation : World.SequenceNumber; } }
        public NativeWorldBinding WorldBinding { get; private set; }
        public ulong Generation=309, Tick=730, RawSequence;
        public ulong LocalSteps;
        public ulong SimulatedSteps { get { return LocalSteps; } }
        public bool Skip, ExtraStep, Paused=true, Strike;
        public bool TryAdvanceHostStep()
        {
            if(!Host || Paused || !Bound)throw new Exception("simulation outside authority");
            if(Skip)return false;
            if(Launch!=null && PauseInputFrame==Frames)throw new Exception("duplicate input on resume");
            if(ProducerEvent.HasValue)
            {
                if(Launch==null || !Host || CurrentBoundary!=RootBoundary.Simulation)
                    throw new Exception("producer outside original simulation");
                var value=ProducerEvent.Value;
                ProducerEvent=null;
                int calls=RetireCalls;
                Producing=true;
                try
                {
                    if(Launch.ConsumeConfirmed(Pointer,value.Serial,value.TownRevision,(IntPtr)703,null,null,false)!=
                        NativeLaunch.Confirmation.Suppressed ||
                        Launch.ConsumeConfirmed(Pointer,value.Serial,value.TownRevision,(IntPtr)703,null,null,false,
                            true,(IntPtr)956)!=NativeLaunch.Confirmation.Suppressed)
                        throw new Exception("unidentified host command producer");
                    if(!Confirm(value) || RetireCalls!=calls+1 || Primary!=2 || PreferenceWrites!=1 ||
                        Launch.InsideHostInput)throw new Exception("host command was lost or executed in the same step");
                }
                finally {Producing=false;}
            }
            LocalSteps+=ExtraStep ? 2UL : 1UL;
            Tick=LocalSteps;
            if(Match!=null && Host && MoveRows(Friendly).Count!=0)
            {
                if(!Released || Paused)throw new Exception("unowned synthetic movement");
                var path=MoveRows(Friendly);
                Position=Math.Min(Position+16,path[0].X);
                ++MarchSteps;
                ++Sample;
                if(Position==path[0].X)
                {
                    Reached.Add(Position);
                    path.RemoveAt(0);
                }
            }
            if(Strike){Strike=false;EnemyHp-=25;}
            if(PendingHeal>0){Hp=Math.Min(100,Hp+15);++HealTicks;--PendingHeal;Sample++;}
            return true;
        }
        public bool CaptureContractVerified {get;set;}
        public IntPtr Menu {get{return (IntPtr)(Unloaded?200:Match!=null && (Started>0 || Loads>0)?0:7);}}
        public IntPtr Pointer=(IntPtr)10;
        RootBoundary manualBoundary;
        public RootBoundary CurrentBoundary
        {
            get{return Launch==null?manualBoundary:Launch.CurrentBoundary;}
            set{manualBoundary=value;}
        }
        public bool SchedulingFrozen {get{return Frozen;}}
        public ulong CompletedTick {get{return Tick;}}
        public int Aligned;
        public bool IgnoreTick,OmitUnit;
        public void SetPresentationTick(ulong tick)
        {
            if(Host || !Paused || LocalSteps!=0 || !Frozen || tick<Tick)throw new Exception("unsafe alignment");
            if(!IgnoreTick)Tick=tick;
            ++Aligned;
        }
        public bool DecoderVerified {get;set;}
        internal string GameFault;
        internal bool GameQuery;
        internal int GameReads;
        public bool Unloaded {get;set;}
        public bool CanReleaseAfterUnload {get{return Unloaded;}}
        public bool CanRelease {get{return Unloaded;}}
        internal bool MenuBusy,FailStop;
        public int Jobs,Loads;
        public bool ForeignManager,ChangeAtDrain,WrongSchema,Partial,DropIsolation;
        public int Readbacks,FogFences,FogReads,GuestWaits,FogRefresh,FogUploads,NextFogValue;
        public int[] RenderExplored=new int[4],RenderVisible=new int[4],FogStarts=new int[2],FogLengths=new int[2];
        public int[][] FogArrays=new int[2][];
        public string FogFault;
        public bool WrongExplored,WrongBaseline,WrongTerrain,CorruptDuringPrepare;
        string pathToLoad;
        public int Version=21, Captures;
        public bool DriftInCapture, DriftOnPause, Frozen, FailAfterStart;
        public Driver(bool host,bool bind=false,ulong raw=0,NativeWorldBinding existing=null)
        {
            Host=host;
            if(host)Census=new[]{16,14,4,33};
            RawSequence=raw;
            if(bind)
            {
                Native.Active=this;
                WorldBinding=existing??new NativeWorldBinding();
                Generation=WorldBinding.Generation;
            }
            CurrentBoundary=RootBoundary.Simulation;
            LocalSteps=host ? Tick : 0;
            CaptureContractVerified=host;
            DecoderVerified=true;
            if(!Host)
            {
                World=new TestReplicaGuard.World(bind?Generation:101);
                Replica=new ReplicaLifecycle(World);
                World.Load=callbacks=>{
                    if(CurrentBoundary!=RootBoundary.Initialization)throw new Exception("loader on wrong root");
                    if(Released)LoadActors(callbacks);
                };
                World.Apply=()=>{
                    if(CurrentBoundary!=RootBoundary.Simulation)throw new Exception("baseline on wrong root");
                    World.BoundToHost=Frozen=true;
                    if(OpeningBuilding)AddOpeningBuilding();
                };
            }
        }
        internal Action LastHostPoll;
        public int Started, Validated, Applied, Seen, TimeChanges, Stopped;
        public bool Released, Host, Bound=true, Enabled=true;
        public bool Supports(LobbySelection selected){return selected.Map<0 && Enabled;}
        public bool Armed(bool host,LobbySelection s) { Native.Active=this;return Host==host && Enabled; }
        public void BeginHost(Room room,LobbySelection s)
        {
            if(!Host || !room.Started || !room.IsHost || s.Map!=-119 || s.Difficulty!=5 || s.Options.Seed!=381)
                throw new Exception("wrong start");
            ++Started;
            if(FailAfterStart)throw new InvalidOperationException("startup failure after native submission");
        }
        public bool TryFenceGeneratedHost()
        {
            if(!Host || Frozen)throw new Exception();
            return Frozen=Released;
        }
        internal string QueueFault;
        internal bool OpeningOrders;
        internal int PreparedOrders;

        internal void EncodedWorld(NativeCapture capture,NativeSaveFacts facts)
        {
            if(!Host || !Frozen || capture==null || SessionCapture.Open!=1 || facts.References[42].ObjectId!=17)
                throw new Exception("mapping lifetime");
            Captures++;
            if(SaveFault=="retired")OpeningFault="gone";
            if(DriftInCapture)Version++;
            if(OpeningCrew)Passenger(CrewFault=="wire-owner"?43UL:42UL);
            if(OpeningBuilding)
            {
                AddOpeningBuilding();
                if(BuildingFault=="pair")Buildings[57].State.Health=249;
            }
            if(WrongExplored)Explored[3]=1;
            if(WrongBaseline)Hp=99;
            if(OpeningSpellFault=="first")SpellObject(904,true,false,4,5);
        }
        public void ValidatePayload(string path,SessionManifest m)
        {
            if(!File.Exists(path) || m.Map!=-119 || m.Difficulty!=5 || SessionCapture.Open!=0) throw new InvalidDataException();
            if(Match!=null && (m.ContentHash!=new string('F',64) || m.GameHash==m.AdapterHash ||
                m.SchemaHash==new string('C',64)))throw new Exception("stale build or pre-edit map manifest");
            // The guest validates the partial offer. The receiver publishes
            // the file and receipt only after that callback returns.
            pathToLoad=Path.Combine(Path.GetDirectoryName(path),"world.json");
            ++Validated;
        }
        public void PrepareReplica(ulong tick,MapReplica baseline,NativeSaveFacts facts)
        {
            string path=pathToLoad;
            if(Host || Validated==0 || Received!=null || !File.Exists(path+".received") ||
                baseline.Objects.Length!=(OpeningWalls?3:OpeningBuilding?2:1) || baseline.Objects[0].Health!=100 ||
                baseline.Objects[0].AttackTimer!=7.25f || baseline.Objects[0].BarFill!=.8f || baseline.Objects[0].Disabled ||
                OpeningBuilding && (baseline.Objects[1].BarFill.HasValue || baseline.Objects[1].Y!=2) ||
                facts.References[42].ObjectId!=17 || facts.References.ContainsKey(57)!=OpeningBuilding ||
                !Replica.IsolatedAtBoundary || tick!=(Launch==null?730UL:0UL) || World.Systems.Any(Replica.AllowUpdate))
                throw new InvalidDataException("unverified receipt or duplicate");
            if(OpeningOrders)
            {
                var queue=baseline.Commands.Units.Single();
                var orders=queue.Orders;
                if(queue.UnitReference!=42 || queue.ResetHead || orders.Length!=2 ||
                    orders[0].Group!=11 || orders[0].TargetKind!=SavedOrderTarget.None || orders[0].Type!=3 ||
                    orders[0].X!=7 || orders[0].Z!= -3 || orders[0].DirectionX!=.6f || orders[0].DirectionZ!= -.8f ||
                    orders[1].Group!=12 || orders[1].TargetKind!=SavedOrderTarget.NativeReference || orders[1].Target!=57 ||
                    orders[1].Skill!=2 || orders[1].Type!=0)throw new Exception("different native order payload");
                PreparedOrders=orders.Length;
                switch(QueueFault)
                {
                    case "missing":baseline.Commands.Units=new SavedUnitQueue[0];break;
                    case "head":queue.ResetHead=true;break;
                    case "order":Array.Reverse(orders);break;
                    case "direction":orders[0].DirectionX= -1;break;
                    case "skill":orders[1].Skill=4;break;
                    case "target":orders[1].Target=42;break;
                    case "kind":orders[1].TargetKind=SavedOrderTarget.PickableOrdinal;break;
                }
            }
            if(LoaderFault=="prepare-fault")throw new InvalidOperationException("unsubmitted guest map");
            Received=path;
            if(OpeningSpellFault=="payload")baseline.Spells.Summons=new[]{new SavedSummon{Count=1}};
            if(FogFault=="guest-mutate")baseline.Explored[0]^=1;
            // A newly loaded guest starts with blank display grids.
            Explored=new int[4];
            Visible=new int[4];
            if(CorruptDuringPrepare)baseline.Objects[0].X=Position=14;
        }
        public bool OwnsWorld {get{return Bound;}}
        public bool ControlsAllowed {get{return Enabled;}}
        internal int SavedSpeed,SavedLast,NextSpeed,NextLast,TimeSetters;
        internal bool Dirty;
        public ulong Subject;
        public int Writes,Built;
        internal bool ReadVisuals;
        internal StateRecord LastMotionSample;
        internal bool LiveBars,LiveBar;
        internal float UnitFog,NextUnitFog;
        internal int UnitFogWrites,UnitFogSetters;
        internal string UnitFogIssue;
        internal int HealthWrites,HealthSetters;
        internal string HealthFault;
        internal float NextHp,RecruitHp=90;
        internal float UnitHp
        {
            get {return Subject==42?Hp:Subject==420?RecruitHp:EnemyHp;}
            set
            {
                if(Subject==42)Hp=value;
                else if(Subject==420 && Recruit)RecruitHp=value;
                else if(Subject==71 && Enemy)EnemyHp=value;
                else throw new Exception("unknown unit health write");
            }
        }
        internal string BarFault;
        internal float NextOpeningTimer,NextOpeningBar,OpeningTimer=7.25f,OpeningBar=.8f;
        internal int OpeningTimerWrites,OpeningBarWrites;
        internal float NextBar;
        internal int BarWrites,BarSetters;
        internal readonly System.Collections.Generic.Dictionary<ulong,float> BarValues=new System.Collections.Generic.Dictionary<ulong,float>();
        internal string TransformFault;
        internal bool TransformReady;
        internal float[] NextPose=new float[7],ShownPose;
        internal int TransformSetters,TransformWrites;
        public bool Missing,BadRaw,Hidden,Full,HideAfterPrepare,BadBox;
        public string CombatFault;
        public Native.Ref ReadUnitEntity(ulong id,ulong generation)
        {
            if(!Host)throw new Exception("replica lost its local entity index");
            if(IndexItems!=null && id==42)throw new Exception("opening unit used external adapter");
            if(generation!=UnitGeneration(id) || (!Host && (!Replica.FrozenAndBound ||
                !Replica.IsolatedAtBoundary || LocalSteps!=0)))throw new Exception("unit entity outside authority");
            if(SelectedForJob!=null)return new Native.Ref(PinSelection(generation));
            Subject=id;
            return new Native.Ref((IntPtr)(BadBox?33:11));
        }
        public Native.Ref ReadCrewCitizen(ulong id)
        {
            if(!Host || !TrainedCrew || !Recruit || id!=31 || CurrentBoundary!=RootBoundary.Simulation)
                throw new Exception("unverified crew box request");
            ++CrewBoxes;
            if(CrewFault=="null")return null;
            return new Native.Ref((IntPtr)940);
        }
        public bool Targetable(ulong id,ulong generation)
        {
            return Host && Enemy && id==71 && generation==EnemyToken && !Hidden;
        }
        public int MoveCopies,MarchSteps;
        internal readonly List<float> Reached=new List<float>();
        public string MoveAction,MoveFault;
        public float[] MovePoint;
        public bool MovedGroup;
        public ResultCode PrepareMovement(CommandEnvelope command,byte slot)
        {
            if(!Host || !TownTest || command.Formation==null)throw new Exception("wrong movement owner");
            MoveAction=command.Operation==Operation.Move?"ForceMove":
                command.Operation==Operation.AttackMove?"AttackInMove":command.Operation==Operation.Patrol?"Patrol":null;
            if(MoveAction==null)throw new Exception("wrong movement");
            PreparedMove=command;
            PreparedSlot=slot;
            if(MoveFault=="prepare")MovedGroup=true;
            return MoveFault=="full"?ResultCode.QueueFull:MoveFault=="blocked"?ResultCode.InvalidPosition:ResultCode.Committed;
        }

        public ResultCode PrepareAttack(CommandEnvelope order,byte slot)
        {
            PreparedAttack=order;
            if(HideAfterPrepare)Hidden=true;
            return Full ? ResultCode.QueueFull : ResultCode.Committed;
        }
        public bool EnqueueTarget,EnqueueAppend;
        internal string JobFault;
        internal bool JobOpen,BeforeJob,AfterJob;
        internal int QueueJobs,Contexts,QueueSamples;
        internal int CursorRay=192,RayWrites,RayDrains;
        internal unsafe IntPtr QueueJob(IntPtr[] args)
        {
            if(!Host || !JobOpen || InArray || InQuery || !BeforeJob || AfterJob || Contexts!=QueueJobs+1 || QueueSamples!=Contexts || args.Length!=4 ||
                args[0]!=(IntPtr)992 || args[1]!=(IntPtr)990 || args[2]!=(IntPtr)993 ||
                *(float*)args[3]!=(Paused?0f:.016f))throw new Exception("wrong native scheduler scope");
            if(Allocated)SubmittedDestination();
            if(CursorRay!=193)throw new Exception("host hover reached a cooperative order");
            ++QueueJobs;
            if(JobFault=="ray-throw")throw new InvalidOperationException("scheduler threw");
            if(DirectJob && !EnqueueTarget)RunDirectJob();
            return (IntPtr)994;
        }
        public CommandResult CommitQueued(CommandEnvelope command,byte slot,IntPtr unitCommand,Action schedule)
        {
            if(DirectMovement(command) || command.Operation==Operation.AttackTarget && command.Mode!=CommandMode.Limited)
                throw new Exception("direct order reached gameplay adapter");
            if(!Host || JobOpen || InQuery || InArray || EnqueueTarget!=(command.Operation==Operation.AttackTarget) ||
                EnqueueAppend!=command.Append || unitCommand!=(IntPtr)(EnqueueTarget?19:810))
                throw new Exception("mismatched unit order and enqueue metadata");
            if(SelectedForJob==null || !SelectedForJob.SetEquals(command.Targets.Select(LocalToken)) || ProjectionDrains!=1)
                throw new Exception("wrong host command selection before creating context");
            JobOpen=true;
            BeforeJob=AfterJob=false;
            try
            {
                if(JobFault=="missing")return new CommandResult{Code=ResultCode.Committed,Applied=1};
                int before=QueueJobs;
                if(JobFault=="order-drift")++OrderGroup;
                schedule();
                if(JobFault=="duplicate")schedule();
                if(QueueJobs!=before+1 || !AfterJob || InArray || InQuery)
                    throw new Exception("native job not completed exactly once");
                return Commit(command,slot,unitCommand);
            }
            finally {JobOpen=false;}
        }
        public CommandResult Commit(CommandEnvelope command,byte slot,IntPtr attack)
        {
            if(Protocol.IsSkill(command.Operation))return CommitSkill(command,slot,attack);
            if(command.Operation==Operation.HealTarget)return QueueHeal(command,slot,attack);
            if(Host && Protocol.IsDefense(command.Operation) && attack==IntPtr.Zero)
            {
                ++PreferenceWrites;
                foreach(ulong id in command.Targets)
                {
                    byte filter=command.Operation==Operation.Defend?(byte)1:(byte)2;
                    if(IgnorePreference)continue;
                    if(id==42)Primary=filter;
                    else if(id==420 && Recruit)Secondary=filter;
                    else throw new Exception("unknown defense unit");
                }
                LastUnit=command;
                return new CommandResult{Code=ResultCode.Committed,Applied=command.Targets.Length};
            }
            if(Host && TownTest && attack==(IntPtr)810 && Protocol.RequiresFormation(command.Operation))
            {
                if(DirectMovement(command) || Match!=null)throw new Exception("unexpected movement commit");
                return UnitOrder(command);
            }
            if(Host && TownTest && attack==IntPtr.Zero && (command.Operation==Operation.ToggleHold ||
                command.Operation==Operation.QueueHold || command.Operation==Operation.Stop))return UnitOrder(command);
            if(Host && TownTest && command.Operation==Operation.AttackPoint && SiegeReady &&
                attack==(IntPtr)65 && command.X==GroundX && command.Z==GroundZ && command.Mode==CommandMode.Replace)
            {++GroundOrders;return new CommandResult{Code=ResultCode.Committed,Applied=1};}
            if(!Host || command.Targets.Length!=1 || (command.Targets[0]!=42 && command.Targets[0]!=420)) throw new Exception("authority");
            if(command.Operation==Operation.AttackTarget && command.Target==71 && Enemy && attack==(IntPtr)19)Strike=true;
            else if(command.Operation!=Operation.Stop || attack!=IntPtr.Zero)throw new Exception("unvalidated attack");
            ++Applied;
            return new CommandResult{Code=ResultCode.Committed,Applied=1};
        }
        public void Result(CommandResult result)
        {
            if(TownTest){Results.Add(result);return;}
            if(Host)throw new Exception("wrong recipient");
            if(result.Code==ResultCode.InvalidTarget)++Rejected;
            else if(result.Code==ResultCode.UnsupportedState && result.Applied==0)++Unsupported;
            else if(result.Code==ResultCode.Committed)++Seen;
            else throw new Exception("unexpected reply "+result.Code);
        }
        internal bool LinkedRead,ReadingRetirement,BarDestroyed;
        internal int SpawnFences,Instances,LinkedReads,LinkedLengths;
        internal string BirthFault;
        internal ulong WaitingForPose;
        internal int BirthPoses;
        public bool Born,Dead,Enemy,ChangedSide,ChangeOnStart;
        public bool Trained,Recruit,SawTrained;
        public int Births,Removals,EnemySamples,Rejected,Unsupported;
        public float EnemyHp=100;
        public ulong Friendly=9;
        public ulong EnemyToken {get{return Host ? 103UL : 805UL;}}
        public bool MatchesUnit(ulong id,ulong generation,int objectId,bool enemy)
        {
            if(Match!=null && actors!=null && actors.UnitToken(id)!=0)
                return !ChangedSide && UnitGeneration(id)==generation && actors.MatchesUnit(id,generation,objectId,enemy);
            return !ChangedSide && !(ChangeOnStart && World.Starts!=0) && UnitGeneration(id)==generation &&
                (enemy ? id==71 && objectId==19 : (id==42 || id==420 && Recruit) && objectId==17);
        }
        public bool InfantryPrefab(int objectId,out bool enemy){enemy=objectId==19;return objectId==19 || objectId==17;}
        StateRecord EnemyState()
        {
            return new StateRecord{Id=71,Version=1,HostTime=Sample,Health=EnemyHp,Flags=1,
                X=83,Y=2,Z=2,BarFill=EnemyHp/100,RotationW=1};
        }
        internal int LastUnitScan=-1,UnitRevision,UnitScans,OrderReadsUnits,QueryDrains,QueryPrefab,Discovered;
        internal bool UnitScan,NoEnemyRoot,FilteredEnemy,DelayedEnemyNotice;
        internal int GoneChecks;
        internal string DiscoveryIssue;
        public ulong RegisterHostUnit(IntPtr local,int prefab,bool enemy,ulong after)
        {
            if(!Host || InArray || InQuery || UnitScan || CurrentBoundary!=RootBoundary.Simulation ||
                LastUnitScan!=UnitRevision || (enemy?local!=(IntPtr)3102 || !Enemy || prefab!=19:
                    local!=(IntPtr)3103 || !Recruit || prefab!=17))
                throw new Exception("unsafe native unit registration");
            ++Discovered;
            return DiscoveryIssue=="reused"?after:enemy?71UL:420UL;
        }
        public void CollectChanges(Action<SpawnRecord> birth,Action<ulong,ulong> retire)
        {
            if(!Host)throw new Exception("guest collection");
            if(ReportDismissal){ReportDismissal=false;retire(420,1700);}
            if(ReportDriver){ReportDriver=false;retire(42,9);}
            if(SummonPending && !Paused)
            {
                SummonPending=false;
                SummonMarker=true;
                Recruit=true;
                birth(new SpawnRecord{ObjectId=17,State=new StateRecord{Id=420,Version=1,Flags=1,HostTime=Sample}});
            }
            if(ExpireSummon && !Paused)
            {
                ExpireSummon=false;
                Recruit=false;
                EndSpell(801);
                retire(420,1700);
            }
            if(Trained)
            {
                Trained=false; Recruit=true;
                ++UnitRevision;
            }
            if(DelayedEnemyNotice)
            {
                DelayedEnemyNotice=false;
                retire(71,EnemyToken);
            }
            bool instant=Born && Dead;
            if(Born)
            {
                Born=false; Enemy=true;NoEnemyRoot=false;
                // Persistent entities are visible only to the real query.
                // Keep direct notifications for a birth and death in one step.
                ++UnitRevision;
                if(Dead)birth(new SpawnRecord{ObjectId=19,State=EnemyState()});
            }
            if(Dead)
            {
                Dead=false;NoEnemyRoot=true;Enemy=DiscoveryIssue=="bound";
                ++UnitRevision;
                if(instant)retire(71,EnemyToken);
            }
        }
        public void RegisterInfantry(SpawnRecord spawn,IntPtr local)
        {
            if(Host || Native.Active!=this || local!=(IntPtr)2962 || LinkedRead ||
                Instances==0 || CatalogKey!=spawn.ObjectId)throw new Exception("unregistered instance");
            if(WaitingForPose!=0)throw new Exception("missing pose between two births");
            WaitingForPose=spawn.State.Id;
            if(!Host && spawn.State.Id==420 && spawn.ObjectId==17 && !Recruit){Recruit=true;return;}
            if(Host || Enemy || spawn.State.Id!=71 || spawn.ObjectId!=19 || !Replica.FrozenAndBound)
                throw new Exception("unexpected visual");
            Enemy=true;Births++;EnemyHp=125; // local prefab before applying the authoritative birth
        }
        internal int RemovalRequests,VisualDeletes;
        internal ulong DetachedToken;
        internal bool VisualDestroyed,DetachOnly;
        public void RemoveVisual(ulong id,ulong generation,IntPtr local,bool detachOnly)
        {
            if(Host || !Replica.IsolatedAtBoundary || LocalSteps!=0 || CurrentBoundary!=RootBoundary.Simulation ||
                local!=(IntPtr)11 || Subject!=id || UnitGeneration(id)!=generation)
                throw new Exception("wrong replica root at retirement");
            ++RemovalRequests;
            if(BirthFault=="retained")return;
            if(SpawnFences!=Instances+SiteInstances+SiteReads+RemovalRequests || DetachedToken!=0)
                throw new Exception("missing retirement fence");
            DetachedToken=generation;
            DetachOnly=detachOnly;
            VisualDestroyed=!detachOnly && BirthFault!="linked";
            if(BirthFault=="drift")++Version;
            if(!Host && id==42 && OpeningCrew && generation==Friendly)
            {
                if(CrewShown!=0 || Dismissals!=(CombatLoss?0:1))throw new Exception("vehicle retired before crew release");
                Friendly=0;++Removals;
                return;
            }
            if(!Host && id==420 && Recruit && generation==1900)
            {
                if(TrainedCrew && CrewShown!=0)throw new Exception("early trained vehicle retirement");
                Recruit=false;++Removals;return;
            }
            if(Host || !Enemy || id!=71 || generation!=EnemyToken)throw new Exception("wrong removal");
            Enemy=false;Removals++;
        }
        public int Displayed;
        public float Position=3,Hp=100,Sample;
        public ulong UnitGeneration(ulong id) {
            if(OmitUnit && id==42)return 0;
            if(Bound && Match!=null && actors!=null && id==42 && Friendly!=0)
            {
                ++UnitLookups;
                return actors.UnitToken(id);
            }
            return !Bound ? 0UL : id==42 ? Friendly : id==71 && Enemy ? EnemyToken :
            id==420 && Recruit ? (Host?1700UL:1900UL) : 0UL; }
        public void DisplayUnit(StateRecord record,ulong generation)
        {
            if(!TransformReady || Writes!=10 || !ShownPose.SequenceEqual(new[]{record.X,record.Y,record.Z,
                record.RotationX,record.RotationY,record.RotationZ,record.RotationW}))throw new Exception("incomplete transform");
            Writes=0;
            TransformReady=false;
            if(Host || !Bound || !Released || generation!=UnitGeneration(record.Id) || generation==0)
                throw new Exception("state authority");
            if(Subject!=record.Id || UnitHp!=record.Health)throw new Exception("missing native health update");
            if(WaitingForPose!=0)
            {
                if(record.Id!=WaitingForPose || record.Version!=1 || LocalSteps!=0 ||
                    record.Id==71 && (record.X!=83 || record.Y!=2 || record.Z!=2))
                    throw new Exception("wrong first pose");
                WaitingForPose=0;
                ++BirthPoses;
                return;
            }
            if(record.Id==71){EnemySamples++;return;}
            if(record.Id==420){SawTrained=true;return;}
            LastMotionSample=record;
            Displayed++;Position=record.X;
        }
        public void Stop()
        {
            if(FailStop){FailStop=false;throw new InvalidOperationException("stop failed");}
            Stopped++;
            if(producers==null && local==null && WorldBinding!=null && (Launch==null || !(Launch.Game is NativeMapWorld)) &&
                (Host || Replica.Sequence==0))WorldBinding.Dispose();
        }
    }
    static void Abort(Action action,Driver driver,string label)
    {
        try{action();throw new Exception("accepted "+label);}catch(InvalidOperationException){}
        Check(driver.Stopped==1 && (driver.Host || !driver.World.Systems.Any(driver.Replica.AllowUpdate)),label);
    }
    static void Run(int players,string fault)
    {
        string dir=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid().ToString("N"))).FullName;
        var identity=new SessionManifest{GameHash=new string('A',64),AdapterHash=new string('B',64),
            SchemaHash=new string('C',64),ContentHash=new string('D',64)};
        var build=fault!=null && fault.StartsWith("claim-",StringComparison.Ordinal)?FixtureBuild(dir):null;
        var rooms=new Room[players]; var sessions=new CoopSession[players]; var drivers=new Driver[players];
        int port;
        using(var s=new UdpClient(new IPEndPoint(IPAddress.Loopback,0)))port=((IPEndPoint)s.Client.LocalEndPoint).Port;
        try
        {
            for(int i=0;i<players;i++)
            {
                rooms[i]=new Room(dir,"peer"+i,build==null?identity.GameHash:build.Fingerprint);
                drivers[i]=new Driver(i==0,true,players==6 ? ((1UL<<40)+(ulong)i) : 0);
                drivers[i].HasSkills=i==0 && (fault=="skills" || fault=="skill-readback");
                Func<int,int,LobbySelection> resolve=(map,d)=>new LobbySelection{Map=map,Difficulty=d,Kind=LobbyEntryKind.Map,
                    MapContentHash=new string('F',64),Options=new GameStartOptions{Seed=381,EndlessHealth=EndlessHealthRule.Fixed}};
                if(fault!=null && fault.StartsWith("claim-",StringComparison.Ordinal) && i==(fault.Contains("host")?0:1))
                {
                    var prior=drivers[i];
                    prior.WorldBinding.Dispose();
                    var prepared=NativeMapWorld.Prepare(i==0,prior.Menu,dir,build,Console.WriteLine);
                    var adapter=drivers[i]=Native.Active;
                    adapter.Match=prepared;
                    using(var wrong=new Room(dir,"wrong",identity.GameHash))
                        DeniedSchedule(()=>NativeMatch.ConfigureRoom(adapter.Match,wrong,resolve),
                            "reject a room built from unrelated local inputs");
                    NativeMatch.ConfigureRoom(adapter.Match,rooms[i],resolve);
                }
                else rooms[i].Configure(resolve,s=>true);
                if(i==0){rooms[0].HostOnAddress(port,"127.0.0.1");rooms[0].Select(-119,5,0);}
                else rooms[i].Join("127.0.0.1",port,"");
            }
            Check(drivers.All(d=>d.WorldSequence!=0 && d.WorldSequence==d.WorldBinding.Generation &&
                d.WorldBinding.RawSequence==d.RawSequence) && drivers.Select(d=>d.WorldSequence).Distinct().Count()==players,
                "distinct local generations with shared zero or 64-bit native sequences");
            Action lobby=()=>{foreach(var r in rooms){r.Tick();if(!r.Active)throw new Exception(r.Status());}};
            Wait(()=>rooms.All(r=>r.Joined && r.Selection!=null),lobby);
            foreach(var r in rooms.Skip(1))r.SetReady(1,true);
            Wait(()=>rooms[0].CanStart,lobby);
            if(fault=="town")
            {
                Wait(()=>rooms[1].CanStart,lobby);
                rooms[1].Start(1);
            }
            else rooms[0].Start(1);
            Wait(()=>rooms.All(r=>r.Started),lobby);
            if(fault!=null && fault.StartsWith("claim-",StringComparison.Ordinal))
            {
                ClaimFailure(fault,drivers,rooms);
                return;
            }
            if(fault!=null && fault.StartsWith("schedule-",StringComparison.Ordinal))
            {
                ScheduledFailure(fault,drivers,rooms,dir,identity);
                return;
            }
            for(int i=0;i<players;i++)sessions[i]=new CoopSession(rooms[i],drivers[i],dir,identity,14,4);
            Native.Active=drivers[0];
            Check(sessions[0].OwnsHostLaunch(drivers[0].WorldBinding,rooms[0].Selection,14,4) &&
                !sessions[0].OwnsHostLaunch(drivers[1].WorldBinding,rooms[0].Selection,14,4) &&
                !sessions[1].OwnsHostLaunch(drivers[1].WorldBinding,rooms[1].Selection,14,4) &&
                !sessions[0].OwnsHostLaunch(drivers[0].WorldBinding,rooms[0].Selection,13,4) &&
                !sessions[0].OwnsHostLaunch(drivers[0].WorldBinding,rooms[0].Selection,14,5),
                "only the committed host can attach the matching scheduler");
            Action poll=()=>{
                for(int i=0;i<players;i++)
                {
                    drivers[i].CurrentBoundary=RootBoundary.Initialization;
                    sessions[i].BeforeInitialization();
                    drivers[i].CurrentBoundary=RootBoundary.Simulation;
                }
                foreach(var s in sessions)s.Boundary();
            };
            Check(drivers[0].Started==0,"constructor does not enter native world");
            if(fault=="frame-step")
            {
                drivers[1].LocalSteps=1;
                Abort(sessions[1].Boundary,drivers[1],"early guest step cannot acknowledge a frame");
                Check(drivers[0].Started==0 && File.ReadAllText(sessions[1].TracePath).Contains("guest-early-step"),
                    "lost guest isolation fails before generation");
                return;
            }
            if(fault=="frame-final")
            {
                drivers[0].LastHostPoll=()=>{
                    rooms[1].ReportGuestFrame(14,9);
                    Wait(()=>{
                        try {rooms[0].ConfirmedFrames(14,4);return false;}
                        catch(InvalidOperationException error){return error.Message=="Conflicting guest frame";}
                    },()=>{rooms[1].Tick();rooms[0].Tick();});
                };
                Abort(()=>Wait(()=>false,poll),drivers[0],"late conflict cancels allocation");
                string log=File.ReadAllText(sessions[0].TracePath);
                Check(drivers[0].Started==0 && !sessions[0].WorldSubmitted && drivers[0].Captures==0 &&
                    log.Contains("frames-ready") && log.Contains("guest-frame-conflict") &&
                    log.Contains("host-start-not-submitted"),"conflict after all receipts cannot enter the game");
                return;
            }
            if(fault=="frame-conflict" || fault=="frame-schema")
            {
                // A third player's absent receipt keeps the host in the menu
                // while the first guest sends incompatible information.
                if(fault=="frame-conflict")sessions[1].Boundary();
                rooms[1].ReportGuestFrame(14,9);
                Abort(()=>Wait(()=>false,()=>{rooms[1].Tick();sessions[0].Boundary();}),drivers[0],
                    "incompatible frame prevents creation "+fault);
                Check(drivers[0].Started==0 && !sessions[0].WorldSubmitted &&
                    File.ReadAllText(sessions[0].TracePath).Contains(fault=="frame-conflict"?
                    "guest-frame-conflict":"guest-schema-mismatch"),"diagnosed before map generation "+fault);
                return;
            }
            if(fault=="frame-late")
            {
                sessions[0].Boundary();
                sessions[1].Boundary();
                rooms[1].ReportGuestFrame(14,4);
                Wait(()=>rooms[0].ConfirmedFrames(14,4)>1,()=>{rooms[1].Tick();sessions[0].Boundary();});
                sessions[0].Boundary();
                Check(drivers[0].Started==0 && drivers[0].Captures==0 && !rooms[0].HandedOff &&
                    rooms[0].ConfirmedFrames(14,4)!=rooms[0].PartyRoster,
                    "duplicate receipt cannot substitute for last guest");
                Wait(()=>drivers[0].Started>0,poll);
                sessions[0].Dispose();
                Check(drivers[0].Started==1 && drivers[0].Captures==0 && drivers[2].LocalSteps==0 &&
                    File.ReadAllText(sessions[0].TracePath).Contains("frames-ready"),
                    "first host submission follows the final guest boundary");
                return;
            }
            if(fault=="host-start")
            {
                drivers[0].FailAfterStart=true;
                Abort(()=>Wait(()=>drivers[0].Started>0,poll),drivers[0],"host start failure retains the session for delayed cleanup");
                Check(drivers[0].Started==1 && !sessions[0].ReleaseAfterUnload((IntPtr)200),
                    "startup failure cannot release settings early");
                drivers[0].Unloaded=true;
                Check(!sessions[0].ReleaseAfterUnload(IntPtr.Zero) && sessions[0].ReleaseAfterUnload((IntPtr)200),
                    "startup failure can be cleaned up in the replacement menu");
                return;
            }
            if(fault!=null && fault.StartsWith("prefab-",StringComparison.Ordinal))
            {
                string issue=fault.Substring(7);
                int slot=issue=="kind" || issue=="drift"?0:1;
                drivers[slot].CatalogFault=issue;
                drivers[0].Released=true;
                if(issue=="alias")foreach(var peer in drivers)peer.OpeningBuilding=true;
                bool refused=false;
                try {Wait(()=>sessions.All(s=>s.Running),poll);}
                catch(InvalidDataException error){refused=error.Message=="Invalid local opening prefab";}
                string log=File.ReadAllText(sessions[slot].TracePath);
                bool menu=issue=="missing" || issue=="uncreated" || issue=="shape" || issue=="empty";
                if(menu)Check(drivers[0].Started==0 && drivers[0].Captures==0 && !sessions[0].WorldSubmitted &&
                    !log.Contains("guest-frame-ready"),"broken menu registry prevents host generation "+issue);
                if(issue=="lost")Check(drivers[0].Started==1 && drivers[slot].RegistryQueries==2 &&
                    log.Contains("guest-frame-ready"),"guest reopens registry before submission");
                Check(refused && drivers[slot].Stopped==1 && drivers.All(d=>!d.RegistryOpen) &&
                    drivers[1].Loads==0 && drivers[1].LocalSteps==0 && drivers[1].Replica.Sequence==0 &&
                    log.Contains(menu?"menu-prefabs-failed":"opening-prefabs-failed") && !log.Contains("host-ready") &&
                    !log.Contains("native-load"),"reject local registry before publication or submission "+issue);
                return;
            }
            Wait(()=>drivers[0].Started>0,poll);
            Check(drivers.Sum(d=>d.Started)==1 && drivers[0].Started==1 && drivers[0].Captures==0 &&
                !rooms[0].HandedOff,"only host starts, no capture before job fence");
            Check(!sessions[1].RequestTime(SessionTimeAction.Double),"no speed changes before loading");
            drivers[0].Released=true;
            if(fault!=null && fault.StartsWith("initial-",StringComparison.Ordinal))
            {
                FrozenWallPlay(drivers,sessions,poll,fault);
                return;
            }
            if(fault!=null && fault.StartsWith("speed-",StringComparison.Ordinal))
            {
                NativeSpeed(drivers,sessions,poll,fault.Substring(6));
                return;
            }
            if(fault!=null && fault.StartsWith("timer-",StringComparison.Ordinal))
            {
                SessionSeconds(drivers,sessions,poll,fault.Substring(6));
                return;
            }
            if(fault!=null && fault.StartsWith("opening-magic-",StringComparison.Ordinal))
            {
                CheckOpeningSpells(drivers,sessions,poll,fault.Substring("opening-magic-".Length));
                return;
            }
            if(fault!=null && fault.StartsWith("fog-",StringComparison.Ordinal))
            {
                string issue=fault.Substring(4);
                int slot=issue.StartsWith("guest",StringComparison.Ordinal)?1:0;
                var peer=drivers[slot];
                peer.FogFault=issue;
                drivers[1].Released=true;
                Abort(()=>Wait(()=>sessions.All(s=>s.Running),poll),peer,fault);
                string log=File.ReadAllText(sessions[slot].TracePath);
                string reason=issue=="job"?"fog-dependency":
                    issue=="guest-world" || issue=="guest-enabled"?"fog-system":
                    issue=="guest-alias" || issue=="guest-swap" || issue=="guest-invalid" ||
                    issue=="guest-count" || issue=="guest-stride"?"fog-buffer":issue=="guest-upload"?"fog-upload":
                    issue=="copy"?"fog-copy":issue=="version"?"frozen-drift":
                    issue=="disposed" || issue=="size" || issue=="shape"?"fog-grid":"fog-drift";
                bool late=issue=="late" || issue=="guest-late";
                Check(log.Contains("\"reason\":\""+reason+"\"") && !log.Contains("synchronized-paused") &&
                    !log.Contains("ready-sent") && !log.Contains("all-ready") &&
                    drivers[1].LocalSteps==0 && drivers[1].FogFences==0 && SessionCapture.Open==0 &&
                    drivers.All(d=>d.TownWrites==0),"frozen visibility fail closed "+fault);
                if(reason=="fog-drift")
                    Check(log.Contains("frozen-fog-failed") && log.Contains(late?"\"phase\":\"ready\"":"\"phase\":\"hello\"") &&
                        log.Contains(issue=="guest-mutate"?"\"layer\":\"explored\"":"\"layer\":\"visible\"") &&
                        (late || !log.Contains("hello-sent")),"attribute layer and phase "+fault);
                else if(slot==1)Check(!log.Contains("hello-sent") && peer.FogRefresh==0 &&
                    peer.FogUploads==(issue=="guest-swap" || issue=="guest-upload"?1:0),
                    "no render refresh after "+fault);
                else Check(drivers.All(d=>d.Validated==0 && d.Loads==0) && !log.Contains("host-ready"),
                    "no publication with invalid fog "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("field-",StringComparison.Ordinal))
            {OpenFarm(drivers,sessions,poll,fault);return;}
            if(fault!=null && fault.StartsWith("embark-",StringComparison.Ordinal))
            {
                TrainedPassengers(sessions,drivers,poll,fault.Substring(7));
                return;
            }
            if(fault!=null && fault.StartsWith("loss-",StringComparison.Ordinal))
            {
                CrewLoss(sessions,drivers,poll,fault.Substring(5));
                return;
            }
            if(fault!=null && fault.StartsWith("release-",StringComparison.Ordinal))
            {
                ReleaseCrew(sessions,drivers,poll,fault.Substring(8));
                return;
            }
            if(fault!=null && fault.StartsWith("crew-",StringComparison.Ordinal))
            {
                foreach(var p in drivers)p.OpeningCrew=p.Released=true;
                string issue=fault.Substring(5);
                int side=issue=="orphan" || issue=="reverse" || issue=="version"?0:1;
                var peer=drivers[side];
                peer.CrewFault=issue;
                if(issue.StartsWith("wire-",StringComparison.Ordinal))
                {
                    drivers[0].CrewFault=issue;
                    foreach(var p in drivers)p.OpeningBuilding=issue=="wire-worker";
                    Invalid(()=>Wait(()=>sessions.All(s=>s.Running),poll),fault);
                    var log=File.ReadAllText(sessions[0].TracePath);
                    Check(log.Contains("crew-rejected") && drivers[1].Displays==0 && drivers[1].LocalSteps==0 &&
                        drivers[0].Stopped==1,"reject altered first batch "+issue);
                    return;
                }
                if(issue=="ok")
                {
                    Wait(()=>sessions.All(s=>s.Running),poll);
                    bool intact=drivers[1].Residents==1 && drivers[1].CrewShown==42 && drivers.All(p=>p.CrewReads==2 && !p.CrewAccess && p.Applied==0);
                    foreach(var s in sessions)s.Dispose();
                    Check(intact && drivers[1].LocalSteps==0 && sessions.All(s=>File.ReadAllText(s.TracePath).Contains("crew-buffers-verified")),
                        "both peers confirm local crew links twice without native simulation");
                }
                else
                {
                    if(issue=="orphan")Invalid(()=>Wait(()=>sessions.All(s=>s.Running),poll),fault);
                    else Abort(()=>Wait(()=>sessions.All(s=>s.Running),poll),peer,fault);
                    var log=File.ReadAllText(sessions[side].TracePath);
                    Check(log.Contains(issue=="map"?"opening-missing":issue=="orphan"?"map-crew":"crew-buffer-failed") &&
                        (issue!="late" || peer.CrewReads==2) && drivers.All(p=>p.Applied==0 && p.TownWrites==0) &&
                        drivers[1].LocalSteps==0,"crew conflict blocks launch "+issue);
                }
                return;
            }
            if(fault!=null && fault.StartsWith("orders-",StringComparison.Ordinal))
            {
                string issue=fault.Substring(7);
                foreach(var peer in drivers)
                {
                    peer.OpeningBuilding=peer.Released=true;
                    peer.OpeningOrders=issue!="extra";
                }
                int slot=issue=="group" || issue=="world"?0:1;
                drivers[slot].OrderFault=issue;
                Abort(()=>Wait(()=>sessions.All(s=>s.Running),poll),drivers[slot],fault);
                var log=File.ReadAllText(sessions[slot].TracePath);
                Check(log.Contains("order-buffer-failed") && !log.Contains("town-ready") &&
                    log.Contains(issue=="late"?"\"phase\":\"ready\"":"\"phase\":\"hello\"") &&
                    (issue=="world" || log.Contains(issue=="overflow"?"native-buffer":
                        issue=="target" || issue=="late"?"opening-queue-target":"opening-queue")) &&
                    drivers.All(p=>p.Applied==0 && p.TownWrites==0) && drivers[1].LocalSteps==0,
                    "frozen queue stops before replay "+issue);
                return;
            }
            if(fault!=null && fault.StartsWith("queue-",StringComparison.Ordinal))
            {
                foreach(var p in drivers)p.OpeningBuilding=p.OpeningOrders=p.Released=true;
                string issue=fault.Substring(6);
                int side=issue=="capture"?0:1;
                var peer=drivers[side];
                peer.QueueFault=issue;
                if(issue=="ok")
                {
                    Wait(()=>sessions.All(s=>s.Running),poll);
                    bool intact=peer.PreparedOrders==2 && peer.Loads==1 && peer.LocalSteps==0 &&
                        drivers.All(p=>p.Applied==0 && p.OrderReads==2 && !p.OrderAccess);
                    foreach(var s in sessions)s.Dispose();
                    Check(intact && sessions.All(s=>File.ReadAllText(s.TracePath).Contains("opening-queues-verified")),
                        "shared opening orders do not become new commands");
                }
                else
                {
                    Abort(()=>Wait(()=>sessions.All(s=>s.Running),poll),peer,fault);
                    var log=File.ReadAllText(sessions[side].TracePath);
                    Check(log.Contains("opening-queue") &&
                        drivers[1].Loads==0 && drivers[1].LocalSteps==0 && drivers.All(p=>p.Applied==0) &&
                        (side==0?!log.Contains("host-ready"):peer.PreparedOrders==2 && !log.Contains("native-load")),
                        "no approval of changed queue "+issue);
                }
                return;
            }
            if(fault!=null && fault.StartsWith("hud-",StringComparison.Ordinal))
            {
                var h=drivers[0];var g=drivers[1];
                h.TownTest=g.TownTest=g.Released=true;
                string issue=fault.Substring(4);
                bool later=issue=="wrong";
                if(later)Wait(()=>sessions.All(s=>s.Running),poll);
                g.HudFault=issue;
                if(later)Check(sessions[0].Submit(Build(2,2)),"host build before stale guest stock display");
                Abort(()=>Wait(()=>later?g.Displays>1:sessions.All(s=>s.Running),poll),g,fault);
                string log=File.ReadAllText(sessions[1].TracePath);
                Check(h.HudWrites==0 && g.HudWrites==(later?2:issue=="shape" || issue=="overlap"?0:1) &&
                    g.LocalSteps==0 && g.TownWrites==0 && g.StockDirectories==0 && log.Contains("stock-display-failed") &&
                    log.Contains("\"reason\":\"stock-display\"") && !log.Contains(later?"\"action\":\"town-apply\",\"data\":{\"revision\":2":"town-apply"),
                    "no display receipt or simulation on "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("counts-",StringComparison.Ordinal))
            {
                CountPlay(sessions,drivers,poll,fault.Substring("counts-".Length));
                return;
            }
            if(fault!=null && fault.StartsWith("population-",StringComparison.Ordinal))
            {
                PopulationPlay(sessions,drivers,poll,fault.Substring("population-".Length));
                return;
            }
            if(fault!=null && fault.StartsWith("stock-",StringComparison.Ordinal))
            {
                var h=drivers[0];var g=drivers[1];
                h.TownTest=g.TownTest=g.Released=true;
                string issue=fault.Substring(6);
                bool command=issue=="before" || issue=="after";
                bool passive=issue=="poll";
                if(command || passive)Wait(()=>sessions.All(s=>s.Running),poll);
                h.StockFault=passive?"missing":issue;
                if(command)Check(sessions[1].Submit(Build(2,2)),"guest request before stock replacement");
                Abort(()=>Wait(()=>passive?g.UiRevision>1:command?g.Results.Count!=0:sessions.All(s=>s.Running),poll),h,fault);
                string log=File.ReadAllText(sessions[0].TracePath);
                string phase=command || passive?issue:"publish";
                Check(log.Contains("stock-failed") && log.Contains("\"phase\":\""+phase+"\"") &&
                    log.Contains(issue=="wrong-type"?"stock-component":"stock-binding") && h.StockSlot==-1 &&
                    h.TownWrites==(issue=="after"?1:0) && g.TownWrites==0 && g.Results.Count==0 &&
                    g.StockDirectories==0 && g.LocalSteps==0 && g.Displays==(command || passive?1:0),
                    "no success, retry or independent balance on "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("visual-",StringComparison.Ordinal))
            {
                string issue=fault.Substring(7);
                int side=issue=="disabled" || issue=="height" || issue=="timer" || issue=="late"?1:0;
                foreach(var d in drivers)d.OpeningBuilding=true;
                var peer=drivers[side];
                peer.VisualFault=issue;
                drivers[1].Released=true;
                Abort(()=>Wait(()=>sessions.All(s=>s.Running),poll),peer,fault);
                string log=File.ReadAllText(sessions[side].TracePath);
                Check(drivers[1].LocalSteps==0 && drivers.All(d=>d.TownWrites==0) &&
                    (side==0?drivers[1].Loads==0 && !log.Contains("host-ready") &&
                        log.Contains("opening-bar") && log.Contains("capture-visual-failed"):
                    log.Contains("opening-display") && !log.Contains("ready-sent") &&
                        (issue=="late"?log.Contains("hello-sent"):!log.Contains("hello-sent"))),
                    "stop before publication or Ready on visual mismatch "+issue);
                return;
            }
            if(fault=="lost-registration")
            {
                drivers[1].Released=true;
                Wait(()=>sessions.All(x=>x.Running),poll);
                var guest=drivers[1];
                var old=guest.OpeningActors;
                guest.OpeningActors=null;
                Abort(poll,guest,"lost local registration after both ready");
                DeniedSchedule(()=>old.UnitToken(42),"previous directory unavailable after unload");
                Check(guest.Applied==0 && guest.LocalSteps==0 && guest.IndexItems==null,
                    "no input or simulation after losing the local actor map");
                return;
            }
            if(fault=="host-registration" || fault=="guest-registration")
            {
                int slot=fault=="host-registration"?0:1;
                var peer=drivers[slot];
                drivers[1].Released=peer.IgnoreActors=true;
                Abort(()=>Wait(()=>sessions[slot].Running,poll),peer,fault);
                var log=File.ReadAllText(sessions[slot].TracePath);
                Check(peer.ActorRegistrations==1 && peer.OpeningActors==null && peer.IndexItems==null &&
                    peer.TimeChanges==0 && drivers[1].LocalSteps==0 && log.Contains("opening-registration") &&
                    !log.Contains("local-confirmed"),"refused actor directory prevents confirmation "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("index-",StringComparison.Ordinal))
            {
                foreach(var d in drivers)d.OpeningBuilding=true;
                var guest=drivers[1];
                guest.IndexFault=fault.Substring(6);
                guest.Released=true;
                Abort(()=>Wait(()=>sessions[1].Running,poll),guest,fault);
                string log=File.ReadAllText(sessions[1].TracePath);
                Check(guest.IndexItems==null && guest.LocalSteps==0 && guest.World.Starts==0 &&
                    log.Contains("opening-index") && !log.Contains("opening-index-bound") && !log.Contains("hello-sent"),
                    "no Hello or retained array after "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("entity-",StringComparison.Ordinal))
            {
                foreach(var d in drivers)d.OpeningBuilding=true;
                var guest=drivers[1];
                guest.OpeningFault=fault.Substring("entity-".Length);
                guest.Released=true;
                Abort(()=>Wait(()=>sessions[1].Running,poll),guest,fault);
                var log=File.ReadAllText(sessions[1].TracePath);
                string reason=guest.OpeningFault=="missing"?"opening-missing":
                    guest.OpeningFault=="component"?"opening-component":
                    (guest.OpeningFault=="kind" || guest.OpeningFault=="template")?"opening-kind":
                    guest.OpeningFault=="enemy"?"opening-faction":
                    guest.OpeningFault=="prefab"?"opening-prefab":
                    guest.OpeningFault=="parent"?"opening-parent":"opening-binding";
                Check(guest.LocalSteps==0 && guest.World.Starts==0 && guest.Displays==0 &&
                    !log.Contains("hello-sent") && (guest.OpeningFault=="wrong-box"?
                    log.Contains("frozen-unit-failed"):log.Contains(reason)),
                    "reject stale or mismatched ECS mapping before Hello "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("building-",StringComparison.Ordinal))
            {
                foreach(var d in drivers)d.OpeningBuilding=true;
                bool host=fault=="building-pair" || fault=="building-host" || fault=="building-wire";
                int slot=host?0:1;
                var peer=drivers[slot];
                peer.RefuseBuilding=fault=="building-catalog" || fault=="building-host";
                peer.BuildingFault=fault.Substring("building-".Length);
                drivers[1].Released=true;
                Action attempt=()=>Wait(()=>sessions.All(s=>s.Running),poll);
                if(peer.RefuseBuilding || fault=="building-pair")Invalid(attempt,fault);
                else Abort(attempt,peer,fault);
                string log=File.ReadAllText(sessions[slot].TracePath);
                string reason=peer.RefuseBuilding?"building-catalog":fault=="building-pair"?"map-building-state":"building-drift";
                Check(log.Contains("\"reason\":\""+reason+"\"") && drivers[1].LocalSteps==0 &&
                    (peer.RefuseBuilding || fault=="building-pair" || log.Contains("frozen-building-failed")) &&
                    drivers[1].Displays==(fault=="building-display-change"?1:0) && drivers.All(d=>d.TownWrites==0) &&
                    !log.Contains("town-ready") &&
                    (fault!="building-display-change" || log.Contains("\"phase\":\"display\"")) &&
                    (!peer.RefuseBuilding || (drivers[1].Loads==0 && drivers[1].Readbacks==0)) &&
                    (fault!="building-late" || log.Contains("\"phase\":\"ready\"")) &&
                    (fault!="building-wire" || log.Contains("\"phase\":\"town\"")),
                    "no town writes, local repair or simulation after "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("host-map-",StringComparison.Ordinal))
            {
                var h=drivers[0];
                h.OpeningBuilding=true;
                h.SaveFault=fault.Substring("host-map-".Length);
                Invalid(poll,"reject bad host mapping "+fault);
                string log=File.ReadAllText(sessions[0].TracePath);
                string reason=h.SaveFault=="retired"?"capture-encoded-drift":
                    h.SaveFault=="missing-list"?"capture-missing-farms":
                    h.SaveFault=="missing"?"capture-directory":"capture-mapping";
                Check(log.Contains(reason) && !log.Contains("host-map-verified") && !log.Contains("stage-pair") &&
                    h.Captures==(h.SaveFault=="retired"?1:0) && h.Stopped==1 && SessionCapture.Open==0 &&
                    drivers.All(d=>d.Validated==0 && d.Loads==0 && d.ActorRegistrations==0 && d.TownWrites==0) &&
                    drivers[1].LocalSteps==0,"no publication or guest load on bad host mapping "+fault);
                return;
            }
            if(fault=="explored" || fault=="unit-pair" || fault=="terrain")
            {
                drivers[0].WrongExplored=fault=="explored";
                drivers[0].WrongBaseline=fault=="unit-pair";
                drivers[0].WrongTerrain=fault=="terrain";
                Invalid(poll,"host rejects a different frozen baseline before publication "+fault);
                Check(drivers.All(d=>d.Validated==0 && d.Loads==0) && SessionCapture.Open==0,
                    "no guest load or leaked capture on conflicting baseline");
                var failure=File.ReadAllText(sessions[0].TracePath);
                Check(!failure.Contains("host-ready") && (fault=="terrain"?
                    failure.Contains("map-preflight-failed") && failure.Contains("map-grid-size") &&
                    failure.Contains("\"Key\":6"):failure.Contains(fault=="explored"?"map-fog":"map-unit-state")),
                    "specific pre-publication diagnostics "+fault);
                return;
            }
            if(fault=="capture" || fault=="contract" || fault=="zero" || fault=="manager" || fault=="drain")
            {
                if(fault=="manager")drivers[0].ForeignManager=true;
                if(fault=="drain")drivers[0].ChangeAtDrain=true;
                if(fault=="capture")drivers[0].DriftInCapture=true;
                if(fault=="contract")drivers[0].CaptureContractVerified=false;
                if(fault=="zero")drivers[0].Generation=0;
                Abort(poll,drivers[0],"host rejects "+fault+" before publication");
                Check(drivers.All(d=>d.Validated==0) && SessionCapture.Open==0,"no early publication or leaked capture");
                return;
            }
            if(fault=="input")
            {
                drivers[1].World.InputFiltered=false;
                Abort(()=>Wait(()=>drivers[1].Received!=null,poll),drivers[1],"input barrier required before loading");
                Check(drivers[1].Received==null,"never called loader");
                return;
            }
            if(fault=="schema" || fault=="decoder" || fault=="partial" || fault=="drop")
            {
                drivers[1].WrongSchema=fault=="schema";
                drivers[1].DecoderVerified=fault!="decoder";
                drivers[1].Partial=fault=="partial";
                drivers[1].DropIsolation=fault=="drop";
                Action attempt=()=>Wait(()=>drivers[1].Loads!=0,poll);
                if(fault=="partial")Invalid(attempt,"partial materialization rejected before native load");
                else Abort(attempt,drivers[1],"native load blocked "+fault);
                Check(drivers[1].Loads==0 && drivers[1].Stopped==1 && !sessions[1].Running,
                    "no scene submission after "+fault);
                return;
            }
            drivers[1].CorruptDuringPrepare=fault=="mutate-visual";
            Wait(()=>drivers.Skip(1).All(d=>d.Received!=null),poll);
            Check(drivers[0].Captures==1 && drivers[0].Readbacks==0 && drivers.All(d=>d.Validated==1) &&
                drivers.Skip(1).All(d=>d.Started==0 && d.Received!=null && d.Readbacks==1),
                "one frozen capture and guest-only verified reconstruction and load");
            if(fault=="unit-health" || fault=="unit-position" || fault=="mutate-visual")
            {
                var guest=drivers[1];
                guest.Released=true;
                if(fault=="unit-health")guest.Hp-=1;
                if(fault=="unit-position")guest.Position+=0.125f;
                Abort(()=>Wait(()=>sessions[1].Running,poll),guest,"guest rejects frozen state mismatch "+fault);
                string log=File.ReadAllText(sessions[1].TracePath);
                Check(guest.World.Starts==0 && guest.Writes==0 && guest.LocalSteps==0 && !sessions[0].Running &&
                    log.Contains("frozen-unit-failed") && !log.Contains("hello-sent") &&
                    log.Contains(fault=="unit-health"?"unit-health-drift":"unit-position-drift"),
                    "no Hello or local repair on mismatch "+fault);
                return;
            }
            if(fault=="root" || fault=="loader" || fault=="baseline" || fault=="cross-step")
            {
                var guest=drivers[1];
                guest.Released=true;
                if(fault=="root")Abort(sessions[1].BeforeInitialization,guest,"loader requires initialization fence");
                else
                {
                    if(fault=="loader")guest.World.Load=c=>{throw new InvalidOperationException("private-guest-data");};
                    if(fault=="baseline")guest.World.Apply=()=>{throw new InvalidOperationException("private-guest-data");};
                    if(fault=="cross-step")guest.World.Load=c=>{guest.LocalSteps++;guest.LoadActors(c);};
                    Abort(poll,guest,"isolated root failure "+fault);
                }
                string log=File.ReadAllText(sessions[1].TracePath);
                Check(guest.TimeChanges==0 && guest.World.Starts==0 && !sessions[0].Running &&
                    log.Contains("\"action\":\"failure\"") && !log.Contains("private-guest-data") &&
                    log.Contains(fault=="baseline"?"apply-baseline":"loader-enter"),"protected pre-hello failure "+fault);
                return;
            }
            if(fault=="generation" || fault=="raw" || fault=="swap" || fault=="guard" || fault=="guest" || fault=="pause")
            {
                if(fault=="generation"){drivers[0].Generation++;Abort(poll,drivers[0],"host world replaced during transfer");}
                if(fault=="raw"){drivers[0].RawSequence++;Abort(poll,drivers[0],"reject native sequence drift with unchanged local generation");}
                if(fault=="swap"){drivers[0].Pointer=(IntPtr)90;Abort(poll,drivers[0],"reject different world with identical native sequence zero");}
                if(fault=="guard"){drivers[1].World.UnmanagedHookReady=false;Abort(poll,drivers[1],"lost unmanaged hook while loading");}
                if(fault=="guest"){drivers[1].Released=true;drivers[1].Tick++;Abort(poll,drivers[1],"guest at wrong logical frame");}
                if(fault=="pause")
                {
                    drivers[1].DriftOnPause=drivers[1].Released=true;
                    Abort(()=>Wait(()=>sessions[1].Running,poll),drivers[1],"initial pause may not advance the replica");
                }
                Check(!sessions[1].Running,"no guest play on failure");
                return;
            }
            for(int i=1;i<players-1;i++)drivers[i].Released=true;
            for(int i=0;i<15;i++){poll();Thread.Sleep(4);}
            Check(drivers.Take(players-1).All(d=>d.TimeChanges==1) && drivers.Last().TimeChanges==0 &&
                sessions.All(s=>!s.Running),"each bound world pauses locally, slow last guest holds full party frozen");
            Check(drivers.Skip(1).All(d=>d.World.Starts==0 && !d.World.Systems.Any(d.Replica.AllowUpdate)),
                "native start and even allowed guest systems wait for party");
            if(fault=="waiting")
            {
                drivers[1].Tick++;
                Abort(poll,drivers[1],"confirmed guest drift while last player is loading");
                return;
            }
            drivers.Last().Released=true;
            if(fault=="host-drift")
            {
                drivers[0].Hp-=2;
                Abort(()=>Wait(()=>sessions[0].Running,poll),drivers[0],"host health drift after Hello");
                string log=File.ReadAllText(sessions[0].TracePath);
                Check(log.Contains("hello-sent") && log.Contains("unit-health-drift") &&
                    !log.Contains("all-ready") && !sessions[1].Running,"no initial time state on changed host");
                return;
            }
            if(fault=="start")
            {
                drivers[1].ChangeOnStart=true;
                Abort(()=>Wait(()=>sessions[1].Running,poll),drivers[1],"changed unit faction on deferred start blocks Ready");
                Check(!sessions[0].Running,"host cannot start after failed final replica check");
                return;
            }
            Wait(()=>sessions.All(s=>s.Running),poll);
            Check(sessions.All(s=>s.TimeState.Paused) && drivers.All(d=>d.TimeChanges==1),"clock initialized once on original sockets");
            Check(drivers.All(d=>d.Jobs==(d.Host?2:1)) && drivers.Skip(1).All(d=>d.Loads==1) &&
                drivers.All(d=>d.WorldBinding.Root.Value==d.Pointer) && drivers.All(d=>d.IndexItems!=null && d.IndexItems.Length==(d.OpeningBuilding?2:1)) &&
                drivers.All(d=>d.TimeSetters==1) &&
                Native.Pins-Native.ComponentPins==4*players+3*(players-1)+drivers[0].PagePins+drivers.Sum(d=>d.TransformSetters+d.BarSetters+d.UnitFogSetters) && drivers[0].PagePins<=1 &&
                drivers.Skip(1).All(d=>d.FogUploads==2 && d.FogRefresh==1 && d.FogReads==2 &&
                    d.RenderExplored.SequenceEqual(drivers[0].Explored) && d.RenderVisible.SequenceEqual(drivers[0].Visible)) &&
                drivers[0].StockDisposals==6 && drivers[0].StockSlot==-1 && drivers[0].StockCopies>=6 &&
                drivers.Skip(1).All(d=>d.StockDirectories==0) &&
                drivers.All(d=>d.ClockClosed==1 && !d.ClockOpen) && drivers.Skip(1).All(d=>d.ClockReads==2) &&
                Native.ComponentPins<=7+8+players*(24+1+NativeBattle.SkillComponents.Length)+(players-1) /* ObjectId per peer, LinkedEntityGroup per guest */,
                "one world, clock singleton, clock setter and one entity array per peer, one job drain, one load, disabled fog system and two matched buffers per guest");
            if(fault!=null && fault.StartsWith("running-",StringComparison.Ordinal))
            {
                int i=fault.StartsWith("running-host-",StringComparison.Ordinal)?0:1;
                var d=drivers[i];
                var s=sessions[i];
                int reads=d.GameReads;
                var steps=d.LocalSteps;
                s.Boundary();
                Check(reads>0 && d.GameReads==reads && !d.GameQuery,"unchanged world reuses marker "+fault);
                ++d.Version;
                s.Boundary();
                Check(d.GameReads==reads+1 && !d.GameQuery,"structural change verifies active world "+fault);
                Check(s.RequestTime(SessionTimeAction.Resume),"queue input before loss "+fault);
                d.GameFault=fault.Split('-')[2];
                if(d.GameFault=="retired")d.Unloaded=true;
                else ++d.Version;
                Abort(s.Boundary,d,fault);
                Check(!s.Running && d.TimeChanges==1 && d.LocalSteps==steps && !d.GameQuery &&
                    File.ReadAllText(s.TracePath).Contains("running-world-lost"),
                    "never resume or write to a retired game "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("birth-",StringComparison.Ordinal))
            {
                var h=drivers[0];var g=drivers[1];
                int slot=fault.Contains("host")?0:1;
                var problem=drivers[slot];
                string issue=fault.Split('-')[2];
                bool creation=issue=="template" || issue=="instantiate" || issue=="alias" || issue=="shared" || issue=="outside" || issue=="array";
                if(creation)g.LiveBars=true;
                problem.BirthFault=issue;
                h.Born=true;
                Abort(()=>Wait(()=>g.EnemySamples>0,poll),problem,fault);
                var log=File.ReadAllText(sessions[slot].TracePath);
                Check(log.Contains(creation?"spawn-create-failed":issue=="pose"?"transform-failed":"spawn-native-mismatch") &&
                    (issue!="swapped" || g.SpawnReads==1 && log.Contains("stale-combat-entity") &&
                        g.TransformWrites==g.Displayed && !g.TransformReady) &&
                    !log.Contains("spawn-ack-queued") && g.BirthPoses==0 && g.LocalSteps==0 &&
                    (slot==0 || creation?!g.Enemy:g.Enemy) &&
                    (!creation || g.Instances==(issue=="template"?0:1) && g.SpawnFences==1),"no acknowledgement before native identity and initial pose "+fault);
                return;
            }
            if(fault=="passive-sites" || fault=="passive-site-drift")
            {
                PassiveSites(sessions,drivers,poll,fault);
                return;
            }
            if(fault!=null && fault.StartsWith("site-change-",StringComparison.Ordinal))
            {
                var h=drivers[0];var g=drivers[1];
                h.TownTest=g.TownTest=true;
                ulong id=Issue(sessions,drivers,poll,1,Build(7,2),ResultCode.Committed).Created.Single();
                Wait(()=>g.UiRevision==2,poll);
                g.SiteFault=fault.Substring("site-change-".Length);
                h.Buildings[id].State.Health=175;
                h.Finish(id);
                Abort(()=>Wait(()=>g.UiRevision>2,poll),g,fault);
                string log=File.ReadAllText(sessions[1].TracePath);
                Check(log.Contains("construction-health-failed") &&
                    !log.Contains("\"action\":\"town-apply\",\"data\":{\"revision\":3,") &&
                    h.TownWrites==1 && g.SiteHpWrites==(g.SiteFault=="moved"?1:2) && g.SiteInstances==1 &&
                    g.LocalSteps==0 && g.TownWrites==0,"failed health readback blocks receipt "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("host-site-",StringComparison.Ordinal))
            {
                var h=drivers[0];var g=drivers[1];
                h.TownTest=g.TownTest=true;
                h.SiteFault=fault.Substring("host-site-".Length);
                Check(sessions[1].Submit(Build(7,2)),"guest builds before host readback "+fault);
                Abort(()=>Wait(()=>g.UiRevision>1,poll),h,fault);
                var log=File.ReadAllText(sessions[0].TracePath);
                Check(h.TownWrites==1 && h.SiteDrains==1 && h.ReadingBuilding==0 && g.SiteInstances==0 &&
                    g.UiRevision==1 && g.Stock[1]==50 && g.Results.Count==0 &&
                    log.Contains("construction-capture-failed") && !log.Contains("construction-captured"),
                    "no replay or partial publication on invalid host construction "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("quote-",StringComparison.Ordinal))
            {
                var h=drivers[0];var g=drivers[1];
                h.TownTest=g.TownTest=true;
                bool remove=fault=="quote-refund";
                ulong id=0;
                if(remove)
                {
                    id=Issue(sessions,drivers,poll,0,Build(3,3),ResultCode.Committed).Created.Single();
                    Wait(()=>g.UiRevision==2,poll);
                }
                int quotes=h.Quotes,writes=h.TownWrites,replies=h.Results.Count;
                ulong before=g.UiRevision;
                h.SiteFault=fault;
                int sender=fault=="quote-charge"?0:1;
                Check(sessions[sender].Submit(remove?Remove(id):Build(3,3)),"confirm site before "+fault);
                Abort(()=>Wait(()=>g.UiRevision>before || h.Results.Count!=replies || g.Results.Count!=0,poll),h,fault);
                string report=File.ReadAllText(sessions[0].TracePath);
                Check(report.Contains("construction-quote-changed") && report.Contains("\"reason\":\"site-quote\"") &&
                    report.Contains(fault=="quote-ledger"?"\"amount\":false":"\"amount\":true") &&
                    !report.Contains("\"action\":\"town-publish\",\"data\":{\"revision\":"+(before+1)+",") &&
                    h.Quotes==quotes+1 && h.TownWrites==writes && h.Results.Count==replies &&
                    g.UiRevision==before && g.Results.Count==0 && g.TownWrites==0 && g.LocalSteps==0 &&
                    g.Stock[1]==(remove?20:50) && g.Buildings.Count==(remove?1:0),
                    "no second debit, refund, town revision or receipt "+fault);
                return;
            }
            if(fault=="wrong-id" || fault=="no-delete")
            {
                var h=drivers[0];var g=drivers[1];
                h.TownTest=g.TownTest=true;
                bool remove=fault=="no-delete";
                ulong id=0;
                if(remove)
                {
                    id=Issue(sessions,drivers,poll,0,Build(3,3),ResultCode.Committed).Created.Single();
                    Wait(()=>g.UiRevision==2,poll);
                }
                h.SiteFault=fault;
                ulong before=g.UiRevision;
                Check(sessions[1].Submit(remove?Remove(id):Build(3,3)),"guest issues order before "+fault);
                Abort(()=>Wait(()=>g.UiRevision>before,poll),h,fault);
                string report=File.ReadAllText(sessions[0].TracePath);
                Check(report.Contains(remove?"removal-unconfirmed":"construction-unbound") &&
                    !report.Contains("\"action\":\"town-publish\",\"data\":{\"revision\":"+(before+1)+",") &&
                    h.TownWrites==(remove?2:1) && g.Results.Count==0 && g.UiRevision==before &&
                    g.Stock[1]==(remove?20:50) && g.Buildings.Count==(remove?1:0) && g.TownWrites==0,
                    "inconsistent building result rejected before publication or reply "+fault);
                return;
            }
            if(fault=="host-removal-live" || fault=="host-removal-delayed" || fault=="host-removal-requested")
            {
                var h=drivers[0];var g=drivers[1];
                h.TownTest=g.TownTest=true;
                ulong id=Issue(sessions,drivers,poll,0,Build(4,1),ResultCode.Committed).Created.Single();
                Wait(()=>g.UiRevision==2,poll);
                h.SiteFault=fault.Substring("host-removal-".Length);
                Check(sessions[1].Submit(Remove(id)),"guest removes indexed host construction "+fault);
                if(h.SiteFault!="delayed")
                {
                    Abort(()=>Wait(()=>g.UiRevision>2,poll),h,fault);
                    Check(h.TownWrites==2 && h.SiteIndexReads==1 && h.SiteBoxToken==0 &&
                        g.SiteDeletes==0 && g.UiRevision==2 && g.Stock[1]==20 && g.Results.Count==0 &&
                        File.ReadAllText(sessions[0].TracePath).Contains("construction-retire-failed"),
                        "lost host registration cannot confirm a still-live demolition or refund");
                }
                else
                {
                    Wait(()=>g.UiRevision==3,poll);
                    Check(h.SiteIndexReads==1 && h.SiteBoxToken==0 && g.SiteDeletes==1 && g.Stock[1]==50 &&
                        g.TownWrites==0 && g.LocalSteps==0,"original delayed destroy permits one confirmed removal");
                }
                return;
            }
            if(fault!=null && fault.StartsWith("remove-site-",StringComparison.Ordinal))
            {
                var h=drivers[0];var g=drivers[1];
                h.TownTest=g.TownTest=true;
                ulong id=Issue(sessions,drivers,poll,1,Build(7,2),ResultCode.Committed).Created.Single();
                Wait(()=>g.UiRevision==2,poll);
                g.SiteFault=fault.Substring("remove-site-".Length);
                Check(sessions[0].Submit(Remove(id)),"other player cancels site "+fault);
                if(g.SiteFault=="linked")
                {
                    Wait(()=>g.UiRevision==3,poll);
                    Check(g.ReplicaSites.Count==0 && g.SiteDeletes==0 && g.SiteDetaches==0 && g.SiteReads==1 &&
                        h.TownWrites==2 && g.Stock[1]==50 && g.LocalSteps==0,"linked group left to presentation");
                    return;
                }
                Abort(()=>Wait(()=>g.UiRevision>2,poll),g,fault);
                string log=File.ReadAllText(sessions[1].TracePath);
                Check(log.Contains(g.SiteFault=="linked-retained"?"construction-still-bound":"construction-remove-failed") &&
                    !log.Contains("construction-removed") && !log.Contains("\"action\":\"town-apply\",\"data\":{\"revision\":3,") &&
                    h.TownWrites==2 && h.Stock[1]==50 && g.TownWrites==0 && g.LocalSteps==0 &&
                    g.SiteDeletes==(g.SiteFault=="survives"?1:0) && g.SiteReads==1,
                    "no second deletion, refund or stale confirmation "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("site-",StringComparison.Ordinal))
            {
                var h=drivers[0];var g=drivers[1];
                h.TownTest=g.TownTest=true;
                g.SiteFault=fault.Substring(5);
                Check(sessions[1].Submit(Build(7,2)),"guest starts placement "+fault);
                Abort(()=>Wait(()=>g.UiRevision>1,poll),g,fault);
                string log=File.ReadAllText(sessions[1].TracePath);
                Check(log.Contains("construction-place-failed") && !log.Contains("construction-placed") &&
                    h.TownWrites==1 && h.Stock[1]==20 && g.TownWrites==0 && g.LocalSteps==0 &&
                    g.UiRevision==1 && g.ReplicaSites.Count==0 && g.SiteBindings==(g.SiteFault=="register"?1:0),
                    "no partial site, retry or guest debit "+fault);
                return;
            }
            if(fault=="scan-hidden" || fault=="scan-bound")
            {
                var h=drivers[0];var g=drivers[1];
                h.Born=true;
                Check(sessions[1].RequestTime(SessionTimeAction.Resume),"resume before host removal scan");
                Wait(()=>g.EnemySamples>0,poll);
                h.FilteredEnemy=true;
                ++h.UnitRevision;
                Wait(()=>h.LastUnitScan==h.UnitRevision,poll);
                Check(h.Enemy && g.Enemy && g.Removals==0 && h.GoneChecks==0,
                    "a live entity excluded from the query is not a death");
                h.DiscoveryIssue=fault=="scan-bound"?"bound":null;
                h.Dead=true;
                if(fault=="scan-bound")
                {
                    Abort(()=>Wait(()=>g.Removals!=0,poll),h,fault);
                    string log=File.ReadAllText(sessions[0].TracePath);
                    Check(log.Contains("unit-retirement-stale") && log.Contains("host-discovery-failed") &&
                        h.GoneChecks==1 && g.Removals==0 && g.Enemy,"lost root with stale registration does not delete the replica");
                }
                else
                {
                    Wait(()=>g.Removals==1,poll);
                    h.DelayedEnemyNotice=true;
                    Wait(()=>!h.DelayedEnemyNotice,poll);
                    Check(!h.Enemy && !g.Enemy && h.GoneChecks==1 && g.RemovalRequests==1 && g.LocalSteps==0 &&
                        g.VisualDeletes==1 && g.VisualDestroyed && g.DetachOnly &&
                        sessions.All(s=>s.Running),"one terminal removal despite a late original event");
                }
                return;
            }
            if(fault!=null && fault.StartsWith("discover-",StringComparison.Ordinal))
            {
                var h=drivers[0];var g=drivers[1];
                Wait(()=>h.UnitScans==1,poll);
                string issue=h.DiscoveryIssue=fault.Substring(9);
                h.Born=true;
                Abort(()=>Wait(()=>g.Births>0,poll),h,fault);
                var log=File.ReadAllText(sessions[0].TracePath);
                Check(log.Contains("host-discovery-failed") && log.Contains(issue=="drift"?"unit-query-changed":
                    issue=="incomplete"?"unit-incomplete":"unit-registration") &&
                    h.Discovered==(issue=="reused"?1:0) && !h.UnitScan && !h.InQuery && !h.InArray &&
                    !log.Contains("\"action\":\"spawn\"") && !g.Enemy && g.BirthPoses==0 && g.LocalSteps==0,
                    "no notification or leaked temporary on failed host discovery "+issue);
                return;
            }
            if(fault=="retire-relinked" || fault=="retire-orphan")
            {
                var h=drivers[0];var g=drivers[1];
                h.LiveBars=g.LiveBars=true;
                h.Born=true;
                Check(sessions[1].RequestTime(SessionTimeAction.Resume),"resume before retiring linked bar");
                Wait(()=>g.EnemySamples>0,poll);
                g.BirthFault=fault.Substring(7);
                h.Dead=true;
                Abort(()=>Wait(()=>g.Removals>0,poll),g,fault);
                string log=File.ReadAllText(sessions[1].TracePath);
                bool orphan=fault=="retire-orphan";
                Check(log.Contains("unit-retire-failed") && log.Contains(orphan?"unit-retire-bar-live":"unit-retire-group") &&
                    g.DetachOnly && g.RemovalRequests==1 && g.VisualDestroyed==orphan && !g.BarDestroyed &&
                    g.VisualDeletes==(orphan?1:0) && g.LinkedReads==3 && !g.LinkedRead && g.LocalSteps==0,
                    "no foreign child deletion or second destroy on remaining bar "+fault);
                return;
            }
            if(fault=="retire-regroup" || fault=="retire-drift" || fault=="retire-survives" || fault=="retire-linked")
            {
                var h=drivers[0];var g=drivers[1];
                if(fault=="retire-linked")g.BirthFault="linked";
                h.Born=true;
                Check(sessions[1].RequestTime(SessionTimeAction.Resume),"resume before retirement failure");
                Wait(()=>g.EnemySamples>0,poll);
                g.BirthFault=fault.Substring(7);
                h.Dead=true;
                Abort(()=>Wait(()=>g.Removals>0,poll),g,fault);
                string log=File.ReadAllText(sessions[1].TracePath);
                bool attempted=fault=="retire-survives";
                Check(log.Contains("unit-retire-failed") &&
                    log.Contains(attempted || fault=="retire-linked"?"unit-retire-live":"unit-retire-root") &&
                    g.DetachOnly==(fault!="retire-linked") && g.RemovalRequests==1 && !g.VisualDestroyed &&
                    g.VisualDeletes==(attempted?1:0) && g.LocalSteps==0,
                    "retirement stops without deleting an unverified group or retrying "+fault);
                return;
            }
            if(fault=="retire-bound" || fault=="retire-wrong")
            {
                var h=drivers[0];var g=drivers[1];
                h.Born=true;
                Check(sessions[1].RequestTime(SessionTimeAction.Resume),"resume before retirement");
                Wait(()=>g.EnemySamples>0,poll);
                bool retained=fault=="retire-bound";
                g.BirthFault=retained?"retained":"wrong";
                h.Dead=true;
                Abort(()=>Wait(()=>g.Removals>0,poll),g,fault);
                string log=File.ReadAllText(sessions[1].TracePath);
                Check(log.Contains("unit-retire-failed") && log.Contains(retained?"unit-retire-bound":"unit-retire-root") &&
                    g.RemovalRequests==(retained?1:0) && g.Removals==0 && g.LocalSteps==0,
                    "no wrong or repeated removal "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("unitfog-",StringComparison.Ordinal))
            {
                var h=drivers[0];var g=drivers[1];
                string issue=fault.Substring(8);
                bool hostFault=issue=="missing" || issue=="range";
                if(hostFault)h.UnitFogIssue=issue;
                else g.UnitFogIssue=issue;
                h.UnitFog=.75f;
                h.Born=true;
                Check(sessions[1].RequestTime(SessionTimeAction.Resume),"resume before enemy arrives");
                if(issue=="ok")
                {
                    Wait(()=>g.EnemySamples>=2,poll);
                    Check(g.UnitFog==.75f && g.UnitFogWrites==1 && h.UnitFogWrites==0 &&
                        g.UnitFogSetters==1 && g.LocalSteps==0,"spawn before motion and unchanged visibility");
                    h.UnitFog=.125f;
                    h.Sample=1;
                    Wait(()=>g.UnitFog==.125f,poll);
                    Check(g.UnitFogWrites==2 && g.LocalSteps==0 && g.UnitFogSetters==1,
                        "live enemy visibility from the original component");
                }
                else
                {
                    int slot=hostFault?0:1;
                    Abort(()=>Wait(()=>g.EnemySamples>0,poll),drivers[slot],fault);
                    string log=File.ReadAllText(sessions[slot].TracePath);
                    Check(log.Contains(issue=="missing"?"missing-fog":issue=="ignored"?"unit-fog-readback":
                        issue=="drift"?"stale-combat-entity":"unit-fog") && h.UnitFogWrites==0 &&
                        g.UnitFogWrites==(issue=="drift" || issue=="ignored"?1:0) && g.LocalSteps==0 &&
                        g.EnemySamples==0 && (!hostFault || !g.Enemy),"no play after invalid enemy visibility "+issue);
                }
                return;
            }
            // Drain the initial paused sample before attributing a display to a live update.
            if(fault!=null && (fault.StartsWith("bar-",StringComparison.Ordinal) || fault.StartsWith("pose-",StringComparison.Ordinal) ||
                fault.StartsWith("hp-",StringComparison.Ordinal)))
                Wait(()=>drivers[1].Displayed>0,poll);
            if(fault!=null && fault.StartsWith("hp-",StringComparison.Ordinal))
            {
                var h=drivers[0];var g=drivers[1];
                int prior=g.Displayed;
                g.HealthFault=fault.Substring(3);
                h.Hp=50;h.Position=14;h.Sample=1;
                Check(sessions[1].RequestTime(SessionTimeAction.Resume),"resume before replica health fault");
                Abort(()=>Wait(()=>g.Displayed>prior,poll),g,fault);
                string log=File.ReadAllText(sessions[1].TracePath);
                Check(log.Contains(g.HealthFault=="drift"?"stale-combat-entity":
                    g.HealthFault=="missing"?"unit-health-missing":"unit-health-readback") &&
                    log.Contains("unit-health-failed") &&
                    h.HealthWrites==0 && g.HealthWrites==(g.HealthFault=="missing"?0:1) &&
                    g.Displayed==prior && g.LocalSteps==0 && g.BarWrites==0,"stop before publishing unsafe health "+fault);
                return;
            }
            if(fault!=null && fault.StartsWith("bar-",StringComparison.Ordinal))
            {
                var h=drivers[0];var g=drivers[1];
                string issue=fault.Substring(4);
                bool hostFault=issue=="host";
                h.LiveBars=g.LiveBars=true;
                if(hostFault)h.BarFault="range";else g.BarFault=issue;
                h.Hp=50;h.Position=14;h.Sample=1;
                int prior=g.Displayed;
                Check(sessions[1].RequestTime(SessionTimeAction.Resume),"resume before native bar sample");
                if(issue=="ok" || issue=="absent")
                {
                    Wait(()=>g.Hp==50,poll);
                    h.Position=17;h.Sample=2;
                    Wait(()=>g.Position==17,poll);
                    foreach(var s in sessions)s.Dispose();
                    Check(File.ReadAllText(sessions[1].TracePath).Contains("bar-applied")==(issue=="ok") &&
                        File.ReadAllText(sessions[1].TracePath).Contains("unit-health-applied") && h.HealthWrites==0 &&
                        g.HealthSetters==1 && g.HealthWrites==1 && g.OpeningTimer==7.25f &&
                        h.BarWrites==0 && g.LocalSteps==0 && (issue=="absent"?g.BarWrites==0 && g.BarSetters==0:
                        g.BarWrites==1 && g.BarSetters==1 && g.BarValues[42]==.4f),"native bar percent and unchanged coalescing "+issue);
                }
                else
                {
                    int slot=hostFault?0:1;
                    Abort(()=>Wait(()=>g.Displayed>prior,poll),drivers[slot],fault);
                    string log=File.ReadAllText(sessions[slot].TracePath);
                    Check((hostFault || log.Contains("bar-failed")) &&
                        log.Contains(issue=="ignored"?"bar-readback":"unit-bar") &&
                        h.BarWrites==0 && g.BarWrites==(issue=="ignored" || issue=="replaced"?1:0) &&
                        g.Displayed==prior && g.LocalSteps==0,"no foreign bar or simulated health update "+fault);
                }
                return;
            }
            if(fault!=null && fault.StartsWith("pose-",StringComparison.Ordinal))
            {
                string issue=fault.Substring(5);
                var h=drivers[0];var g=drivers[1];
                int shown=g.Displayed,prior=g.TransformWrites;
                g.TransformFault=issue;
                h.ReadVisuals=issue=="ok";
                h.Position=29;h.Hp=55;h.Sample=1;
                Check(sessions[1].RequestTime(SessionTimeAction.Resume),"resume before position update");
                if(issue=="ok")
                {
                    Wait(()=>g.Position==29 && g.Hp==55,poll);
                    var sample=g.LastMotionSample;
                    Check(sample.Id==42 && sample.HostTime==h.SkillTime && sample.HostTime!=h.Sample &&
                        sample.Flags==114 && sample.Animation==3 && sample.AnimationLoop && sample.AnimationTime==.625f &&
                        sample.AttackAnimationSpeed==1.25f && sample.Emission==.75f && sample.Hold &&
                        sample.SpeedLimited && sample.LimitSpeed==2 && sample.LimitRotation==3 &&
                        sample.LimitAcceleration==4 && sample.LimitRotationSlowdown==.5f,
                        "opening roster uses native animated state, limiter and fenced clock");
                    h.ReadVisuals=false;
                    h.Position=83;h.Sample=2;
                    Wait(()=>g.Position==83,poll);
                    Check(g.LastMotionSample.Flags==0 && !g.LastMotionSample.Hold && !g.LastMotionSample.SpeedLimited &&
                        g.LastMotionSample.Animation==0 && g.LastMotionSample.Emission==0 && g.LastMotionSample.LimitSpeed==0,
                        "removed optional components do not carry over in a new sample");
                    Check(h.TransformSetters==0 && g.TransformSetters==1 && g.TransformWrites>=prior+2 &&
                        g.TransformWrites==g.Displayed && g.LocalSteps==0 && !g.TransformReady,
                        "one cached setter writes each native position once and preserves scale");
                }
                else
                {
                    Abort(()=>Wait(()=>g.Displayed>shown,poll),g,fault);
                    string log=File.ReadAllText(sessions[1].TracePath);
                    bool stale=issue=="before" || issue=="after" || issue=="gone";
                    Check(log.Contains("transform-failed") && log.Contains(stale?"stale-combat-entity":"transform-readback") &&
                        g.TransformWrites==prior+(issue=="before"?0:1) && g.Displayed==shown && g.LocalSteps==0 &&
                        h.TransformWrites==0,"failed transform does not publish a new display "+fault);
                }
                return;
            }
            if(fault!=null && fault.StartsWith("farm",StringComparison.Ordinal))
            {FarmPlay(drivers,sessions,poll,fault);return;}
            if(fault!=null && fault.StartsWith("seat-",StringComparison.Ordinal))
            {SeatFailure(drivers,sessions,poll,fault);return;}
            if(fault!=null && fault.StartsWith("walls",StringComparison.Ordinal))
            {LinkPlay(drivers,sessions,poll,fault);return;}
            if(fault!=null && fault.StartsWith("upgrade",StringComparison.Ordinal))
            {UpgradePlay(drivers,sessions,poll,fault);return;}
            if(fault!=null && fault.StartsWith("maintenance",StringComparison.Ordinal))
            {MaintenancePlay(drivers,sessions,poll,fault);return;}
            if(fault=="summon"){SummonPlay(drivers,sessions,poll);return;}
            if(fault=="fogview")
            {
                var host=drivers[0];
                var guest=drivers[1];
                host.Explored[3]=host.Visible[3]=1;
                Wait(()=>guest.RenderVisible[3]==1 && guest.RenderExplored[3]==1,poll);
                host.Visible[3]=0;
                Wait(()=>guest.RenderVisible[3]==0,poll);
                Check(guest.FogWrites==2 && guest.FogRefresh==2 && guest.RenderExplored[3]==1 &&
                    guest.RenderExplored.SequenceEqual(host.Explored) && guest.RenderVisible.SequenceEqual(host.Visible) &&
                    guest.LocalSteps==0 && host.FogUploads==0 && drivers.All(d=>d.Paused),
                    "revealed cells become explored while guest simulation stays paused");
                Native.Active=guest;
                int pins=Native.Pins;
                using(var view=new NativeFogView(guest.WorldBinding,4,()=>{if(!guest.Replica.IsolatedAtBoundary)throw new Exception();}))
                {
                    view.ApplyInitial(host.Explored,host.Visible);
                    var region=new FogRecord{Version=9,TotalCells=4,Offset=1,Explored=new[]{1,1},Visible=new[]{1,0}};
                    view.PresentVisibility(region,false);
                    System.Collections.Generic.IReadOnlyList<int> history,live;
                    view.ReadVisibility(1,2,out history,out live);
                    Check(history.SequenceEqual(region.Explored) && live.SequenceEqual(region.Visible) &&
                        guest.RenderVisible.SequenceEqual(new[]{0,1,0,0}) && guest.RenderExplored.SequenceEqual(new[]{1,1,1,1}),
                        "native subarray uploads and reads only requested range");
                    int writes=guest.FogUploads;
                    foreach(int offset in new[]{-1,3,int.MaxValue})
                    {
                        region.Offset=offset;
                        try{view.PresentVisibility(region,false);throw new Exception("outside view");}
                        catch(InvalidOperationException){Check(guest.FogUploads==writes,"no out of range write "+offset);}
                    }
                }
                Check(Native.Pins==pins,"borrowed fog views released without losing session bindings");
                guest.FailFog=true;
                int beforeFault=guest.FogWrites;
                host.Visible[1]=1;
                Abort(()=>Wait(()=>guest.FogWrites>beforeFault,poll),guest,"live fog readback mismatch");
                Check(File.ReadAllText(sessions[1].TracePath).Contains("fog-display") && guest.LocalSteps==0,
                    "corrupt display stops before resuming");
                return;
            }
            if(fault!=null && (fault.StartsWith("spell",StringComparison.Ordinal) ||
                fault.StartsWith("view-",StringComparison.Ordinal) || fault.StartsWith("ray-",StringComparison.Ordinal)))
            {SpellPlay(drivers,sessions,poll,fault);return;}
            if(fault!=null && fault.StartsWith("selection",StringComparison.Ordinal))
            {SelectionPlay(drivers,sessions,poll,fault);return;}
            if(fault!=null && fault.StartsWith("pickup",StringComparison.Ordinal))
            {PickupPlay(drivers,sessions,poll,fault);return;}
            if(fault!=null && fault.StartsWith("market",StringComparison.Ordinal))
            {MarketPlay(drivers,sessions,poll,fault);return;}
            if(fault=="skills" || fault=="skill-readback"){SkillsPlay(drivers,sessions,poll,fault);return;}
            if(fault=="heal" || fault=="heal-receipt"){Healing(drivers,sessions,poll,fault);return;}
            if(fault=="pings"){PingParty(drivers,sessions,poll);return;}
            if(fault!=null && fault.StartsWith("disband-",StringComparison.Ordinal))
            {
                var h=drivers[0];
                var peer=drivers[1];
                h.TownTest=peer.TownTest=true;
                h.Trained=true;
                Wait(()=>peer.Recruit && peer.Preferences==2,poll);
                h.DisbandFault=fault.Substring("disband-".Length);
                peer.NextInput=peer.Input("UnitCommands.UnitDisbandCommand",420);
                Abort(()=>Wait(()=>h.Dismissals>0,poll),h,"abort on mismatched dismissal "+fault);
                string reason=h.DisbandFault=="bound"?"disband-binding":fault;
                Check(h.Dismissals==1 && peer.Dismissals==0 && peer.Results.Count==0 && peer.Recruit &&
                    File.ReadAllText(sessions[0].TracePath).Contains(reason),"no duplicate or false resident after "+fault);
                return;
            }
            if(fault=="defense-drift")
            {
                var h=drivers[0];
                Wait(()=>drivers[1].Preferences==1,poll);
                h.IgnorePreference=true;
                h.NextInput=h.Input("UnitCommands.UnitSwitchStateCommand",42,11);
                Abort(poll,h,"preference command cannot succeed without native readback");
                Check(h.PreferenceWrites==1 && h.Primary==1 && drivers[1].Primary==1 &&
                    drivers[1].Preferences==1 && File.ReadAllText(sessions[0].TracePath).Contains("defense-readback"),
                    "failed native preference is neither retried nor displayed");
                return;
            }
            if(fault!=null && fault.StartsWith("command-",StringComparison.Ordinal))
            {
                var guest=drivers[1];
                if(fault=="command-filter")
                {
                    ulong frozen=drivers[0].LocalSteps;
                    foreach(var peer in drivers)
                    {
                        foreach(var issue in new[]{"missing-tag","disabled","prefab","recycled","retired",
                            "unknown","ambiguous","retired-target","unbound","stale-selection","view-tag"})
                        {
                            var raw=peer.Input("UnitCommands.UnitAttackCommand",42);
                            raw.Target=42;
                            peer.CommandFault=issue;
                            NoClick(peer,raw,poll,"ignore "+issue+" on "+(peer.Host?"host":"guest"));
                        }
                        peer.CommandFault=null;
                        var duplicate=peer.Input("UnitCommands.UnitSwitchStateCommand",42,2);
                        duplicate.Selection=new ulong[]{42,42};
                        NoClick(peer,duplicate,poll,"duplicate original selection");
                        var order=peer.Input("TimeControlCommand",0,104);
                        order.World++;
                        NoClick(peer,order,poll,"ignore foreign command generation");
                    }
                    Check(drivers[0].LocalSteps==frozen && guest.LocalSteps==0 &&
                        drivers.All(d=>d.Paused && d.TownWrites==0 && d.Applied==0) &&
                        sessions.All(s=>s.Running),"rejected commands do not simulate, spend or disconnect");
                    foreach(var peer in drivers)
                    {
                        peer.NextInput=peer.Input("TimeControlCommand",99177,104);
                        poll();
                        Check(peer.Accepted,"stale delayed selection cannot prevent speed change host="+peer.Host);
                        Wait(()=>sessions.All(s=>s.TimeState.Speed==2),poll);
                        int queries=peer.Queries;
                        peer.Selected=new[]{peer.Friendly^(1UL<<32)};
                        peer.NextInput=peer.Input("TimeControlCommand",0,101);
                        poll();
                        Check(peer.Accepted && queries==peer.Queries,"pause bypasses unrelated unit query host="+peer.Host);
                        peer.Selected=null;
                        Wait(()=>sessions.All(s=>s.TimeState.Paused && !s.AligningPause),poll);
                        peer.Selected=new[]{peer.Friendly^(1UL<<32)};
                        foreach(var issue in new[]{"missing","grant","multi","alias","discard","gone","prefab","recipe","facing","invalid"})
                        {
                            peer.PreviewIssue=issue;
                            peer.PreviewFacing=(byte)(issue=="invalid"?4:2);
                            NoClick(peer,peer.Input("ConstructionCommands.ConstructionBuildCommand",0,0,7,3),poll,
                                "no quote for foreign or incomplete original preview "+issue+" host="+peer.Host);
                        }
                        peer.PreviewIssue=null;
                        peer.PreviewFacing=0;
                        peer.Selected=null;
                        Check(peer.Queries==queries && drivers[0].Quotes==0,"invalid preview neither selects nor charges");
                    }
                    Check(guest.LocalSteps==0 && drivers[0].Applied==0,"no guest simulation or accidental unit orders");
                }
                else
                {
                    guest.CommandFault=fault.Substring("command-".Length);
                    var raw=guest.Input("UnitCommands.UnitAttackCommand",42);
                    raw.Target=42;
                    guest.NextInput=raw;
                    Abort(poll,guest,"invalid native reads stop the guest "+fault);
                    var log=File.ReadAllText(sessions[1].TracePath);
                    Check(!sessions[1].Running && guest.LocalSteps==0 && drivers[0].Applied==0 &&
                        log.Contains("ui-input") && log.Contains(fault=="command-version"?"input-world-drift":"input-component-type"),
                        "no dispatch on ECS read failure "+fault);
                }
                return;
            }
            if(fault=="town" || fault=="settlement" || fault=="production")
            {
                TownPlay(sessions,drivers,poll,fault);
                return;
            }
            if(fault=="advance")
            {
                drivers[1].LocalSteps++;
                Abort(sessions[1].Boundary,drivers[1],"unapproved guest step stops play");
                return;
            }
            if(fault=="double")
            {
                drivers[0].ExtraStep=true;
                Check(sessions[0].RequestTime(SessionTimeAction.Resume),"resume before simulated double dispatch");
                Abort(sessions[0].Boundary,drivers[0],"two steps in one guarded dispatch stop play");
                return;
            }
            Check(drivers.Skip(1).All(d=>d.Replica.AllowUpdate(d.World.Systems[0]) &&
                !d.Replica.AllowUpdate(d.World.Systems[1]) && !d.World.State[2] && !d.World.State[4] &&
                d.World.Baselines==1 && d.World.Starts==1),"guest camera only after confirmation, simulation stays disabled");
            int count=drivers[1].World.LoadSteps;
            drivers[1].World.State[2]=true;
            drivers[1].World.Add(25,false,"DNO.Main","Systems.EconomySystem",true);
            drivers[1].World.Version++;
            poll();
            Check(!drivers[1].World.State[2] && !drivers[1].World.State[25] &&
                drivers[1].World.LoadSteps==count,"recheck newly enabled and new systems without reentering loader");
            Check(!sessions[1].Submit(null) && !sessions[1].RequestTime((SessionTimeAction)99) &&
                sessions[1].Running,"local input validation cannot close the room");
            if(fault==null)
            {
                Check(sessions[1].Submit(new CommandEnvelope{Operation=Operation.Disband,Targets=new ulong[]{42}}),
                    "disband request reaches the authoritative queue");
                Wait(()=>drivers[1].Rejected==1,poll);
                Check(drivers.All(d=>d.Applied==0) && drivers.Skip(2).All(d=>d.Rejected==0),
                    "ineligible unit denied without native mutation or receipts to other players");
            }
            for(int i=1;i<players;++i)
            {
                var s=sessions[i];
                var d=drivers[i];
                d.CurrentBoundary=RootBoundary.None;
                d.World.AtBoundary=false;
                var intent=new CommandEnvelope{Operation=Operation.Stop,Targets=new ulong[]{42}};
                Check(!s.Submit(new CommandEnvelope { Operation=Operation.Stop,Targets=new ulong[]{42},Sequence=900 }) &&
                    !s.Submit(new CommandEnvelope { Operation=Operation.Stop,Targets=new ulong[]{42},Epoch=900 }) &&
                    !s.Submit(new CommandEnvelope { Operation=Operation.Stop,Targets=new ulong[]{0} }),
                    "reject malformed or foreign orders outside the fence");
                Check(s.Submit(intent) && s.Running && d.Seen==0,"between-frame paused command queued without native access");
                intent.Targets[0]=71;
                intent.Operation=Operation.Disband;
                d.World.AtBoundary=true;
                d.CurrentBoundary=RootBoundary.Simulation;
            }
            Wait(()=>drivers.Skip(1).All(d=>d.Seen==1),poll);
            Check(drivers[0].Applied==players-1 && drivers.Skip(1).All(d=>d.Applied==0),"only host commits, all receipts routed");
            Check(drivers[0].LocalSteps==730 && drivers.Skip(1).All(d=>d.LocalSteps==0),
                "paused commands do not advance either side");
            drivers[0].Skip=true;
            drivers.Last().CurrentBoundary=RootBoundary.None;
            drivers.Last().World.AtBoundary=false;
            Check(sessions.Last().RequestTime(SessionTimeAction.Double) && sessions.Last().Running &&
                sessions.Last().TimeState.Paused,"guest speed waits for next boundary");
            drivers.Last().World.AtBoundary=true;
            drivers.Last().CurrentBoundary=RootBoundary.Simulation;
            Wait(()=>sessions.All(s=>s.TimeState.Version==2),poll);
            Check(sessions.All(s=>!s.TimeState.Paused && s.TimeState.Speed==2),"speed applied after host commit");
            Check(drivers[0].LocalSteps==730,"network polling cannot invent a step when none is due");
            drivers[0].Skip=false;
            Wait(()=>drivers.Skip(1).All(d=>d.Displayed>0),poll);
            drivers[0].Position=83;drivers[0].Hp=40;drivers[0].Sample=2;
            Wait(()=>drivers.Skip(1).All(d=>d.Position==83 && d.Hp==40),poll);
            Check(drivers[0].Displayed==0,"authoritative unit movement and damage delivered to every guest");
            if(fault=="slow-pause" || fault=="omit" || fault=="tick-write" || fault=="pause-step")
            {
                Wait(()=>drivers[0].LocalSteps>730,poll);
                var leader=sessions[0];
                var stopped=drivers[0].LocalSteps;
                drivers[0].Position=85;
                drivers[0].OmitUnit=fault=="omit";
                drivers[0].DriftOnPause=fault=="pause-step";
                drivers[1].IgnoreTick=fault=="tick-write";
                Check(leader.RequestTime(SessionTimeAction.Pause) && leader.RequestTime(SessionTimeAction.Resume),
                    "pause and immediate resume queued together "+fault);
                if(fault=="omit")Abort(poll,drivers[0],"missing actor blocks pause publication");
                else if(fault=="pause-step")Abort(poll,drivers[0],"host tick drift aborts pause");
                else if(fault=="tick-write")Abort(()=>Wait(()=>drivers[1].Aligned!=0,poll),drivers[1],
                    "replica cannot acknowledge failed presentation tick write");
                else
                {
                    Action delayLast=()=>{leader.Boundary();sessions[1].Boundary();};
                    Wait(()=>drivers[1].Aligned==1,delayLast);
                    for(int i=0;i<18;++i){delayLast();Thread.Sleep(3);}
                    Check(leader.AligningPause && leader.TimeState.Version==3 && drivers[0].LocalSteps==stopped &&
                        drivers[1].Tick==stopped && drivers.Last().Aligned==0,"queued resume held for last authenticated slot");
                    Wait(()=>sessions.All(s=>s.TimeState.Version==4 && !s.TimeState.Paused),poll);
                    Check(drivers[0].LocalSteps>stopped && drivers.Skip(1).All(d=>d.Aligned==1 && d.Tick==stopped &&
                        d.Position==85 && d.LocalSteps==0),"resume after exact frame on all guests without guest simulation");
                    return;
                }
                Check(drivers[0].LocalSteps==stopped && drivers[1].LocalSteps==0 &&
                    (!leader.Running || leader.AligningPause),"failed pause never reaches queued resume "+fault);
                return;
            }
            var attack=new CommandEnvelope { Operation=Operation.AttackTarget,Targets=new ulong[]{42},Target=71 };
            if(fault=="late")
            {
                drivers[0].Born=drivers[0].Dead=true;
                Wait(()=>drivers[1].Removals==1,poll);
                Check(sessions[1].Submit(attack),"attack request after same-boundary birth and death");
                Wait(()=>drivers[1].Rejected==1,poll);
                Check(drivers[1].Births==1 && !drivers[1].Enemy && drivers[1].EnemySamples==0 && drivers[1].BirthPoses==1 &&
                    drivers[0].Applied==1,"late spawn acknowledgement cannot resurrect a retired ID");
                drivers[0].Born=true;
                Invalid(poll,"host cannot reuse terminal network ID");
                Check(!sessions[0].Running,"recycled ID closes session");
                return;
            }
            drivers[0].Born=true;
            sessions[0].Boundary();
            if(players>2)
            {
                Action exceptLast=()=>{foreach(var s in sessions.Take(players-1))s.Boundary();};
                Wait(()=>drivers.Skip(1).Take(players-2).All(d=>d.Enemy),exceptLast);
                int priorRejections=drivers[1].Rejected;
                Check(sessions[1].Submit(attack),"attack on partially confirmed birth requested");
                Wait(()=>drivers[1].Rejected==priorRejections+1,exceptLast);
                Check(drivers.Skip(1).All(d=>d.EnemySamples==0) &&
                    drivers.Skip(1).Take(players-2).All(d=>d.BirthPoses==1 && d.WaitingForPose==0) &&
                    !drivers.Last().Enemy && drivers[0].EnemyHp==100,
                    "no state stream or attacks before last sealed guest acknowledges spawn");
            }
            Wait(()=>drivers.Skip(1).All(d=>d.EnemySamples>0),poll);
            Check(drivers.Skip(1).All(d=>d.Births==1 && d.BirthPoses==1 && d.EnemyHp==100),"one reliable spawn before motion");
            int rejected=drivers[1].Rejected;
            foreach(var invalid in new[]{new CommandEnvelope{Operation=Operation.Stop,Targets=new ulong[]{71}},
                new CommandEnvelope{Operation=Operation.Stop,Targets=new ulong[]{42,300}},
                new CommandEnvelope{Operation=Operation.AttackTarget,Targets=new ulong[]{42},Target=42}})
                Check(sessions[1].Submit(invalid),"invalid faction or identity sent to host");
            Wait(()=>drivers[1].Rejected==rejected+3,poll);
            Check(drivers[0].Applied==players-1 && drivers[0].EnemyHp==100,"invalid target sets never reach native command");
            drivers[0].Position=91;
            Check(sessions[1].RequestTime(SessionTimeAction.Pause),"manual pause before attack");
            Wait(()=>sessions.All(s=>s.TimeState.Version==3 && s.TimeState.Paused && !s.AligningPause),poll);
            var stoppedAt=drivers[0].LocalSteps;
            Check(drivers.All(d=>d.Tick==stoppedAt && d.Position==91) && drivers.Skip(1).All(d=>d.Aligned==1),
                "all guests confirm absolute final positions on the same completed simulation tick");
            Check(sessions[1].Submit(attack),"attack against confirmed enemy");
            Wait(()=>drivers[1].Seen==2,poll);
            Check(stoppedAt>730 && drivers[0].LocalSteps==stoppedAt && drivers[0].Strike &&
                drivers.All(d=>d.EnemyHp==100),"attack receipt while paused cannot inflict damage");
            Check(sessions[0].RequestTime(SessionTimeAction.Resume),"resume at next simulation boundary");
            Wait(()=>drivers[1].Seen==2 && drivers.All(d=>d.EnemyHp==75),poll);
            Check(drivers[0].Applied==players && drivers[0].Built==1 && drivers[0].LocalSteps>stoppedAt &&
                drivers.Skip(1).All(d=>d.Applied==0 && d.LocalSteps==0),"host alone computes damage, all clients display result");
            drivers[0].Dead=true;
            Wait(()=>drivers.Skip(1).All(d=>d.Removals==1),poll);
            Check(sessions[1].Submit(attack),"stale target after death");
            Wait(()=>drivers[1].Rejected==rejected+4,poll);
            Check(drivers.All(d=>!d.Enemy) && drivers[0].Applied==players,"reliable retirement prevents late attack");
            Check(Enumerable.Range(0,64).All(i=>sessions[0].RequestTime(SessionTimeAction.Pause)) &&
                !sessions[0].RequestTime(SessionTimeAction.Pause) && sessions[0].Running,"bounded controls do not overflow or disconnect");
            drivers[0].Bound=false;
            try{sessions[0].Boundary();throw new Exception("ownership loss ignored");}catch(InvalidOperationException){}
            Check(!sessions[0].Running && drivers[0].Stopped==1 && drivers[0].TimeChanges==4,"lost world stops without another write");
        }
        finally
        {
            foreach(var s in sessions)if(s!=null)s.Dispose();
            foreach(var r in rooms)if(r!=null)r.Dispose();
            if(fault!=null)
            {
                for(int i=1;i<players;i++)
                {
                    var d=drivers[i];
                    if(sessions[i]==null || d.Replica.Sequence==0)continue;
                    if(d.WorldBinding.Root.Value==IntPtr.Zero)throw new Exception("binding lost before teardown");
                    // Simulate a completed unload and the hooks re-entering their
                    // boundary, even after an injected mid-flight hook failure.
                    d.World.InputFiltered=d.World.ManagedHookReady=d.World.UnmanagedHookReady=true;
                    d.World.Removed=d.World.SequenceNumber;
                    d.World.IsCreated=false;
                    d.Unloaded=true;
                    if(!sessions[i].ReleaseAfterUnload((IntPtr)200))throw new Exception("failed unload "+fault);
                }
                if(Native.Pins!=0 || Native.ComponentPins!=0)throw new Exception("native pin leak on "+fault);
            }
        }
        Check(drivers.All(d=>d.Stopped==1) && drivers.Skip(1).All(d=>!File.Exists(d.Received)) &&
            SessionCapture.Open==0,"single cleanup and no leaked transfer");
        Check(drivers.Skip(1).All(d=>d.TimeChanges==5),"still-bound guests freeze on exit");
        string tag=null;
        for(int i=0;i<players;i++)
        {
            Check(!sessions[i].ReleaseAfterUnload((IntPtr)200),"no early cleanup "+i);
            if(i!=0)Check(drivers[i].WorldBinding.Root.Value!=IntPtr.Zero &&
                drivers[i].World.UnloadSteps==1 && !drivers[i].World.State[2],
                "advance isolated native unload before positive removal "+i);
            drivers[i].Unloaded=true;
            if(i!=0)drivers[i].World.Removed=drivers[i].World.SequenceNumber;
            Check(sessions[i].ReleaseAfterUnload((IntPtr)200),"release only after native unload "+i);
            Check(drivers[i].WorldBinding.Root.Value==IntPtr.Zero && Native.Pins==players-i-1,
                "world released only after restoration "+i);
            int n=0;
            long elapsed=0;
            var actions=new System.Collections.Generic.List<string>();
            foreach(string line in File.ReadAllLines(sessions[i].TracePath))
            using(var doc=JsonDocument.Parse(line))
            {
                var row=doc.RootElement;
                if(row.GetProperty("line").GetInt32()!=++n || row.GetProperty("elapsedMs").GetInt64()<elapsed ||
                    row.GetProperty("role").GetString()!=(i==0?"host":"guest") || line.Contains("127.0.0.1") ||
                    line.Contains("peer") || line.Contains("world.json"))throw new Exception("unsafe or unordered trace");
                elapsed=row.GetProperty("elapsedMs").GetInt64();
                string action=row.GetProperty("action").GetString();
                actions.Add(action);
                if(action=="synchronized-paused")
                {
                    var key=row.GetProperty("epoch").GetUInt32()+"/"+row.GetProperty("pair").GetString();
                    if(tag==null)tag=key;
                    if(tag!=key || row.GetProperty("frozenTick").GetUInt64()!=730 ||
                        row.GetProperty("slot").GetInt32()!=i)throw new Exception("trace correlation lost");
                }
                if(action=="closed" && row.GetProperty("data").GetProperty("healthDrops").GetInt64()<1)
                    throw new Exception("missing battle counters");
            }
            Check(actions.First()=="opening" && actions.Last()=="closed" && actions.Contains("paused") &&
                actions.Contains("resumed") && actions.Contains("retire") && actions.Contains("health-drop") &&
                actions.Contains("synchronized-paused") && actions.Contains("pause-aligned") && actions.Contains(i==0?"commit":"result") &&
                actions.Contains(i==0?"all-ready":"replica-started"),"correlated, ordered phase and combat trace for slot "+i);
            Check(actions.Count(a=>a=="world-directory")==1 && actions.Count(a=>a=="map-rebuilt")==(i==0?0:1) &&
                (i==0 || actions.IndexOf("map-rebuilt")<actions.IndexOf("native-load")),"verified map before load "+i);
            Check(actions.Count(a=>a=="frozen-fog-verified")==2 &&
                actions.IndexOf("frozen-fog-verified")<actions.IndexOf("hello-sent") &&
                actions.LastIndexOf("frozen-fog-verified")<actions.IndexOf(i==0?"all-ready":"ready-sent") &&
                (i==0?drivers[i].FogFences>=3:drivers[i].FogFences==0),"both fog layers verified before each confirmation "+i);
            Check(actions.Count(a=>a=="frozen-units-verified")==2 &&
                actions.IndexOf("frozen-units-verified")<actions.IndexOf("hello-sent") &&
                actions.LastIndexOf("frozen-units-verified")<actions.IndexOf(i==0?"all-ready":"ready-sent"),
                "poses and health verified before each confirmation "+i);
            if(i!=0)Check(actions.Count(a=>a=="loader-enter")==1 && actions.Contains("loader-finished") &&
                actions.Contains("apply-baseline") && actions.Contains("deferred-start"),"single traced loader for slot "+i);
        }
    }
    static void Invalid(Action action,string label)
    {
        try{action();throw new Exception("accepted "+label);}catch(InvalidDataException){Check(true,label);}
    }
    static void UnitFailures()
    {
        var units=new[]{new NativeSaveFacts.Entity(42,"units",17,false,1)};
        var facts=new NativeSaveFacts(14,-119,5,381,4,false,new int[0],new int[0],units);
        var driver=new Driver(true);
        Func<bool,BattleUnits> create=host=>new BattleUnits(host,21,facts,driver,()=>{},()=>driver.Pointer);
        driver.Friendly=0;
        Invalid(()=>create(true),"missing baseline binding");
        driver.Friendly=9;
        var hostUnits=create(true);
        var replica=create(false);
        replica.Reserved.Add(99);
        try{replica.BindTownToken(driver.Friendly,99);throw new Exception("actor token alias");}
        catch(InvalidOperationException){Check(replica.LocalId(driver.Friendly)==42,"town binding cannot steal unit token");}
        foreach(var op in new[]{Operation.Pickup,Operation.Disband,Operation.Trade,
            Operation.SetMarketRepeat,Operation.UseSkill,Operation.SetAutoCast,
            Operation.GlobalSpell,Operation.Sandbox,Operation.Build,(Operation)255})
        {
            var order=new CommandEnvelope{Operation=op,Targets=new ulong[]{42}};
            Check(!hostUnits.ValidTargets(order) && hostUnits.Commit(order,1).Code==ResultCode.UnsupportedState,
                "direct unit dispatch denies unbound operation "+op);
        }
        foreach(var op in new[]{Operation.EnterTower,Operation.LeaveTower,Operation.LeaveTowerMove,Operation.SwapTowerSlots})
            Check(hostUnits.Commit(new CommandEnvelope{Operation=op,Targets=new ulong[]{42}},1).Code==
                ResultCode.UnsupportedState,"tower order requires town validation "+op);
        driver.ChangedSide=true;
        Check(!hostUnits.ValidTargets(new CommandEnvelope{Operation=Operation.Stop,Targets=new ulong[]{42}}),
            "an unchanged token cannot authorize a converted enemy");
        driver.ChangedSide=false;
        Check(!replica.Admits(new StateRecord{Id=71,Version=99}) &&
            !replica.Admits(new StateRecord{Id=42,Version=1}) && replica.Admits(new StateRecord{Id=42,Version=2}),
            "states cannot predate spawn, revive unknown IDs or reuse the birth revision");
        driver.Friendly++;
        try{hostUnits.UnitGeneration(42);throw new Exception("recycled unit");}
        catch(InvalidOperationException){Check(true,"token pinned before first motion");}
        var ack=new Packet{Kind=MessageKind.SpawnAck,Epoch=21,Id=71};
        var deletion=new Packet{Kind=MessageKind.Delete,Epoch=21,Id=71,Version=ulong.MaxValue};
        Invalid(()=>hostUnits.Receive(Channel.World,deletion),"guest cannot retire a unit");
        Invalid(()=>hostUnits.Receive(Channel.World,new Packet{Kind=MessageKind.Spawn,Epoch=21}),"guest cannot spawn");
        Invalid(()=>replica.Receive(Channel.Control,ack),"guest rejects receipt");
        Invalid(()=>replica.Receive(Channel.State,deletion),"unreliable death");
        deletion.Epoch=20;
        Invalid(()=>replica.Receive(Channel.World,deletion),"wrong epoch death");
        hostUnits.Receive(Channel.Control,ack);
        Invalid(()=>hostUnits.Boundary(null,0,0),"ack with no pending birth");
        foreach(string fault in new[]{"id","prefab","visibility","version","crew"})
        {
            var spawn=new SpawnRecord{ObjectId=19,State=new StateRecord{Id=71,Health=50,Version=1,Flags=4,RotationW=1}};
            if(fault=="id")spawn.State.Id=42;
            if(fault=="prefab")spawn.ObjectId=22;
            if(fault=="visibility")spawn.State.Flags=0;
            if(fault=="version")spawn.State.Version=2;
            if(fault=="crew")spawn.CrewCount=1;
            var receiver=create(false);
            receiver.Receive(Channel.World,new Packet{Kind=MessageKind.Spawn,Epoch=21,Spawn=spawn});
            Invalid(()=>receiver.Boundary(null,0,0),"refused before visual creation "+fault);
        }
    }
    static void PauseFailures()
    {
        var stamp=new PauseFrame.Stamp{Clock=3,Tick=922,Revision=8,Count=9,Births=8};
        var rows=Enumerable.Range(1,9).Select(i=>new StateRecord{Id=(ulong)i,Version=8,
            SpeedLimited=true,RotationW=1,Health=100}).ToArray();
        var page=PauseFrame.Encode(31,stamp,rows,0);
        var tail=PauseFrame.Encode(31,stamp,rows,8);
        var receipt=PauseFrame.Encode(31,stamp,null,rows.Length);
        using(var trace=new SessionTrace(null,false,new LobbySelection{Epoch=31}))
        {
            Func<PauseFrame> guest=()=>new PauseFrame(false,31,1,trace,()=>{},null,null,null);
            var receiver=guest();
            receiver.Receive(Channel.Control,0,page);
            receiver.Receive(Channel.Control,0,tail);
            receiver.Pause(3,0,1);
            Check(receiver.Pending && page.Length<=1000 && tail.Length<page.Length && PauseFrame.IsFrame(page),
                "bounded multi-page snapshot can arrive before queued clock dispatch");
            Invalid(()=>receiver.Receive(Channel.Control,0,tail),"duplicate pause tail");
            Invalid(()=>guest().Receive(Channel.Control,0,tail),"pause offset gap");
            Invalid(()=>guest().Receive(Channel.World,0,page),"pause cannot switch channels");
            Invalid(()=>guest().Receive(Channel.Control,1,page),"non-host pause page");
            Invalid(()=>guest().Receive(Channel.Control,0,receipt),"guest cannot receive pause receipts");
            Invalid(()=>guest().Receive(Channel.Control,0,page.Take(49).ToArray()),"short pause envelope");
            Invalid(()=>guest().Receive(Channel.Control,0,PauseFrame.Encode(32,stamp,rows,0)),"foreign pause epoch");
            var bad=stamp;
            bad.Count=100001;
            Invalid(()=>guest().Receive(Channel.Control,0,PauseFrame.Encode(31,bad,rows,0)),"pause roster budget");
            bad=stamp;bad.Revision++;
            Invalid(()=>guest().Receive(Channel.Control,0,PauseFrame.Encode(31,bad,rows,0)),"wrong frozen revision");
            var partial=guest();
            partial.Receive(Channel.Control,0,page);
            bad=stamp;bad.Tick++;
            Invalid(()=>partial.Receive(Channel.Control,0,PauseFrame.Encode(31,bad,rows,8)),"mixed pause ticks");
            var host=new PauseFrame(true,31,6,trace,()=>{},null,null,null);
            host.Pause(3,922,2);
            Invalid(()=>host.Receive(Channel.Control,1,receipt),"receipt before publication");
            Invalid(()=>host.Receive(Channel.Control,3,receipt),"unsealed pause acknowledgement");
            try{host.Boundary(null,new SessionTimeState{Version=3,Speed=0,LastSpeed=1},63);
                throw new Exception("missing pause timeout");}
            catch(TimeoutException){Check(host.Pending,"timeout never acts as acknowledgement");}
        }
    }
    static void DefenseFailures()
    {
        var facts=new NativeSaveFacts(14,-119,5,381,4,false,new int[0],new int[0],new[]{
            new NativeSaveFacts.Entity(42,"units",17,false,1),new NativeSaveFacts.Entity(71,"units",19,true,1)});
        var d=Native.Active=new Driver(false){ Enemy=true };
        Func<ulong,ulong,Packet> packet=(id,revision)=>new Packet{Kind=MessageKind.Defense,Epoch=21,
            Defense=new DefensePreferenceRecord{Id=id,Version=revision,Filter=2}};
        using(var host=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer))
            Invalid(()=>host.Receive(Channel.World,packet(42,1)),"a guest cannot set authoritative defense state");
        using(var guest=new BattleUnits(false,21,facts,d,()=>{},()=>d.Pointer))
        {
            Invalid(()=>guest.Receive(Channel.State,packet(42,1)),"preferences must follow reliable unit order");
            foreach(var wrong in new[]{packet(42,2),packet(71,1),packet(99,1)})
            {
                guest.Receive(Channel.World,wrong);
                Invalid(()=>guest.Boundary(null,0,0),"no preference gap, enemy or unknown entity "+wrong.Defense.Id);
            }
            Check(d.Preferences==0 && d.PreferenceWrites==0,"invalid preferences never reach display or AI");
        }
    }

    static void NativeOrders()
    {
        var facts=new NativeSaveFacts(14,-119,5,381,4,false,new int[0],new int[0],new[]{
            new NativeSaveFacts.Entity(42,"units",17,false,1),new NativeSaveFacts.Entity(71,"units",19,true,1)});
        var attack=new CommandEnvelope{Targets=new ulong[]{42},Target=71,Operation=Operation.AttackTarget};
        foreach(string fault in new[]{"hidden","removed","dead","late-fog","full","reused","wrong-type","invalid-hp","ok",
            "missing-hp","wrong-copy","parent","prefab","not-unit","changed","factory-change","friendly","convert","despawn",
            "attack-group","attack-kind","attack-generation","attack-skill","attack-x","attack-z",
            "queue-empty","queue-mode","queue-target"})
        {
            var d=Native.Active=new Driver(true){ Enemy=true, CombatFault=fault, Hidden=fault=="hidden", Missing=fault=="removed",
                HideAfterPrepare=fault=="late-fog", Full=fault=="full", BadRaw=fault=="reused", BadBox=fault=="wrong-type",
                EnemyHp=fault=="dead"?0:fault=="invalid-hp"?float.NaN:100 };
            var roster=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer);
            bool badQueue=fault.StartsWith("queue-",StringComparison.Ordinal);
            bool badCommand=badQueue || fault.StartsWith("attack-",StringComparison.Ordinal);
            if(badCommand)
            {
                try{roster.Commit(attack,1);throw new Exception("accepted malformed attack");}
                catch(InvalidOperationException ex)
                {Check(ex.Message==(badQueue?"Native enqueue readback mismatch":"Native attack readback mismatch"),
                    "reject native factory mismatch "+fault);}
            }
            else if(fault=="reused" || fault=="wrong-type" || fault=="missing-hp" || fault=="wrong-copy" ||
                fault=="parent" || fault=="prefab" || fault=="not-unit" || fault=="changed" || fault=="factory-change")
            {
                try{roster.Commit(attack,1);throw new Exception("unsafe typed binding");}
                catch(InvalidOperationException){Check(true,"wrong attack entity or component "+fault);}
            }
            else if(fault=="invalid-hp")Invalid(()=>roster.Commit(attack,1),"non-finite target health");
            else
            {
                var result=roster.Commit(attack,1);
                Check(result.Code==(fault=="ok"?ResultCode.Committed:fault=="full"?ResultCode.QueueFull:ResultCode.InvalidTarget),
                    "host attack decision "+fault);
            }
            roster.Dispose();
            Check(Native.Pins==0 && d.Applied==(fault=="ok"?1:0) && d.Strike==(fault=="ok") &&
                d.Built==((badCommand || fault=="ok" || fault=="late-fog" || fault=="factory-change" ||
                    fault=="despawn" || fault=="convert")?1:0),"no premature queue write or pin leak "+fault);
        }
        foreach(bool retired in new[]{false,true})
        {
            var d=Native.Active=new Driver(true){Enemy=true,JobFault=retired?"time-retired":null,Selected=new ulong[]{71}};
            using(var roster=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer))
            {
                roster.ApplyTime(LaunchSession.InitialPause);
                roster.ApplyTime(new SessionTimeState{Version=2,Speed=1,LastSpeed=1});
                if(retired)DeniedSchedule(()=>roster.Commit(attack,1),"reject a retired host selection");
                else Check(roster.Commit(attack,1).Code==ResultCode.Committed,"real delta on resumed host");
            }
            Check(!d.Paused && d.QueueSamples==1 && d.QueueJobs==(retired?0:1) &&
                d.ProjectionWrites==(retired?2:4) && Native.Pins==0,"no writes to retired entities "+retired);
        }
        foreach(string fault in new[]{"tag","partial","ignored","selection","empty","query","busy","foreign","disabled","replaced",
            "delta","missing","duplicate","unfinished","context","changed-context","buffer","playback","time-change","time-missing"})
        {
            var d=Native.Active=new Driver(true){Enemy=true,JobFault=fault,Selected=new ulong[]{71}};
            var original=d.Selected;
            var requested=attack.Freeze();
            // Only orders still routed through the adapter can omit or duplicate its callback.
            if(fault=="missing" || fault=="duplicate")requested.Mode=CommandMode.Limited;
            using(var roster=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer))
                DeniedSchedule(()=>roster.Commit(requested,1),"reject unsafe job "+fault);
            Check(Native.Pins==0 && !d.JobOpen && !d.InArray && !d.InQuery && d.Selected==original &&
                d.SelectedForJob==null && d.RestoredSelections==(fault=="tag"?0:1) &&
                (fault!="partial" || d.ProjectionWrites==4) &&
                d.Contexts==(fault=="delta" || fault=="time-change" || fault=="time-missing" ||
                    fault=="buffer" || fault=="playback" || fault=="context" || fault=="changed-context" || fault=="duplicate" || fault=="unfinished"?1:0) &&
                !d.Strike && d.Applied==0 && d.QueueJobs==(fault=="duplicate" || fault=="unfinished"?1:0),
                "host selection restored and no replay "+fault);
        }
        foreach(string issue in new[]{"ray-uncreated","ray-ignore","ray-throw","ray-drift","ray-stuck","empty-ray"})
        {
            var d=Native.Active=new Driver(true){Enemy=true,JobFault=issue};
            if(issue=="empty-ray")d.CursorRay=193;
            using(var roster=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer))
            {
                if(issue=="empty-ray")
                    Check(roster.Commit(attack,1).Code==ResultCode.Committed && d.RayWrites==0 && d.CursorRay==193,
                        "do not write an already neutral host ray");
                else DeniedSchedule(()=>roster.Commit(attack,1),"reject unsafe cursor "+issue);
            }
            int expected=issue=="ray-drift"?194:issue=="empty-ray" || issue=="ray-stuck"?193:192;
            Check(d.CursorRay==expected && d.RayDrains==(issue=="ray-throw"?1:0) && d.SelectedForJob==null &&
                d.Strike==(issue=="empty-ray" || issue=="ray-stuck" || issue=="ray-drift") && d.EnemyHp==100 &&
                d.QueueJobs==(issue=="ray-uncreated" || issue=="ray-ignore"?0:1) &&
                Native.Pins==0,"restore host ray only if still owned "+issue);
        }
        foreach(string issue in new[]{"no-increment","double-increment","order-drift"})
        {
            var d=Native.Active=new Driver(true){Enemy=true,JobFault=issue};
            using(var roster=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer))
            {
                try {roster.Commit(attack,1);throw new Exception("accepted invalid group");}
                catch(InvalidOperationException e)
                {Check(e.Message=="Native order group mismatch","reject invalid original group "+issue);}
            }
            Check(d.OrderDrains==1 && d.OrderJobs==1 && d.QueueJobs==0 && d.SelectedForJob==null &&
                !d.Strike && Native.Pins==0,"one group allocation and no native order "+issue);
        }
        DirectedAttacks();
        DirectMoves(facts);
        foreach(string issue in new[]{"full","blocked","prepare","changed","target","skill","kind","group",
            "vector0","vector1","vector2","vector3","queue-empty","queue-mode","queue-target"})
        {
            var d=Native.Active=new Driver(true){TownTest=true,Enemy=true,MoveFault=issue};
            var order=new CommandEnvelope{Operation=Operation.Move,Targets=new ulong[]{42},X=3,Z=-8,
                DirectionX=.8f,DirectionZ=-.6f,Formation=new FormationPlan{Width=1,ReferenceCount=1,Density=.5f,
                    Groups=new[]{new FormationGroup{ObjectId=17}}}};
            bool early=issue=="full" || issue=="blocked" || issue=="prepare";
            using(var roster=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer))
            {
                if(early || issue=="changed")
                {
                    var r=roster.Commit(order,1);
                    Check(r.Code==(issue=="full"?ResultCode.QueueFull:issue=="blocked"?ResultCode.InvalidPosition:
                        ResultCode.InvalidTarget),"movement preparation "+issue);
                }
                else
                {
                    try{roster.Commit(order,1);throw new Exception("bad native movement");}
                    catch(InvalidOperationException e)
                    {Check(e.Message==(issue.StartsWith("queue-",StringComparison.Ordinal)?
                        "Native enqueue readback mismatch":"Native movement readback mismatch"),"movement factory rejects "+issue);}
                }
            }
            Check(Native.Pins==0 && d.FormationOrders==0 && d.MoveCopies==(early?0:1) && d.OrderJobs==(early?0:1),
                "no movement on invalid native state "+issue);
        }
        foreach(string fault in new[]{"point","range","append","ok"})
        {
            var d=Native.Active=new Driver(true){TownTest=true,Enemy=true,SiegeReady=true,
                BadPoint=fault=="point",LostSiege=fault=="range"};
            var roster=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer);
            var ground=new CommandEnvelope{Operation=Operation.AttackPoint,Targets=new ulong[]{42},
                X=-13.5f,Z=6,Append=fault=="append"};
            if(fault=="point")
            {
                try{roster.Commit(ground,1);throw new Exception("changed attack point");}
                catch(InvalidOperationException e){Check(e.Message=="Native point readback mismatch","native point exact readback");}
            }
            else Check(roster.Commit(ground,1).Code==(fault=="range"?ResultCode.InvalidTarget:
                fault=="append"?ResultCode.UnsupportedState:ResultCode.Committed),"siege point "+fault);
            roster.Dispose();
            Check(d.GroundCopies==(fault=="append"?0:1) && d.GroundOrders==(fault=="ok"?1:0) &&
                Native.Pins==0,"no wrong target or native pin leak "+fault);
        }
        var guest=Native.Active=new Driver(false){ Enemy=true };
        var replica=new BattleUnits(false,21,facts,guest,()=>{},()=>guest.Pointer);
        try{replica.Commit(attack,1);throw new Exception("guest attack committed");}
        catch(InvalidOperationException){Check(guest.Built==0 && guest.Applied==0,"guest never invokes attack factory");}
    }
    static void TraceSafety()
    {
        string dir=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid().ToString("N"))).FullName;
        var selected=new LobbySelection { Map=12, Epoch=1,Revision=2 };
        var trace=new SessionTrace(dir,true,selected);
        using(trace)
        {
            Check(Enumerable.Range(0,5000).Count(i=>trace.Sample())==12 && trace.Sample(1) && trace.Sample(2),
                "separate sampling budgets cap command bursts");
            for(int i=0;i<3000;++i)trace.Event("sample",new { i });
            trace.Stage="load-replica";
            trace.Failure(new IOException("secret123 127.0.0.1 "+dir,new Exception("secret-inner")));
            trace.Summary(null,true);
        }
        var content=File.ReadAllText(trace.FileName);
        Check(new FileInfo(trace.FileName).Length<=512*1024 && content.Contains("failure") && content.Contains("closed") &&
            content.Contains("load-replica") && content.Contains("IOException") && !content.Contains("127.0.0.1") &&
            !content.Contains("secret") && !content.Contains(dir),"trace reserves failure context and excludes exception text");
        using(var offline=new SessionTrace(trace.FileName,false,selected))
        {
            offline.Mark("unavailable");
            Check(!offline.Sample(),"unavailable trace storage is non-fatal");
        }
    }

    static void FogPages()
    {
        int pins=Native.Pins;
        const int span=NativeFogSource.PageCells;
        foreach(int cells in new[]{span,1048576+17})
        {
            var d=Native.Active=new Driver(true,true){Frozen=true,Explored=new int[cells],Visible=new int[cells]};
            using(d.WorldBinding)
            using(var host=new NativeFogSource(d.WorldBinding,cells,()=>{}))
            {
                var expected=new FogSender(new int[cells],new int[cells]);
                var actual=new FogSender(new int[cells],new int[cells]);
                int packets=0,maximum=0;
                bool start=false,end=false;
                for(int round=0;round<30;round++)
                {
                    if(round==0 || round==13)
                    {
                        for(int j=0;j<cells;j+=span)
                        {
                            d.Explored[j]=1;
                            d.Visible[j]^=1;
                            if(j>0){d.Explored[j-1]=1;d.Visible[j-1]^=1;}
                        }
                        d.Explored[cells-1]=1;
                        d.Visible[cells-1]^=1;
                    }
                    d.PageCells=0;
                    int credits=round%3==0?1:16;
                    var direct=expected.Capture(d.Explored,d.Visible,credits);
                    var paged=host.Capture(actual,credits);
                    if(paged.Count!=direct.Count || paged.Count>credits)throw new Exception("fog scan cursor");
                    for(int i=0;i<direct.Count;i++)
                    {
                        var a=direct[i];
                        var b=paged[i];
                        if(a.Offset!=b.Offset || a.TotalCells!=b.TotalCells || a.Version!=b.Version ||
                            !a.Visible.SequenceEqual(b.Visible) || !a.Explored.SequenceEqual(b.Explored))
                            throw new Exception("fog paging differs from full map");
                        start|=b.Offset==0;
                        end|=b.Offset+b.Visible.Length==cells;
                        ++packets;
                    }
                    maximum=Math.Max(maximum,d.PageCells);
                }
                Check(packets>=2 && start && end && d.PageAllocations==(cells==span?1:2) &&
                    d.FogFences==30 && (cells==span || maximum<cells),
                    "paged fog matches ordinary sender including final region and repeated scans "+cells+
                    " packets="+packets+" maxCopied="+maximum);
                int before=d.PageCells;
                d.FogFault="page-copy";
                try{host.Capture(actual,1);throw new Exception("accepted broken copy");}
                catch(InvalidOperationException e){Check(e.Message=="Native fog copy failed" && d.PageCells==before,
                    "failed page copy cannot emit a region");}
                d.FogFault="page-world";
                try{host.Capture(actual,1);throw new Exception("accepted replaced world");}
                catch(InvalidOperationException e){Check(e.Message=="Host fog system changed","world checked after reading page");}
            }
            Check(Native.Pins==pins && d.PagePins==0,"host fog scratch released after failure "+cells);
        }
    }

    static void CommandScenarios(string focus)
    {
        if(focus=="counts")TownFailures();
        if(focus==null || focus=="counts")
            foreach(string issue in new[]{"ok","shape","overlap","ignored","other"})Run(2,"counts-"+issue);
        if(focus==null || focus=="population")
            foreach(string issue in new[]{"ok","shape","foreign","invalid","negative","stale","swapped","version"})
                Run(2,"population-"+issue);
        if(focus==null || focus=="bar")
            foreach(string issue in new[]{"missing","ignored","timer","drift"})Run(2,"hp-"+issue);
        if(focus==null || focus=="bar")
            foreach(string issue in new[]{"ok","absent","host","range","gone","self","unit","parent","prefab","missing","ignored","replaced"})
                Run(2,"bar-"+issue);
        if(focus=="construction" || focus==null)
        {
            Run(3,"passive-sites");
            foreach(string issue in new[]{"charge","refund","ledger","refused"})Run(2,"quote-"+issue);
            Run(2,"wrong-id");
            Run(2,"no-delete");
            Run(2,"host-removal-requested");
            Run(2,"host-removal-live");
            Run(2,"host-removal-delayed");
            Run(2,"passive-site-drift");
            foreach(string issue in new[]{"moved","ignored","timer"})Run(2,"site-change-"+issue);
        }
        if(focus=="construction" || focus==null)
            foreach(string issue in new[]{"position","orientation","health","drift","replaced","enemy","index"})
                Run(2,"host-site-"+issue);
        if(focus=="construction" || focus==null)
            foreach(string issue in new[]{"unit","alias","missing","position","orientation","timer","drift","register","index"})
                Run(2,"site-"+issue);
        if(focus=="construction" || focus==null)
            foreach(string issue in new[]{"swapped","retained","replaced","survives","linked","linked-retained"})
                Run(2,"remove-site-"+issue);
        if(focus=="construction"){Run(3,"town");Run(2,"settlement");}
        if(focus=="birth" || focus==null)
        {
            Run(2,"scan-hidden");
            Run(2,"scan-bound");
            foreach(string issue in new[]{"drift","incomplete","reused"})Run(2,"discover-"+issue);
            Run(2,"retire-bound");
            Run(2,"retire-wrong");
            foreach(string issue in new[]{"regroup","drift","survives","linked","relinked","orphan"})Run(2,"retire-"+issue);
        }
        if(focus=="birth")
        {
            Run(2,"late");
            Run(3,null);
        }
        if(focus==null || focus=="pose" || focus=="birth")
            foreach(string issue in new[]{"host-wrong","host-side","guest-missing","guest-wrong","guest-side","guest-pose",
                "guest-template","guest-instantiate","guest-alias","guest-shared","guest-outside","guest-swapped","guest-array"})
                Run(2,"birth-"+issue);
        if(focus==null || focus=="pose")
            foreach(string issue in new[]{"ok","missing","range","absent","ignored","drift"})
                Run(2,"unitfog-"+issue);
        if(focus==null || focus=="pose")
            foreach(string issue in new[]{"ok","before","after","gone","position","rotation","scale"})
                Run(2,"pose-"+issue);
        if(focus==null || focus=="stock" || focus=="hud")
            foreach(string issue in new[]{"shape","overlap","ignored","capacity","wrong"})Run(2,"hud-"+issue);
        if(focus==null || focus=="stock")
        {
            foreach(string issue in new[]{"uninitialized","duplicate","foreign","gone","missing","prefab","wrong-type",
                "version","rebound","before","after","poll"})Run(2,"stock-"+issue);
            if(focus=="stock"){Run(3,"town");Run(2,"settlement");}
        }
        if(focus==null || focus=="garrison")
            foreach(string name in new[]{"destroyed","length","size","owner","count","generation","position","holder","index"})
                Run(2,"seat-"+name);
        if(focus==null || focus=="walls")
        {
            foreach(string name in new[]{"single","extra","missing","main","orientation","second","absent","catalog","view"})
                Run(2,"initial-"+name);
            Run(3,"walls");
            foreach(string name in new[]{"endpoints","duplicate","edge","catalog","snapshot","unknown","dangling",
                "redirect","reuse","host-view","guest-view","orphan","buffer-ambiguous","buffer-type",
                "buffer-closed","buffer-large","buffer-missing","buffer-world","buffer-target","buffer-model",
                "buffer-extra","buffer-gone"})Run(2,"walls-"+name);
        }
        if(focus==null || focus=="farm")
        {
            foreach(string name in new[]{"start","generation","host","ready","wire","catalog","missing"})
                Run(2,"field-"+name);
            Run(3,"farm");
            foreach(string name in new[]{"missing","duplicate","rotate","owner","pose","removal"})Run(2,"farm-"+name);
        }
        if(focus==null || focus=="upgrade")
        {
            Run(3,"upgrade");
            foreach(string name in new[]{"duplicate","idle","delete","spawn","site","facing","prefab","catalog","display","host-pose","guest-pose"})
                Run(2,"upgrade-link-"+name);
            foreach(string name in new[]{"missing","state","stock","marker","recipe"})Run(2,"upgrade-"+name);
        }
        if(focus==null || focus=="maintenance")
        {
            Run(3,"maintenance");
            foreach(string name in new[]{"missing","gate","global","direction","clock","marker","generation","gone"})
                Run(2,"maintenance-"+name);
        }
        if(focus==null || focus=="summon")Run(3,"summon");
        if(focus==null || focus=="spells")
        {
            Run(3,"spells");Run(2,"spell-price");Run(2,"spell-missing");Run(2,"spell-wrong");
            foreach(string issue in new[]{"pose","timer","fixed","parent","wrong","gone","generation","drift"})
                Run(2,"ray-"+issue);
            foreach(string issue in new[]{"catalog","ghost","rebound","missing","offset","duplicate","reused"})
                Run(2,"view-"+issue);
        }
        if(focus==null || focus=="selection")
        {Run(3,"selection");Run(2,"selection-length");Run(2,"selection-revision");}
        if(focus==null || focus=="pickup")
        {Run(3,"pickup");Run(2,"pickup-queue");Run(2,"pickup-credit");}
        if(focus==null || focus=="market")
        {Run(3,"market");Run(2,"market-quote");Run(2,"market-settle");}
        if(focus==null || focus=="crew")
            foreach(string issue in new[]{"wait","late-crew","missing","alias","null","reverse","double","kind"})
                Run(issue=="wait"?3:2,"embark-"+issue);
        if(focus==null || focus=="crew")
            foreach(string issue in new[]{"survived","killed","marked","alive","fake","sticky","bound","orphan"})
                Run(issue=="killed"?3:2,"loss-"+issue);
        if(focus==null || focus=="crew" || focus=="disband")
        {
            foreach(string issue in new[]{"host","guest","protected","price","reverse","sticky","population","omitted","double"})
                Run(issue=="guest"?3:2,"release-"+issue);
        }
        if(focus==null || focus=="crew")
            foreach(string issue in new[]{"orphan","map","missing","reverse","foreign","double","overflow","citizen",
                "ghost","prefab","kind","gone","version","late","ok","wire-owner","wire-kind","wire-worker"})Run(2,"crew-"+issue);
        if(focus==null || focus=="timer")
            foreach(string issue in new[]{"play","alias-speed","dirty","ignored","write-drift","live","reset-on-start","reset-time","reset-write"})
                Run(2,"speed-"+issue);
        if(focus==null || focus=="timer")
            foreach(string issue in new[]{"clear","shape","map","guest","late","prefab","missing","duplicate",
                "gone","version","paused","replaced","rollback","nan"})Run(2,"timer-"+issue);
        if(focus==null || focus=="skills" || focus=="timer")
        {SkillFailures();Run(3,"skills");Run(2,"skill-readback");}
        if(focus==null || focus=="heal")
        {Run(3,"heal");Run(2,"heal-receipt");}
        if(focus==null || focus=="pings")
        {PingFailures();Run(3,"pings");}
        if(focus==null || focus=="disband")
            foreach(var fault in new[]{"population","bound","resident"})Run(2,"disband-"+fault);
        if(focus==null || focus=="defense")
        {DefenseFailures();Run(2,"defense-drift");}
        if(focus==null || focus=="input")
        {Driver.EventOwnership();Run(2,"command-filter");Run(2,"command-version");Run(2,"command-wrong-box");}
    }

    static NativeGamePort AcquireGame(bool host,NativeWorldBinding binding)
    {
        return AcquireLocalGame(host,binding).CreateGamePort();
    }

    static Driver AcquireLocalGame(bool host,NativeWorldBinding binding)
    {
        var old=Native.Active;
        if(old.Host!=host || old.RawSequence!=binding.RawSequence || !binding.Matches())
            throw new Exception("foreign installer");
        var driver=new Driver(host,true,old.RawSequence,binding){ParallelHud=old.ParallelHud};
        if(Driver.FailLocalSetup)
        {
            driver.HoldDrain=true;
            if(host)driver.LostFilter=true;
            else driver.World.InputFiltered=false;
        }
        driver.CodecChecks=old.CodecChecks;
        driver.LoadChecks=old.LoadChecks;
        driver.CaptureChecks=old.CaptureChecks;
        driver.Tick=driver.LocalSteps=0;
        if(!host)driver.World.Binding=binding;
        return driver;
    }

    static void Main(string[] args)
    {
        NativeMapWorld.Register(AcquireGame);
        Console.WriteLine("Runtime "+Environment.Version);
        bool handoff=args.Length==1 && args[0]=="--handoff";
        bool commands=args.Length==1 && args[0]=="--commands";
        bool scenario=args.Length==2 && args[0]=="--scenario";
        if(!handoff && !commands && !scenario && args.Length!=0)throw new ArgumentException("Unknown suite");
        string focus=scenario?args[1]:null;
        if(handoff || args.Length==0 || focus=="frames")
        {
            foreach(string role in new[]{"host","guest"})
            {
                Run(2,"schedule-"+role+"-waiting");
                Run(2,"schedule-"+role+"-drop");
                Run(2,"running-"+role+"-retired");
                Run(2,"running-"+role+"-changed");
            }
            Run(2,"schedule-guest-prepare-fault");
            Run(2,"schedule-guest-preflight-fault");
            Run(2,"schedule-guest-submitted-fault");
            Run(2,"schedule-guest-inactive-scene");
            Run(2,"schedule-guest-inactive-ui");
            Run(2,"schedule-guest-map-size");
            foreach(var problem in new[]{"timer","hp","bar","version"})
                Run(2,"schedule-guest-display-"+problem);
            Run(2,"schedule-guest-bind-drift");
            Run(2,"schedule-guest-bind-lost");
            Run(2,"schedule-guest-marker-components");
            Run(2,"schedule-guest-marker-lost-unit");
            Run(2,"schedule-guest-duplicate-unload");
            Run(2,"claim-guest-sites");
            Run(2,"claim-host-sites");
            Run(2,"claim-guest-partial");
            Run(2,"claim-guest-displaced");
            Run(2,"claim-guest-table");
            foreach(string side in new[]{"host","guest"})
                foreach(string fault in new[]{"generation","role","closed","stop-receipt"})
                    Run(2,"claim-"+side+"-state-"+fault);
            foreach(string issue in new[]{"world","generation","entry","size","empty"})Run(2,"claim-guest-slot-"+issue);
            Run(2,"schedule-host-drain");
            Run(2,"schedule-guest-drain");
            Run(2,"running-host-unloading");
            Run(2,"running-guest-missing");
            Run(2,"running-guest-drift");
            Run(2,"frame-step");
            Run(3,"frame-late");
            Run(3,"frame-schema");
            Run(3,"frame-conflict");
            Run(2,"frame-final");
        }
        if(handoff || args.Length==0 || focus=="opening")
        {
            foreach(string issue in new[]{"missing","duplicate","retired","missing-list"})Run(2,"host-map-"+issue);
            foreach(string fault in new[]{"pair","catalog","host","health","orientation","position","replaced","late","wire","display-change"})
                Run(2,"building-"+fault);
            LoaderWindows();
            foreach(string fault in new[]{"missing","uncreated","empty","lost","unknown","shape","gone","live","kind","ambiguous","identity","alias","drift"})
                Run(2,"prefab-"+fault);
            RejectOpeningSpells();
            foreach(string issue in new[]{"clear","meteor","rain","ray","effect","summon","point",
                "late","guest","guest-late","query","version","payload","first"})
                Run(2,"opening-magic-"+issue);
        }
        if(handoff || args.Length==0 || focus=="queue")
            foreach(string issue in new[]{"missing","extra","short","overflow","reverse","group","point","direction",
                "target","late","kind","skill","world"})Run(2,"orders-"+issue);
        if(handoff || args.Length==0 || focus=="queue")
            foreach(string issue in new[]{"ok","capture","missing","head","order","direction","skill","target","kind"})
                Run(2,"queue-"+issue);
        if(handoff || args.Length==0 || focus=="visual")
            foreach(string issue in new[]{"range","self","gone","missing","prefab","timer","disabled","height","late"})
                Run(2,"visual-"+issue);
        if(handoff || args.Length==0 || focus=="index")
        {
            IndexFailures();
            Run(2,"host-registration");Run(2,"guest-registration");Run(2,"lost-registration");
            foreach(string fault in new[]{"shape","length","element","swap"})Run(2,"index-"+fault);
        }
        if(handoff || args.Length==0 || focus=="fog")
            foreach(string issue in new[]{"job","shape","size","disposed","copy","version",
                "guest-world","guest-enabled","guest-count","guest-stride","guest-invalid","guest-alias","guest-swap","guest-upload",
                "guest-mutate","guest-size","guest-late","late"})Run(2,"fog-"+issue);
        if(args.Length==0 || focus=="fog"){FogPages();Run(2,"fogview");}
        if(!handoff)CommandScenarios(focus);
        if(commands || scenario)
        {
            if(commands || focus=="input")NativeOrders();
            // Training and tower integration share a single three-player map.
            if(commands || focus=="population" || focus=="production" || focus=="garrison" || focus=="defense" || focus=="disband" || focus=="heal")
                Run(3,"production");
            if(checks==0)throw new ArgumentException("Unknown scenario");
            Console.WriteLine("Checks passed "+checks);
            return;
        }
        foreach(string fault in new[]{"host-timeout","guest-filter","guest-start","guest-abort","host-cancel","guest-swap","host-swap"})
            Run(2,"claim-"+fault);
        foreach(string fault in new[]{"host-filter","guest-filter","guest-cancel","host-cancel",
            "host-drift","host-lost","guest-lost","guest-identity","host-attach"})
            Run(2,"schedule-"+fault);
        foreach(string fault in new[]{"map-type","map-count","missing","duplicate","raw","parent",
            "enemy","component","prefab","kind","template","gone","version","wrong-box"})Run(2,"entity-"+fault);
        if(handoff)
        {
            Console.WriteLine("Checks passed "+checks);
            return;
        }
        UnitFailures();
        TownFailures();
        NativeOrders();
        PauseFailures();
        TraceSafety();
        var times=new double[]{0,20,20,0,20,20};
        CoopSession.CheckLiveness(31,times,54);
        try { CoopSession.CheckLiveness(31,times,62);throw new Exception("Missing heartbeat ignored"); }
        catch(TimeoutException){Check(true,"one lost guest cannot be kept alive by other players");}
        foreach(string fault in new[]{"host-start","capture","contract","zero","input","generation","raw","swap","guard","guest","pause",
            "manager","drain","explored","terrain","unit-pair","unit-health","unit-position","mutate-visual","host-drift",
            "schema","decoder","partial","drop","root","loader","baseline","cross-step"})Run(2,fault);
        Run(3,"waiting"); Run(2,"advance"); Run(2,"double"); Run(2,"start"); Run(2,"late");
        Run(3,"slow-pause"); Run(2,"omit"); Run(2,"pause-step"); Run(2,"tick-write");
        Run(3,"town"); Run(2,"settlement"); Run(3,"production");
        Run(2,null); Run(6,null);
        Console.WriteLine("Checks passed "+checks);
    }
}
