using System;
using System.Collections.Generic;
using DnoCoop.Il2Cpp;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Synthetic SaveLoadSystem and Unity native containers. The room, frozen
    // frame, lifetime of the save, actor lookup and handoff use NativeCapture.
    internal sealed class SessionCapture
    {
        internal const int SystemId=7300, Map=7301, Iterator=7302, Pair=7303, Mapping=7304,
            Initial=7305, Built=7306, Collected=7307, Defaults=7308, Common=7309,
            Difficulty=7310, Generator=7311, GeneratorData=7312, Array=7313, Row=7314;
        internal static int Open;
        readonly TestCoopSession.Driver owner;
        readonly List<KeyValuePair<int,P>> table=new List<KeyValuePair<int,P>>();
        object[] root,rows,row;
        int index=-1;
        bool allocated,iterating;

        internal SessionCapture(TestCoopSession.Driver driver){owner=driver;}

        void CheckOwner()
        {
            if(owner!=Native.Active || !owner.Host || !owner.Frozen || owner.Started!=1 ||
                owner.CurrentBoundary!=RootBoundary.Simulation || owner.Jobs!=2)
                throw new Exception("save outside frozen host jobs");
        }

        internal static string Shape(string type,string name)
        {
            switch(name)
            {
                case "Temp":return "Unity.Collections.AllocatorManager/AllocatorHandle";
                case "referenceId":case "currentSavesVersion":case "difficultyIndex":case "missionId":
                case "seedOverride":case "missionIndex":case "mapSeed":case "saveVersion":return "System.Int32";
                case "value__":return type=="Unity.Collections.Allocator"?"System.Int32":null;
                case "_saveStarted":case "_loadStarted":case "waveUnitsHealthIncrease":case "onlyCutscene":return "System.Boolean";
                case "_currentSettings":return "Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper";
                case "_defaultSettings":return "Components.SingletonComponents.DefaultSettingsSingletonManagedWrapper";
                case "\u0441ommonConfiguration":return "ScriptableObjectDefinitions.CommonConfigurationDefinition";
                case "missionConfiguration":return "ScriptableObjectDefinitions.MissionConfiguration";
                case "type":case "faction":
                    return type=="ScriptableObjectDefinitions.MissionConfiguration"?
                        type+(name=="type"?"/MissionType":"/GameFaction"):null;
                case "mapGenerator":return "ScriptableObjectDefinitions.MapGeneratorDefinition";
                case "data":return type=="ScriptableObjectDefinitions.MapGeneratorDefinition"?
                    "ScriptableObjectDefinitions.Structs.MapGeneratorData":null;
                case "corpsesSaveData":return "Utility.CorpseSaveData[]";
                case "activePerks":return "System.Int32[]";
                case "endlessOverrideSaveData":return "System.Nullable`1<ScriptableObjectDefinitions.ConfigOverrides.EndlessOverrideSaveData>";
                default:return null;
            }
        }

        internal object[] Read(NativeCapture capture)
        {
            CheckOwner();
            if(Open!=1 || allocated || iterating || capture.SaveContainer!=(P)Collected ||
                capture.Count!=table.Count || root==null)throw new Exception("unreleased host mapping or missing save");
            foreach(var entry in table)
            {
                ulong saved;
                ulong entity=Native.ReadUInt64(Native.Field(entry.Value,"m_RawData"));
                if(!capture.TryReference(owner.Generation,entity,out saved) || saved!=(ulong)entry.Key)
                    throw new Exception("wrong captured id or local generation");
            }
            return root;
        }

        void Add(int id,int entity){table.Add(new KeyValuePair<int,P>(id,(P)entity));}

        internal unsafe P Call(int obj,string name,P[] args)
        {
            if(obj==SystemId && name=="get_World")return owner.Pointer;
            CheckOwner();
            if(obj==SystemId && allocated && args.Length>=2 && args[0]==(P)Map)
            {
                var data=(P*)args[1];
                if(name=="BuildMapping" && *data==(P)Initial && table.Count==0)
                {
                    // Order intentionally differs from the serialized arrays.
                    if(owner.OpeningBuilding)Add(57,702);
                    if(owner.OpeningWalls)Add(58,893);
                    if(owner.OpeningCrew)Add(31,940);
                    if(owner.OpeningFarm)for(int i=4;i>=0;--i)Add(801+i,710+i);
                    if(owner.SaveFault!="missing")Add(owner.SaveFault=="duplicate"?57:42,701);
                    *data=(P)Built;
                    return P.Zero;
                }
                if(name=="CollectSaveData" && *data==(P)Built && args.Length==4 && root==null &&
                    *(P*)args[2]==(P)Defaults && *(P*)args[3]==(P)961)
                {
                    root=TestSessionMap.Root(6144,owner.OpeningBuilding,owner.OpeningFarm);
                    if(owner.SaveFault=="missing-list")root[17]=null;
                    ((object[])root[19])[1]=owner.ClockFault=="map"?1f:owner.SkillTime;
                    ((object[])root[19])[2]=300f;
                    if(owner.WrongTerrain)root[6]=new object[]{0};
                    if(owner.OpeningCrew)TestSessionMap.AddCrew(root,owner.CrewFault=="orphan");
                    if(owner.OpeningWalls)TestSessionMap.AddWall(root,owner.WallFault!="initial-single");
                    if(owner.OpeningOrders)root[50]=new object[]{TestSessionMap.Orders(57)};
                    *data=(P)Collected;
                    return P.Zero;
                }
            }
            if(obj==961 && name=="get_missionDifficultyConfiguration")return (P)Difficulty;
            if(obj==Array && name=="get_Length")return (P)rows.Length;
            if(obj==Array && name=="GetValueImpl")
            {
                row=(object[])rows[*(int*)args[0]];
                return (P)Row;
            }
            throw new Exception("unexpected save call "+obj+" "+name);
        }

        internal P Field(int obj,string name)
        {
            CheckOwner();
            if(obj==SystemId && (name=="_saveStarted" || name=="_loadStarted"))return P.Zero;
            if(obj==Defaults && name=="\u0441ommonConfiguration")return (P)Common;
            if(obj==Common && name=="currentSavesVersion")return (P)14;
            if(obj==961 && name=="missionConfiguration")return (P)161;
            if(obj==961 && name=="difficultyIndex")return (P)5;
            if(obj==161 && name=="type")return (P)2;
            if(obj==161 && (name=="faction" || name=="onlyCutscene"))return P.Zero;
            if(obj==Difficulty && name=="mapGenerator")return (P)Generator;
            if(obj==Generator && name=="data")return (P)GeneratorData;
            if(obj==GeneratorData && name=="seedOverride")return (P)381;
            if(obj==Mapping && name=="referenceId" && iterating)return (P)table[index].Key;
            if(obj==Row && name=="referenceId")return (P)(int)row[1];
            if(obj==Row && name=="isGhostCitizen")return (P)((bool)row[29]?1:0);
            if(obj==Collected)
            {
                switch(name)
                {
                    case "saveVersion":return (P)(int)root[0];
                    case "mapSeed":return (P)(int)root[1];
                    case "missionIndex":return (P)(int)root[2];
                    case "difficultyIndex":return (P)(int)root[3];
                    case "activePerks":return P.Zero;
                    case "endlessOverrideSaveData":return (P)163;
                    default:
                        for(int i=0;i<WorldContract.Root.Count;++i)
                            if(WorldContract.Root[i].Name==name)
                            {
                                rows=(object[])root[i];
                                return rows==null?P.Zero:(P)Array;
                            }
                        throw new Exception("unknown captured field "+name);
                }
            }
            throw new Exception("unexpected save field "+obj+" "+name);
        }

        internal unsafe P Value(int obj,string name,P[] args)
        {
            CheckOwner();
            if(obj==Map)
            {
                if(name==".ctor" && !allocated && *(int*)args[0]==1 && args[1]==(P)653)
                {allocated=true;return P.Zero;}
                if(name=="get_IsCreated")return (P)(allocated?1:0);
                if(!allocated)throw new Exception("closed map");
                if(name=="Count")return (P)table.Count;
                if(name=="GetEnumerator" && !iterating && index==-1){iterating=true;return (P)Iterator;}
                if(name=="get_Item" && iterating && args[0]==table[index].Value)return (P)Mapping;
                if(name=="Dispose" && !iterating){allocated=false;return P.Zero;}
            }
            if(obj==Iterator && iterating)
            {
                if(name=="MoveNext")return (P)(++index<table.Count?1:0);
                if(name=="get_Current" && index>=0 && index<table.Count)return (P)Pair;
                if(name=="Dispose"){iterating=false;return P.Zero;}
            }
            if(obj==Pair && name=="get_Key" && iterating)return table[index].Value;
            throw new Exception("unexpected host map operation "+name);
        }
    }

    internal static partial class Native
    {
        internal static P New(string type)
        {
            if(type!="Utility.SaveContainer" || !Active.Host || Active.Save==null || SessionCapture.Open!=0)
                throw new Exception("duplicate or guest host capture");
            return (P)SessionCapture.Initial;
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        internal SessionCapture Save;
        internal string SaveFault;
    }
}
