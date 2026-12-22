using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using DnoCoop.Core;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // The fake exposes getters and read-only counts only. Any call to
    // CompleteAllJobs, RunGame, an installer or a write fails this test.
    internal static unsafe class Native
    {
        const string Def = "ScriptableObjectDefinitions.", Single = "Components.SingletonComponents.";
        const string State = "Utility.EnumsStorage.WorldLoadState", Mission = Def + "MissionConfiguration";
        static readonly HashSet<string> declarations = new HashSet<string>();
        static readonly List<object> values = new List<object> { null };
        static readonly P World = Box("world"), Replacement = Box("replacement"), Menu = Box("menu"),
            Loader = Box("loader"), Save = Box("save"), Manager = Box("manager"), Current = Box("current"),
            Defaults = Box("defaults"), Difficulty = Box("difficulty"), Common = Box("common"),
            Generator = Box("generator"), Rules = Box("rules"), Preset = Box("preset");
        static readonly string[] states = { "Finished", "InstantiationProcessing", "ReadyToRun", "MapGenerationStart",
            "Prepare", "ObstaclesProcessing", "MapGenerationProcessing", "InstantiationStart" };
        internal static string Fault, Stage;
        internal static P Default;
        internal static P Submitted {get{return Current;}}
        internal static ulong Sequence;
        internal static int Pins, Queries, Revision, Seed;
        static int managerReads, loaderReads, settingsReads;
        internal static void Reset(string fault = "")
        {
            if (Pins != 0) throw new Exception("Retained handles " + Fault);
            Fault = fault;
            Stage = "ReadyToRun";
            Default = World;
            Sequence = 0;
            Revision = 219;
            Seed = 37;
            Queries = managerReads = loaderReads = settingsReads = 0;
        }

        static P Box(object o)
        {
            if (o == null) return P.Zero;
            values.Add(o);
            return (P)(values.Count - 1);
        }
        static object Get(P p) { return values[(int)p]; }
        internal static P Class(string name) { return Box(name); }
        internal static P TypeOf(string name) { return Class(name); }
        internal static P ExactObject(P p, P type)
        {
            if (p == P.Zero) throw new InvalidDataException("null " + Get(type));
            return p;
        }
        internal static P ExactMethod(P type, string name, bool isStatic, string result, params string[] args)
        {
            declarations.Add(Get(type) + "\t" + (isStatic ? "static method" : "method") + "\t" + name + "\t" +
                args.Length + "\t" + result + "\t" + string.Join(", ", args));
            return Box(name);
        }
        internal static string FieldShape(string type, string name)
        {
            string shape;
            switch (name)
            {
                case "inGame": case "inMapEditor": case "_saveStarted": case "_loadStarted": case "isNewGame":
                case "waveUnitsHealthIncrease": case "onlyCutscene": shape = "System.Boolean"; break;
                case "m_RawData": shape="System.UInt64";break;
                case "_worldLoadState": shape = State; break;
                case "_loadData": shape = "Components.RawComponents.LoadDataManagedWrapper"; break;
                case "_currentSettings": shape = Single + "CurrentSettingsSingletonManagedWrapper"; break;
                case "_defaultSettings": shape = Single + "DefaultSettingsSingletonManagedWrapper"; break;
                case "\u0441ommonConfiguration": shape = Def + "CommonConfigurationDefinition"; break;
                case "missionConfiguration": shape = Mission; break;
                case "activePerks": shape = Fault == "ABI" ? "System.Byte[]" : "System.Int32[]"; break;
                case "endlessOverride": shape = "System.Nullable`1<" + Def + "ConfigOverrides.EndlessOverride>"; break;
                case "type": shape = Mission + "/MissionType"; break;
                case "faction": shape = Mission + "/GameFaction"; break;
                case "difficulties": shape = Def + "DifficultyConfiguration[]"; break;
                case "mapGenerator": shape = Def + "MapGeneratorDefinition"; break;
                case "data": shape = Def + "Structs.MapGeneratorData"; break;
                case "currentSavesVersion": case "value__": case "difficultyIndex": case "missionId":
                case "seedOverride": shape = "System.Int32"; break;
                default:
                    if (type != State || !states.Contains(name)) throw new Exception(name);
                    shape = State;
                    break;
            }
            if (Fault != "ABI") declarations.Add(type + "\tfield\t" + name + "\t\t" + shape + "\t");
            return shape;
        }
        internal static void Verify(string path)
        {
            var needed = new HashSet<string>(declarations);
            foreach (string row in File.ReadLines(path))
            {
                var parts = row.Split('\t');
                if (parts.Length != 7) continue;
                var args = parts[6].Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries);
                needed.Remove(string.Join("\t", parts.Skip(1).Take(5)) + "\t" +
                    string.Join(", ", args.Select(a => a.Split(' ')[0])));
            }
            if (needed.Count != 0) throw new Exception("Missing static declarations " + string.Join("\n", needed));
            Console.WriteLine("PASS offline metadata " + declarations.Count + " declarations");
        }
        internal sealed class Ref : IDisposable
        {
            internal P Value;
            internal Ref(P p)
            {
                if (p == P.Zero) throw new InvalidDataException("Null handle");
                Value = p;
                ++Pins;
            }
            public void Dispose()
            {
                if (Value == P.Zero) throw new Exception("Double release");
                Value = P.Zero;
                --Pins;
            }
        }
        internal sealed class SingletonReader
        {
            internal SingletonReader()
            {
                ExactMethod(Class("Unity.Entities.ComponentType"), "ReadOnly", true, "Unity.Entities.ComponentType", "System.Type");
                ExactMethod(Class("Unity.Entities.EntityManager"), "CreateEntityQuery", false, "Unity.Entities.EntityQuery", "Unity.Entities.ComponentType[]");
                ExactMethod(Class("Unity.Entities.EntityQuery"), "CalculateEntityCount", false, "System.Int32");
                ExactMethod(Class("Unity.Entities.EntityQuery"), "Dispose", false, "System.Void");
            }
            internal P Open(P manager,string name)
            {
                if(name!=Single+"GameRunningSingleton" || RunningQuery!=P.Zero)throw new Exception("foreign query");
                return RunningQuery=Box(Count(manager,name));
            }
            internal int Count(P manager, string name)
            {
                if (manager != Manager || Pins < 2 || Default != World) throw new Exception("Unprotected query");
                ++Queries;
                if (name.StartsWith(Single, StringComparison.Ordinal))
                {
                    if(name==Single+"MapEditorRunningSingleton" || name==Single+"BeginMapEditorWorldLoadingSingleton" ||
                        name==Single+"BeginGameWorldUnloadingSingleton")
                        return Fault==name.Substring(Single.Length)?1:0;
                    if (Fault == name.Substring(Single.Length)) return 0;
                    if (Fault == "duplicate " + name.Substring(Single.Length)) return 2;
                    return 1;
                }
                return name == "Components.RawComponents." + Fault ? 1 : 0;
            }
        }
        internal static bool Alive(P p) { return p != P.Zero; }
        internal static int Int(P p) { return (int)Get(p); }
        internal static bool Bool(P p) { return (bool)Get(p); }
        internal static ulong ReadUInt64(P p) { return (ulong)Get(p); }
        internal static P Static(string type, string method)
        {
            if (method == "CurrentThreadIsMainThread") return Box(Fault != "thread");
            if (method == "get_DefaultGameObjectInjectionWorld") return Default;
            if (method == "get_Instance") return Fault == "no menu" ? P.Zero : Menu;
            throw new Exception("Unexpected static " + method);
        }
        internal static P StaticField(string type, string name)
        {
            if (type != State || !states.Contains(name)) throw new Exception(type + " " + name);
            return Box(25 + Array.IndexOf(states, name));
        }
        internal static P Field(P p, string name)
        {
            switch (name)
            {
                case "m_RawData":return Box(Fault=="null game"?0UL:(1UL<<40)+91);
                case "inGame": return Box(Fault != "outside game");
                case "inMapEditor": return Box(Fault == "editor");
                case "_worldLoadState": return Box(25 + Array.IndexOf(states, Stage));
                case "_saveStarted": case "_loadStarted": return Box(Fault == name);
                case "_loadData": return Fault == "loaded world" ? Box("load") : P.Zero;
                case "_defaultSettings": return Fault == "gone defaults" ? P.Zero : Defaults;
                case "_currentSettings": return Fault == "changed settings" && ++settingsReads > 1 ? Replacement : Current;
                case "\u0441ommonConfiguration": return Common;
                case "currentSavesVersion": return Box(Fault == "save version" ? 31 : 32);
                case "isNewGame": return Box(Fault != "not new");
                case "missionConfiguration": return Preset;
                case "type": return Box(Fault == "mode" ? 1 : 2);
                case "faction": return Box(Fault == "faction" ? 1 : 0);
                case "onlyCutscene": return Box(Fault == "cinematic");
                case "missionId": return Box(Fault == "map" ? 12 : -43);
                case "difficultyIndex": return Box(Fault == "difficulty" ? 0 : 1);
                case "difficulties": return Box(new[] { P.Zero, Difficulty });
                case "mapGenerator": return Fault == "no generator" ? P.Zero : Generator;
                case "data": return Box("map data");
                case "seedOverride": return Box(Seed);
                case "activePerks": return Box(Fault == "perks" ? new[] { 1 } : Fault == "duplicate perks" ?
                    new[] { 1, 1 } : Fault == "too many perks" ? new int[129] : new[] { 6, 1 });
                case "endlessOverride": return Fault == "no override" ? P.Zero : Rules;
                case "waveUnitsHealthIncrease":
                    if (Fault == "changed world") Default = Replacement;
                    if (Fault == "changed sequence") Sequence++;
                    if (Fault == "changed entities") Revision++;
                    return Box(Fault == "growth");
            }
            throw new Exception("Unknown field " + name);
        }
        internal static P RunningQuery;
        internal static P ValueCall(P p, string name)
        {
            if(p!=P.Zero && p==RunningQuery)
            {
                if(name=="CalculateEntityCount")return p;
                if(name=="GetSingletonEntity" && Int(p)==1)return Box("running");
                if(name=="Dispose"){RunningQuery=P.Zero;if(Fault=="marker-drift")++Revision;return P.Zero;}
                throw new Exception("unexpected game query");
            }
            if (p != Manager) throw new Exception("Unexpected manager");
            if (name == "get_World") return Fault == "manager" ? Replacement : World;
            if (name == "get_Version") return Box(Revision);
            throw new Exception("Unexpected operation " + name);
        }
        internal static P Call(P p, string name, params P[] args)
        {
            switch (name)
            {
                case "get_IsCreated": return Box(Fault != "disposed");
                case "get_SequenceNumber": return Box(Sequence);
                case "get_Version": return Box(Fault == "changed systems" ? ++managerReads : 407);
                case "get_EntityManager": return Manager;
                case "get_World": return Fault == "foreign " + Get(p) ? Replacement : World;
                case "GetExistingSystemManaged":
                    if ((string)Get(args[0]) == "Systems.GameWorldLoaderSystem")
                        return Fault == "no loader" ? P.Zero : Fault == "changed loader" && ++loaderReads > 1 ? Replacement : Loader;
                    if ((string)Get(args[0]) == "Systems.SaveLoadSystem") return Fault == "no save" ? P.Zero : Save;
                    break;
                case "get_missionDifficultyConfiguration": return Fault == "wrong choice" ? Replacement : Difficulty;
                case "get_GlobalFieldSizeSqr": return Box(Fault == "fog" ? 80 : 81);
                case "get_Length": return Box(((Array)Get(p)).Length);
                case "GetValueImpl":
                    object item = ((Array)Get(p)).GetValue(*(int*)args[0]);
                    return item is P ? (P)item : Box(item);
            }
            throw new Exception("Unexpected operation " + name);
        }
    }

    static class TestHostReadiness
    {
        static int checks;
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            Console.WriteLine("PASS " + name);
            ++checks;
        }
        static LobbySelection Selection()
        {
            return new LobbySelection { Kind = LobbyEntryKind.Map, Epoch = 3, Revision = 1, Map = -43,
                MapContentHash = new string('A', 64), Difficulty = 1,
                Options = new GameStartOptions { EndlessHealth = EndlessHealthRule.Fixed, Perks = new[] { 1, 6 }, Seed = 37 } };
        }
        static bool Read(NativeWorldBinding binding, LobbySelection selected, out int version)
        {
            return HostReadiness.TryRead(binding, selected, 32, 81, out version);
        }
        static bool Confirm(NativeWorldBinding binding, LobbySelection selected, Func<bool> frozen,
            Func<ulong?> completed, out ulong tick, out int version)
        {
            return HostReadiness.TryConfirmFrozen(binding, selected, 32, 81, frozen, completed, out tick, out version);
        }
        static void Reject(string name, Action probe)
        {
            try { probe(); }
            catch (InvalidDataException) { Check(Native.Pins == 1, "reject " + name); return; }
            throw new Exception("Expected rejection " + name);
        }
        static void Main(string[] args)
        {
            int v = -1;
            ulong tick = 0;
            Native.Reset("ABI");
            using (var b = new NativeWorldBinding()) Reject("ABI", () => Read(b, Selection(), out v));
            Native.Reset();
            using (var b = new NativeWorldBinding())
            {
                Check(b.RawSequence == 0 && Read(b, Selection(), out v) && v == 219 && Native.Pins == 1,
                    "bound first raw world zero, ready with canonical perk set");
                if (args.Length > 0) Native.Verify(args[0]);
                foreach (var stage in new[] { "Prepare", "MapGenerationStart", "MapGenerationProcessing", "InstantiationStart",
                    "InstantiationProcessing", "ObstaclesProcessing", "Finished" })
                {
                    Native.Stage = stage;
                    Native.Queries = 0;
                    Check(!Read(b, Selection(), out v) && v == 0 && Native.Queries == 0, "wait " + stage);
                }
                Native.Stage = "ReadyToRun";
                Native.Fault="LoadSceneInProgress";
                Check(HostReadiness.RunningGame(b)==(1UL<<40)+91 && !Read(b,Selection(),out v) && Native.Pins==1,
                    "live simulation blocked before scene readiness");
                Native.Fault="outside game";
                Check(HostReadiness.RunningGame(b)!=0,"live simulation blocked while menu still present");
                Native.Fault="GameRunningSingleton";
                Check(HostReadiness.RunningGame(b)==0,"loading may run while the game is absent");
                Native.Fault="duplicate GameRunningSingleton";
                Reject("ambiguous host during load",()=>HostReadiness.RunningGame(b));
                Native.Fault="null game";
                Reject("empty running token",()=>HostReadiness.RunningGame(b));
                Native.Fault="marker-drift";
                Reject("marker changed before query closed",()=>HostReadiness.RunningGame(b));
                Check(Native.Pins==1 && Native.RunningQuery==P.Zero,"release game marker on failure");
                Native.Revision=219;
                Native.Fault="BeginGameWorldUnloadingSingleton";
                Reject("unload cannot release simulation",()=>HostReadiness.RunningGame(b));
                Native.Fault="UnloadSceneData";
                string reason=null;
                Check(!HostReadiness.TryConfirmFrozen(b,Selection(),32,81,()=>true,()=>0UL,out tick,out v,
                    Native.Submitted,r=>reason=r,pending=>pending) && reason=="scene-exit" && tick==0 && v==0,
                    "submitted scene exit defers capture");
                Reject("wrong scene target",()=>HostReadiness.TryRead(b,Selection(),32,81,out v,
                    Native.Submitted,null,pending=>false));
                Reject("foreign scene submission",()=>HostReadiness.TryRead(b,Selection(),32,81,out v,
                    Native.Default,null,pending=>true));
                Native.Fault="UnloadSceneInProgress";
                Check(!HostReadiness.TryRead(b,Selection(),32,81,out v,Native.Submitted,null,pending=>pending),
                    "original scene exit in progress");
                Native.Fault="no menu";
                int confirmed=0;
                Check(HostReadiness.TryConfirmFrozen(b,Selection(),32,81,()=>true,()=>0UL,out tick,out v,
                    Native.Submitted,null,pending=>{++confirmed;return pending;}) && confirmed==2 && v==219,
                    "verify completed scene on both freeze observations");
                Reject("drift during scene check",()=>HostReadiness.TryRead(b,Selection(),32,81,out v,
                    Native.Submitted,null,pending=>{++Native.Revision;return false;}));
                Native.Revision=219;
                Check(HostReadiness.TryConfirmFrozen(b,Selection(),32,81,()=>true,()=>0UL,out tick,out v,Native.Submitted) &&
                    tick==0 && v==219 && Native.Pins==1,"matches the submitted host settings after menu destruction");
                Reject("foreign wrapper after menu destruction",()=>HostReadiness.TryRead(b,Selection(),32,81,out v,Native.Default));
                Native.Fault="";
                Native.Stage = "unrecognised";
                Reject("unknown loader state", () => Read(b, Selection(), out v));
                Native.Stage = "ReadyToRun";
                foreach (var fault in new[] { "no menu", "outside game", "no loader", "GameRunningSingleton",
                    "LoadSceneData", "LoadSceneInProgress" })
                {
                    Native.Fault = fault;
                    Check(!Read(b, Selection(), out v) && v == 0 && Native.Pins == 1, "wait " + fault);
                }
            }
            foreach (var fault in new[] { "MapEditorRunningSingleton","BeginMapEditorWorldLoadingSingleton","BeginGameWorldUnloadingSingleton",
                "thread", "disposed", "editor", "manager", "foreign loader", "foreign save",
                "duplicate GameRunningSingleton", "duplicate DefaultSettingsSingleton", "duplicate CurrentSettingsSingleton",
                "DefaultSettingsSingleton", "CurrentSettingsSingleton", "UnloadSceneData", "UnloadSceneInProgress", "LoadData",
                "loaded world", "_saveStarted", "_loadStarted", "no save", "gone defaults", "not new", "save version",
                "mode", "faction", "cinematic", "map", "difficulty", "wrong choice", "fog", "no generator", "perks",
                "duplicate perks", "too many perks", "growth", "no override", "changed world", "changed sequence",
                "changed entities", "changed systems", "changed loader", "changed settings" })
            {
                Native.Reset();
                using (var b = new NativeWorldBinding())
                {
                    Native.Fault = fault;
                    Reject(fault, () => Read(b, Selection(), out v));
                }
            }
            Native.Reset();
            Native.Sequence = 1UL << 42;
            using (var b = new NativeWorldBinding())
            {
                var selected = Selection();
                Check(Read(b, selected, out v), "native sequence is 64-bit");
                Native.Seed = 0;
                Reject("fixed seed changed", () => Read(b, selected, out v));
                selected.Options.Seed = 0;
                Check(Read(b, selected, out v), "random override remains zero");
                Native.Seed = selected.Options.Seed = 37;
                Native.Fault = "growth";
                selected.Options.EndlessHealth = EndlessHealthRule.Growing;
                Check(Read(b, selected, out v), "growth setting matches the lobby");
                Native.Fault = "";
                selected.Options.EndlessHealth = EndlessHealthRule.Fixed;
                var unknown = Selection();
                unknown.MapContentHash = new string('0', 64);
                Reject("unresolved map", () => Read(b, unknown, out v));
                Reject("invalid dimensions", () => HostReadiness.TryRead(b, selected, 32, 4194305, out v));
                bool blocked = false;
                var worker = new Thread(() => {
                    try { int other; Read(b, selected, out other); }
                    catch (InvalidDataException) { blocked = true; }
                });
                worker.Start();
                worker.Join();
                Check(blocked, "managed thread ownership required");
                Native.Queries = 0;
                Check(!Confirm(b, selected, null, () => 1UL, out tick, out v) &&
                    !Confirm(b, selected, () => false, () => 1UL, out tick, out v) &&
                    !Confirm(b, selected, () => true, null, out tick, out v) &&
                    !Confirm(b, selected, () => true, () => null, out tick, out v) && Native.Queries == 0,
                    "no freeze or logical tick evidence cannot confirm a world");
                Check(Confirm(b, selected, () => true, () => 0UL, out tick, out v) && tick == 0 && v == 219,
                    "first frozen boundary with explicit logical tick zero");
                Check(Confirm(b, selected, () => true, () => 1UL << 48, out tick, out v) && tick == 1UL << 48 && v == 219,
                    "uses explicit completed simulation tick, not manager or system revision");
                Reject("tick sentinel", () => Confirm(b, selected, () => true, () => ulong.MaxValue, out tick, out v));
                ulong n = 0;
                Reject("tick advanced", () => Confirm(b, selected, () => true, () => n++, out tick, out v));
                int calls = 0;
                Reject("scheduler resumed", () => Confirm(b, selected, () => ++calls == 1, () => 0UL, out tick, out v));
                Reject("selection changed by first callback", () => Confirm(b, selected,
                    () => { selected.Revision++; return true; }, () => 0UL, out tick, out v));
                calls = 0;
                Reject("structural change while frozen", () => Confirm(b, selected,
                    () => { if (++calls == 2) Native.Revision++; return true; }, () => 0UL, out tick, out v));
                calls = 0;
                Reject("structural change at final callback", () => Confirm(b, selected,
                    () => { if (++calls == 3) Native.Revision++; return true; }, () => 0UL, out tick, out v));
                calls = 0;
                Reject("selection change while frozen", () => Confirm(b, selected,
                    () => { if (++calls == 2) selected.Revision++; return true; }, () => 0UL, out tick, out v));
                Check(tick == 0 && v == 0, "failed confirmation returns no usable stamp");
            }
            Check(Native.Pins == 0, "all local handles released");
            Console.WriteLine("Checks passed " + checks);
        }
    }
}
