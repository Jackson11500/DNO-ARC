using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DnoCoop.Core;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed class Room
    {
        internal bool IsHost = true, Started = true, HandedOff, Ready = true;
        internal LobbySelection Selection;
    }

    // Synthetic handles only. Unknown runtime calls, unrecognised fields and
    // any attempt to use KeyValue.get_Value fail the test immediately.
    internal static unsafe class Native
    {
        const string Settings = "Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper";
        const string Defaults = "Components.SingletonComponents.DefaultSettingsSingletonManagedWrapper";
        const string Rules = "ScriptableObjectDefinitions.ConfigOverrides.EndlessOverrideSaveData";
        static readonly List<string> types = new List<string> { "" };
        static readonly Dictionary<P, string[]> signatures = new Dictionary<P, string[]>();
        static readonly HashSet<string> members = new HashSet<string>();
        static readonly P Manager = (P)403, Map = (P)404, Cursor = (P)405;
        static readonly P SaveSystem = (P)406, Loader = (P)407, Initial = (P)408, Built = (P)409;
        static readonly P Current = (P)410, Default = (P)411, Corpses = (P)412, Perks = (P)413;
        internal static readonly P World = (P)401, Collected = (P)402;
        internal const ulong Generation = (1UL << 34) + 3;
        internal static ulong RawSequence;
        internal const ulong KeyA = (1UL << 32) + 27, KeyB = (2UL << 32) + 27;
        internal static int Pins, Maps, Iterators, Completes, Writes, Calls, Reads;
        internal static string Fault;
        static int index, versionReads, seed, buildStage, worldPins;

        internal static void Reset(string fault)
        {
            if (Pins != 0 || Maps != 0 || Iterators != 0 || worldPins != 0) throw new Exception("Leaked handle after " + Fault);
            Fault = fault;
            RawSequence = fault.StartsWith("first world", StringComparison.Ordinal) ? 0UL : (1UL << 39) + 3;
            versionReads = Completes = Writes = Calls = Reads = index = buildStage = 0;
            seed = Fault == "zero seed" ? 0 : Fault == "conflicting seed" ? 30 : 17;
        }
        internal static P Class(string name)
        {
            if (!types.Contains(name)) types.Add(name);
            return (P)types.IndexOf(name);
        }
        internal static P TypeOf(string name) { return Class(name); }
        internal static void ValueClass(P k) { if (k == P.Zero) throw new Exception("Missing type"); }
        internal static P ExactObject(P value, P type)
        {
            if (type == P.Zero || value == P.Zero) throw new InvalidDataException("Null object");
            if (types[(int)type] == "Utility.SaveContainer" && value != Collected && value != Built)
                throw new Exception("Wrong save ref argument");
            return value;
        }
        internal static P ExactMethod(P klass, string name, bool isStatic, string result, params string[] args)
        {
            string type = types[(int)klass].Split('<')[0];
            string key = type + "\t" + (isStatic ? "static method" : "method") + "\t" + name + "\t" + args.Length;
            // The offline table leaves four generic method signatures open.
            // Check their declarations, not the runtime's AOT instantiation.
            string declaration = result, parameters = String.Join(", ", args);
            if (type.StartsWith("Unity.Collections."))
            {
                if (name == "get_Item") { declaration = "#5966"; parameters = "#4062"; }
                if (name == "GetEnumerator") declaration = "#13550";
                if (name == "get_Current") declaration = "#21300";
                if (name == "get_Key") declaration = "#3986";
            }
            members.Add(key + "\t" + declaration + "\t" + parameters);
            P method = (P)(10000 + signatures.Count);
            signatures[method] = new[] { result }.Concat(args).ToArray();
            return method;
        }
        internal static P ParameterClass(P method, uint i) { return Class(signatures[method][i + 1]); }
        internal static P ReturnClass(P method) { return Class(signatures[method][0]); }

        internal static string FieldShape(string type, string name)
        {
            string shape;
            switch (name)
            {
                case "Temp": shape = "Unity.Collections.AllocatorManager/AllocatorHandle"; break;
                case "m_RawData": shape = Fault == "wrong ABI" ? "System.UInt32" : "System.UInt64"; break;
                case "referenceId": case "currentSavesVersion": case "difficultyIndex": case "missionId":
                case "seedOverride": case "missionIndex": case "mapSeed": case "saveVersion": case "value__":
                    shape = "System.Int32"; break;
                case "_saveStarted": case "_loadStarted": case "waveUnitsHealthIncrease": shape = "System.Boolean"; break;
                case "_worldLoadState": shape = "Utility.EnumsStorage.WorldLoadState"; break;
                case "_currentSettings": shape = Settings; break;
                case "_defaultSettings": shape = Defaults; break;
                case "\u0441ommonConfiguration": shape = "ScriptableObjectDefinitions.CommonConfigurationDefinition"; break;
                case "missionConfiguration": shape = "ScriptableObjectDefinitions.MissionConfiguration"; break;
                case "type": shape = "ScriptableObjectDefinitions.MissionConfiguration/MissionType"; break;
                case "faction": shape = "ScriptableObjectDefinitions.MissionConfiguration/GameFaction"; break;
                case "onlyCutscene": shape = "System.Boolean"; break;
                case "mapGenerator": shape = "ScriptableObjectDefinitions.MapGeneratorDefinition"; break;
                case "data": shape = "ScriptableObjectDefinitions.Structs.MapGeneratorData"; break;
                case "corpsesSaveData": shape = "Utility.CorpseSaveData[]"; break;
                case "activePerks": shape = "System.Int32[]"; break;
                case "endlessOverrideSaveData": shape = "System.Nullable`1<" + Rules + ">"; break;
                default: throw new Exception(name);
            }
            members.Add(type + "\tfield\t" + name + "\t\t" + shape + "\t");
            return shape;
        }
        internal static void Verify(string path)
        {
            var required = new HashSet<string>(members);
            foreach (string row in File.ReadLines(path))
            {
                string[] parts = row.Split('\t');
                if (parts.Length != 7) continue;
                var args = parts[6].Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries);
                required.Remove(String.Join("\t", parts.Skip(1).Take(5)) + "\t" +
                    String.Join(", ", args.Select(a => a.Split(' ')[0])));
            }
            if (required.Count != 0) throw new Exception("Missing metadata: " + String.Join("\n", required));
            Console.WriteLine("PASS offline metadata: {0} declarations including four open generic methods", members.Count);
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
            internal int Count(P m, string name)
            {
                if (m != Manager || Completes != 1) throw new Exception("Query before jobs completed");
                return Fault == name.Substring(name.LastIndexOf('.') + 1) ? 0 : 1;
            }
        }
        internal sealed class Ref : IDisposable
        {
            internal P Value;
            internal Ref(P obj)
            {
                if (obj == P.Zero) throw new Exception("Null reference");
                if (obj == Cursor && Fault == "cursor handle") throw new InvalidDataException("No handle");
                Value = obj;
                ++Pins;
                if (obj == World) ++worldPins;
            }
            public void Dispose()
            {
                if (Value == P.Zero) throw new Exception("Double release");
                if (Value == World) --worldPins;
                Value = P.Zero;
                --Pins;
            }
        }
        internal static int Int(P p) { return (int)p; }
        internal static bool Bool(P p) { return p != P.Zero; }
        static P Flag(bool value) { return (P)(value ? 1 : 0); }
        internal static P Unbox(P p) { return p; }
        internal static ulong ReadUInt64(P p) { return (ulong)(long)p; }
        internal static bool Alive(P obj) { return obj != P.Zero; }
        internal static P New(string name)
        {
            if (name != "Utility.SaveContainer" || Completes != 1) throw new Exception("Premature save allocation");
            return Initial;
        }
        internal static P EmptyBox(P type)
        {
            if (Completes != 1) throw new Exception("Premature allocation");
            return Map;
        }
        internal static P Static(string type, string method)
        {
            ++Calls;
            if (method == "CurrentThreadIsMainThread") return Flag(Fault != "worker thread");
            if (method == "get_DefaultGameObjectInjectionWorld")
            {
                if (Fault == "world changed") return P.Zero;
                if ((Fault == "first world replaced on drain" && Completes != 0) ||
                    (Fault == "first world replaced after mapping" && buildStage == 1) ||
                    (Fault == "first world replaced after collect" && buildStage == 2) ||
                    (Fault == "first world replaced on release" && buildStage == 2 && Maps == 0)) return (P)999;
                return World;
            }
            throw new Exception(method);
        }
        internal static P StaticField(string type, string name)
        {
            ++Calls;
            if (name == "ReadyToRun") return (P)8;
            if (name == "Temp") return (P)2;
            throw new Exception(name);
        }
        internal static void PutInt(P obj, string name, int value)
        {
            if (obj != Collected || name != "mapSeed" || seed != 0) throw new Exception("Unexpected mutation");
            ++Writes;
            seed = value;
        }
        internal static P Field(P obj, string name)
        {
            ++Calls;
            if (obj == P.Zero) throw new InvalidDataException("Missing receiver");
            if(obj==Collected && Fault=="null "+name)return P.Zero;
            switch (name)
            {
                case "_saveStarted": return Flag(Fault == "saving");
                case "_loadStarted": return Flag(Fault == "loading");
                case "_worldLoadState": return (P)(Fault == "world not ready" ? 2 : 8);
                case "_defaultSettings": return Default;
                case "_currentSettings":
                    return buildStage == 1 && Fault == "replaced during build" ||
                        buildStage == 2 && Fault == "replaced during collect" ? (P)889 : Current;
                case "\u0441ommonConfiguration": case "missionConfiguration": case "mapGenerator": case "data": return (P)100;
                case "currentSavesVersion": return (P)(Fault == "live version" ? 6 : 7);
                case "missionId": return (P)(Fault == "live map" ? 3 : 4);
                case "type": return (P)(Fault == "campaign" ? 1 : 2);
                case "faction": return Flag(Fault == "undead");
                case "onlyCutscene": return Flag(Fault == "cutscene");
                case "difficultyIndex": return (P)(Fault == (obj == Current ? "live difficulty" : "saved difficulty") ? 0 : 5);
                case "seedOverride": return (P)(Fault == "live seed" ? 55 : 17);
                case "saveVersion": return (P)(Fault == "saved version" ? 8 : 7);
                case "missionIndex": return (P)(Fault == "saved map" ? 3 : 4);
                case "mapSeed": return (P)seed;
                case "activePerks": return Perks;
                case "endlessOverrideSaveData": return Fault == "no growth rule" ? P.Zero : (P)90;
                case "waveUnitsHealthIncrease": return Flag(Fault == "growth");
                case "units": return (P)111;
                case "buildings": return (P)112;
                case "farms": return (P)115;
                case "citizens": return (P)117;
                case "isGhostCitizen": return Fault=="missing crew"?(P)1:P.Zero;
                case "corpsesSaveData": return Corpses;
                case "m_RawData":
                    if (obj!=(P)601 && obj!=(P)602)throw new Exception("not an entity copy");
                    if (Fault=="late generation" && Maps==0 && obj==(P)602)return (P)(long)KeyA;
                    return (P)(long)(Fault == "zero key" ? 0 : obj==(P)601 || Fault == "duplicate key" ? KeyA : KeyB);
                case "referenceId":
                    if (obj == (P)116 || obj == (P)118) return (P)103;
                    if (obj == (P)113) return (P)101;
                    if (obj == (P)114) return (P)(Fault=="miss actor"?103:Fault=="duplicate actor"?101:102);
                    if (obj == (P)91) return (P)(Fault == "invalid corpse" ? 0 : 801);
                    return (P)(Fault == "zero ref" ? 0 : Fault == "duplicate ref" ? 101 : index + 100);
                default:
                    if(obj==Collected && NativeSaveFacts.RequiredArrays.Contains(name))return (P)119;
                    throw new Exception(name);
            }
        }
        internal static P Call(P obj, string method, params P[] args)
        {
            ++Calls;
            switch (method)
            {
                case "get_IsCreated":
                    return Flag(Fault != "stale world" && !(Fault == "first world disposed after collect" && buildStage == 2));
                case "get_SequenceNumber":
                    if (obj != World || worldPins != 1) throw new Exception("Unrooted or wrong world");
                    bool drift = Fault == "wrong generation" ||
                        (Fault == "first world drift on drain" && Completes != 0) ||
                        (Fault == "first world drift on release" && buildStage == 2 && Maps == 0);
                    return (P)(long)(drift ? RawSequence + 1 : RawSequence);
                case "get_EntityManager": return Manager;
                case "GetExistingSystemManaged": return types[(int)args[0]] == "Systems.SaveLoadSystem" ? SaveSystem : Loader;
                case "get_World": return Fault == "wrong system" && obj == SaveSystem ? P.Zero : World;
                case "get_missionDifficultyConfiguration": return (P)93;
                case "BuildMapping":
                    if (obj != SaveSystem || args[0] != Map || *(P*)args[1] != Initial || Maps != 1 || Completes != 1)
                        throw new Exception("BuildMapping ABI mismatch");
                    if (Fault == "build") throw new InvalidDataException("BuildMapping failed");
                    *(P*)args[1] = Built;
                    buildStage = 1;
                    return P.Zero;
                case "CollectSaveData":
                    if (obj != SaveSystem || args[0] != Map || *(P*)args[1] != Built || *(P*)args[2] != Default ||
                        *(P*)args[3] != Current || buildStage != 1) throw new Exception("CollectSaveData ABI mismatch");
                    if (Fault == "collect") throw new InvalidDataException("CollectSaveData failed");
                    *(P*)args[1] = Fault == "null save" ? P.Zero : Collected;
                    if (Fault == "replaced settings") *(P*)args[3] = P.Zero;
                    buildStage = 2;
                    return P.Zero;
                case "get_Length":
                    if (obj == (P)117) return (P)1;
                    if (obj == (P)115) return Fault=="missing field"?(P)1:P.Zero;
                    if (obj == (P)111 || obj == (P)112) return (P)1;
                    if (obj == Perks) return (P)(Fault == "perks overflow" ? 129 : 2);
                    if (obj == Corpses) return (P)(Fault == "duplicate corpse" ? 2 : 1);
                    break;
                case "GetValueImpl":
                    if (obj == (P)117) return (P)118;
                    if (obj == (P)115) return (P)116;
                    if (obj == (P)111 || obj == (P)112) return (P)((int)obj+2);
                    if (obj == Corpses) return (P)91;
                    if (obj == Perks) return (P)(*(int*)args[0] == 0 || Fault == "perks" ? 56 : 21);
                    break;
            }
            throw new Exception(method);
        }
        internal static P ValueCall(P obj, string method, params P[] args)
        {
            ++Calls;
            switch (method)
            {
                case "get_World":
                    return Fault == "wrong manager" || (Fault == "first world manager changed" && Completes != 0)
                        ? P.Zero : World;
                case "CompleteAllJobs": ++Completes; return P.Zero;
                case "get_Version": return (P)(++versionReads > 1 && Fault == "manager version changed" ? 9 : 8);
                case "get_ToAllocator": return (P)(Fault == "wrong temp" ? 4 : 2);
                case ".ctor":
                    if (obj != Map || *(int*)args[0] != 1 || args[1] != (P)2) throw new Exception("Map constructor ABI mismatch");
                    if (Fault != "allocation") ++Maps;
                    if (Fault == "ctor throws") throw new InvalidDataException("ctor failed after allocation");
                    return P.Zero;
                case "get_IsCreated": return Flag(Maps == 1);
                case "Count":
                    if (buildStage != 2 || Maps != 1) throw new Exception("Invalid map read");
                    return (P)(Fault == "oversized" ? 500001 : Fault == "empty" ? 0 :
                        Fault == "long" ? 3 : Fault == "short" ? 1 : 2);
                case "GetEnumerator": ++Iterators; return Cursor;
                case "MoveNext":
                    if (obj != Cursor || Iterators != 1) throw new Exception("Cursor not live");
                    if (Fault == "iterator") throw new InvalidDataException("MoveNext failed");
                    return Flag(++index <= 2);
                case "get_Current": return (P)94;
                case "get_Key": return (P)(600 + index);
                case "Exists": return Flag(Fault != "missing entity" &&
                    !(Fault=="gone on release" && Maps==0 && args[0]==(P)602));
                case "get_Item":
                    if (obj != Map || args[0] != (P)(600 + index)) throw new Exception("Unrelated map key");
                    ++Reads;
                    return (P)(700 + index);
                case "Dispose":
                    if (obj == Cursor) --Iterators;
                    else if (obj == Map && Iterators == 0) --Maps;
                    else throw new Exception("Invalid release order");
                    if (obj == Cursor && Fault == "cursor disposal") throw new InvalidDataException("Cursor disposal error");
                    if (obj == Map && Fault == "map disposal") throw new InvalidDataException("Map disposal error");
                    return P.Zero;
            }
            throw new Exception(method);
        }
    }

    internal static class TestNativeCapture
    {
        static int checks;
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("FAIL " + name);
            ++checks;
            Console.WriteLine("PASS " + name);
        }
        static NativeCapture Capture(string fault,Action<int,P> actor=null)
        {
            Native.Reset(fault);
            var selection = new LobbySelection { Kind = LobbyEntryKind.Map, Revision = 1, Epoch = 1, Map = 4, Difficulty = 5,
                MapContentHash = new string('1', 64), Options = new GameStartOptions {
                    Seed = 17, Perks = new[] { 21, 56 }, EndlessHealth = EndlessHealthRule.Fixed } };
            if (fault == "missing hash") selection.MapContentHash = new string('0', 64);
            if (fault == "missing rule") selection.Options.EndlessHealth = EndlessHealthRule.NotApplicable;
            var room = new Room { Selection = selection.Freeze(), IsHost = fault != "guest", Started = fault != "not started",
                HandedOff = fault == "after handoff", Ready = fault != "missing ready" };
            if (fault == "different epoch") room.Selection.Epoch++;
            int boundary = 0;
            return NativeCapture.Capture(room, selection, Native.World,
                fault == "zero generation" ? 0UL : Native.Generation, Native.RawSequence, 7,
                fault=="missing start" ? P.Zero : fault=="foreign start" ? (P)889 : (P)410,
                delegate {
                    ++boundary;
                    return fault != "unfrozen" && !(boundary == 2 && fault == "lost boundary before save") &&
                        !(Native.Reads==2 && Native.Maps==0 && fault == "lost boundary after save") &&
                        !(Native.Maps==1 && Native.Reads==0 && fault=="lost boundary after build");
                }, () => fault != "not verified",actor);
        }
        static void Reject(string fault, bool noNativeCalls)
        {
            bool failed = false;
            try { using (var result = Capture(fault)) { } }
            catch (InvalidDataException) { failed = true; }
            Check(failed && (!noNativeCalls || Native.Calls == 0) && Native.Pins == 0 && Native.Maps == 0 &&
                Native.Iterators == 0 && Native.Writes == 0, "reject + clean: " + fault);
        }
        static void Main(string[] args)
        {
            string diagnostic = "";
            Native.Reset("");
            NativeCapture.Inspect(s => diagnostic = s);
            Check(diagnostic.Contains("signatures matched") && Native.Calls == 0 && Native.Pins == 0, "signature-only inspection");
            if (args.Length != 0) Native.Verify(args[0]);
            Native.Reset("wrong ABI");
            NativeCapture.Inspect(s => diagnostic = s);
            Check(diagnostic.Contains("m_RawData") && Native.Calls == 0, "inspection reports ABI error without world access");

            int selected=0;
            using(var mapped=Capture("",(key,entity)=>{
                if(Native.Maps!=0 || Native.Iterators!=0 || key!=101+selected || (int)entity!=key+500)
                    throw new Exception("stale or unrelated mapping");
                selected++;
            }))Check(selected==2 && Native.Pins==1,"stable entity copies published only after temporary mapping release");
            foreach(var mode in new[]{"null units","null navigations","null corpsesSaveData","miss actor","duplicate actor",
                "read failure","missing field","missing crew",
                "duplicate ref","duplicate key","late generation","gone on release","cursor disposal","map disposal",
                "first world replaced on release","lost boundary after save","lost boundary after build"})
            {
                int handed=0;
                try
                {
                    using(var failed=Capture(mode,(key,entity)=>{
                        ++handed;
                        if(mode=="read failure")throw new InvalidDataException("interrupted read");
                    }))throw new Exception("accepted bad mapping");
                }
                catch(InvalidDataException){}
                Check(handed==(mode=="read failure"?1:0) && Native.Pins==0 && Native.Maps==0 && Native.Iterators==0,
                    "no partial map publication and no leaked entity on "+mode);
            }
            var snapshot = Capture("");
            ulong id;
            Check(Native.Pins == 1 && Native.Maps == 0 && Native.Iterators == 0 && Native.Reads == 2 &&
                Native.Writes == 0 && Native.Completes == 1 && snapshot.SaveContainer == Native.Collected,
                "collect once, ref replacements retained and map released");
            Check(snapshot.Count == 2 && snapshot.TryReference(Native.Generation, Native.KeyA, out id) && id == 101 &&
                snapshot.TryReference(Native.Generation, Native.KeyB, out id) && id == 102, "entity version bits preserved");
            Check(!snapshot.TryReference(Native.Generation + 1, Native.KeyA, out id) && id == 0 &&
                !snapshot.TryReference(Native.Generation, 27, out id), "reject stale worlds and partial entity IDs");
            Check(!snapshot.TryReference(Native.RawSequence, Native.KeyA, out id) && id == 0,
                "raw world sequence cannot address local generation");
            Check(snapshot.CorpseReferences.Single() == 801, "corpse IDs");
            snapshot.Dispose();
            snapshot.Dispose();
            bool disposed = false;
            try { var unused = snapshot.SaveContainer; } catch (ObjectDisposedException) { disposed = true; }
            Check(disposed && Native.Pins == 0 && snapshot.Count == 0 &&
                !snapshot.TryReference(Native.Generation, Native.KeyA, out id), "disposed snapshot is unusable");
            using (var first = Capture("first world"))
                Check(Native.RawSequence == 0 && first.TryReference(Native.Generation, Native.KeyA, out id) &&
                    id == 101 && !first.TryReference(0, Native.KeyA, out id) && id == 0,
                    "first Unity world maps entities only under its nonzero local generation");
            using (var corrected = Capture("zero seed"))
                Check(Native.Writes == 1 && Native.Int(Native.Field(corrected.SaveContainer, "mapSeed")) == 17,
                    "known seed applied only to private snapshot");

            foreach (var fault in new[] { "guest", "not started", "after handoff", "missing ready", "different epoch",
                "missing hash", "missing rule", "not verified", "unfrozen", "zero generation", "missing start" }) Reject(fault, true);
            foreach (var fault in new[] { "first world replaced on drain", "first world replaced after mapping",
                "first world replaced after collect", "first world disposed after collect", "first world drift on drain",
                "first world manager changed", "foreign start", "replaced during build", "replaced during collect" })
            {
                Reject(fault, false);
                Check(Native.Reads == 0, "never read mappings from stale world: " + fault);
            }
            Reject("first world replaced on release", false);
            Reject("first world drift on release", false);
            foreach (var fault in new[] { "worker thread", "wrong ABI", "world changed", "stale world", "wrong generation",
                "wrong manager", "wrong system", "GameRunningSingleton", "DefaultSettingsSingleton", "CurrentSettingsSingleton",
                "lost boundary before save", "lost boundary after save", "saving", "loading", "world not ready", "live version",
                "campaign", "undead", "cutscene", "live map", "live difficulty", "live seed", "wrong temp",
                "allocation", "ctor throws", "build", "collect", "cursor handle", "cursor disposal", "map disposal",
                "replaced settings", "null save", "saved version", "saved map", "saved difficulty", "conflicting seed",
                "perks overflow", "perks", "growth", "no growth rule", "duplicate corpse", "invalid corpse",
                "empty", "oversized", "long", "short", "iterator", "zero key", "duplicate key", "missing entity",
                "zero ref", "duplicate ref", "manager version changed" }) Reject(fault, false);
            Console.WriteLine("Checks passed " + checks);
        }
    }
}
