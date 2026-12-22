using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static unsafe partial class Native
    {
        internal static Ref NewRecordArray(P type,int count)
        {
            return new Ref(Need(il2cpp_array_new(type,(UIntPtr)(uint)count),"record array"));
        }

        // Only copy the locally decoded, pinned scalar arrays. Check the
        // destination type and length before invoking the exact overload.
        internal static Ref CopyRecordGrid(Array data)
        {
            bool ints=data is int[];
            if(!ints && !(data is float[]))throw new InvalidDataException("Invalid map grid type");
            int count=data.Length;
            if(count==0 || count>WorldPackLimits.MaxArrayItems)throw new InvalidDataException("Invalid map grid length");
            string name=ints?"System.Int32":"System.Single";
            P copy=ExactMethod(Class("System.Runtime.InteropServices.Marshal"),"Copy",true,
                "System.Void","System.IntPtr",name+"[]","System.Int32","System.Int32");
            var result=NewRecordArray(Class(name),count);
            try
            {
                P array=ExactObject(result.Value,ParameterClass(copy,1));
                if(Int(Call(array,"get_Length"))!=count)throw new InvalidDataException("Invalid map grid allocation");
                var handle=System.Runtime.InteropServices.GCHandle.Alloc(data,System.Runtime.InteropServices.GCHandleType.Pinned);
                try
                {
                    P source=handle.AddrOfPinnedObject(),error;
                    int start=0;
                    P* args=stackalloc P[4];
                    args[0]=(P)(&source);args[1]=array;args[2]=(P)(&start);args[3]=(P)(&count);
                    il2cpp_runtime_invoke(copy,P.Zero,args,out error);
                    if(error!=P.Zero)throw new InvalidOperationException("Native grid copy failed");
                }
                finally {handle.Free();}
                return result;
            }
            catch {result.Dispose();throw;}
        }

        // Allocate an actual IL2CPP Byte[] and use the exact Marshal.Copy
        // overload to cross runtimes. Neither offsets nor native object
        // pointers are exposed as a byte representation of the save.
        internal sealed class SaveBuffer : IDisposable
        {
            readonly Ref owner;
            readonly int capacity;

            internal SaveBuffer(int capacity)
            {
                if (capacity <= 0 || capacity > BootstrapWire.MaxFileBytes)
                    throw new ArgumentOutOfRangeException("capacity");
                this.capacity = capacity;
                owner = new Ref(Need(il2cpp_array_new(Class("System.Byte"), (UIntPtr)(uint)capacity), "save buffer"));
            }

            internal P Value { get { return Need(owner.Value, "live save buffer"); } }
            public void Dispose() { owner.Dispose(); }

            internal byte[] Copy(int length)
            {
                P method = ExactMethod(Class("System.Runtime.InteropServices.Marshal"), "Copy", true, "System.Void",
                    "System.Byte[]", "System.Int32", "System.IntPtr", "System.Int32");
                P buffer = ExactObject(Value, ParameterClass(method, 0));
                if (length <= 0 || length > capacity || Int(Call(buffer, "get_Length")) != capacity)
                    throw new InvalidDataException("Invalid save copy length");
                byte[] copy = new byte[length];
                fixed (byte* target = copy)
                {
                    int start = 0;
                    P destination = (P)target, error;
                    P* args = stackalloc P[4];
                    args[0] = buffer;
                    args[1] = (P)(&start);
                    args[2] = (P)(&destination);
                    args[3] = (P)(&length);
                    il2cpp_runtime_invoke(method, P.Zero, args, out error);
                    if (error != P.Zero) throw new InvalidOperationException("IL2CPP save copy failed");
                }
                return copy;
            }
        }

        internal static P SaveStream()
        {
            // The caller invokes only the five-argument constructor once.
            return Need(il2cpp_object_new(Class("System.IO.MemoryStream")), "save stream");
        }
    }

    // Encode is host only. There is deliberately no decoder accepting bytes, files,
    // network messages or externally supplied streams. ReadGame sees only
    // the private bytes produced by WriteGame in this synchronous call.
    internal static partial class NativeSaveCodec
    {
        const string Codec = "Utility.SaveSerialization.SaveFileCodec";
        const string Save = "Utility.SaveContainer";
        const string Growth = "ScriptableObjectDefinitions.ConfigOverrides.EndlessOverrideSaveData";
        const string Memory = "System.IO.MemoryStream";
        const string Stream = "System.IO.Stream";
        const int MaxEntities = 500000;
        const int MaxCells = 4194304;
        static readonly string[] Resources = { "Food", "Money", "Wood", "Stone", "Iron", "Souls" };
        static readonly string[,] Entities = {
            { "treeSaveData", "Utility.TreeSaveData" }, { "berryBushSaveData", "Utility.BerryBushSaveData" },
            { "resourcesSourcesSaveData", "Utility.ResourceSourcesSaveData" }, { "buildings", "Utility.BuildingSaveData" },
            { "enemyCitizenInterestPointsSaveData", "Utility.EnemyCitizenInterestPointSaveData" },
            { "enemyCitizensSaveData", "Utility.EnemyCitizensSaveData" }, { "caravansSaveDataSaveData", "Utility.CaravansSaveData" },
            { "waveHolderSaveData", "Utility.WaveHolderSaveData" }, { "decorationsSaveData", "Utility.DecorationsSaveData" },
            { "corpsesSaveData", "Utility.CorpseSaveData" }, { "units", "Utility.UnitSaveData" }, { "citizens", "Utility.CitizenSaveData" },
            { "farms", "Utility.FarmSaveData" }
        };

        static void Require(bool value, string reason)
        {
            if (!value) throw new InvalidDataException("Native save codec: " + reason);
        }

        static void Field(string type, string member, string expected)
        {
            string actual = N.FieldShape(type, member);
            Require(actual == expected, type + "." + member + " expected " + expected + ", got " + actual);
        }

        // Compare the generated plain records, not the compressor's block
        // choices. ReadGame is never called for a received world.
        internal static byte[] RewriteReplica(P root)
        {
            Require(N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")),"wrong thread");
            Contract();
            N.ExactObject(root,N.Class(Save));
            int capacity=Math.Min(WorldPackLimits.MaxBytes,N.Int(N.StaticField(Codec,"MaximumFileBytes")));
            Require(capacity>0,"invalid map capacity");
            using(var buffer=new N.SaveBuffer(capacity))
            {
                int length=WithStream(buffer.Value,capacity,true,stream=>N.Static(Codec,"WriteGame",stream,root));
                return WorldEnvelope.Unpack(buffer.Copy(length));
            }
        }

        static void WriterContract()
        {
            P codec = N.Class(Codec), memory = N.Class(Memory);
            N.ExactMethod(codec, "WriteGame", true, "System.Void", Stream, Save);
            Field(Codec, "MaximumFileBytes", "System.Int32");
            N.ExactMethod(memory, ".ctor", false, "System.Void", "System.Byte[]", "System.Int32",
                "System.Int32", "System.Boolean", "System.Boolean");
            N.ExactMethod(memory, "SetLength", false, "System.Void", "System.Int64");
            N.ExactMethod(memory, "get_Length", false, "System.Int64");
            N.ExactMethod(memory, "get_Position", false, "System.Int64");
            N.ExactMethod(memory, "get_Capacity", false, "System.Int32");
            N.ExactMethod(memory, "get_CanRead", false, "System.Boolean");
            N.ExactMethod(memory, "get_CanWrite", false, "System.Boolean");
            N.ExactMethod(memory, "Flush", false, "System.Void");
            N.ExactMethod(N.Class(Stream), "Dispose", false, "System.Void");
            N.ExactMethod(N.Class("System.Runtime.InteropServices.Marshal"), "Copy", true, "System.Void",
                "System.Byte[]", "System.Int32", "System.IntPtr", "System.Int32");
        }

        internal static void Contract()
        {
            WriterContract();
            N.ExactMethod(N.Class(Codec), "ReadGame", true, Save, Stream);
            foreach (string key in new[] { "missionIndex", "difficultyIndex", "mapSeed", "saveVersion" })
                Field(Save, key, "System.Int32");
            Field(Save, "activePerks", "System.Int32[]");
            Field(Save, "fogMapStatic", "System.Int32[]");
            Field(Save, "endlessOverrideSaveData", "System.Nullable`1<" + Growth + ">");
            Field(Growth, "waveUnitsHealthIncrease", "System.Boolean");
            Field(Save, "sandboxOverrideSaveData", "System.Nullable`1<ScriptableObjectDefinitions.ConfigOverrides.SandboxOverrideSaveData>");
            Field(Save, "pickableResourcesSaveData", "Utility.PickableResourcesSaveData[]");
            Field("Utility.PickableResourcesSaveData", "PrefabId", "System.Int32");
            Field("Utility.FarmSaveData","position","Unity.Mathematics.float2");
            Field("Utility.FarmSaveData","parentReferenceId","System.Int32");
            Field("Unity.Mathematics.float2","x","System.Single");
            Field("Unity.Mathematics.float2","y","System.Single");
            Field("Utility.UnitSaveData", "isEnemy", "System.Boolean");
            Field("Utility.UnitSaveData", "squadIndexesMask", "System.Int32");
            Field("Utility.BuildingSaveData", "squadIndexesMask", "System.Int32");
            Field("Utility.CitizenSaveData", "isGhostCitizen", "System.Boolean");
            Field("Utility.CitizenSaveData", "rootUnitReferecneId", "System.Int32");
            foreach (string resource in Resources)
            {
                string type = "Components.RawComponents.Current" + resource;
                Field(Save, "current" + resource, type);
                Field(type, "value", "System.Int32");
            }
            for (int i = 0; i < Entities.GetLength(0); ++i)
            {
                string name = Entities[i, 0], type = Entities[i, 1];
                Field(Save, name, type + "[]");
                Field(type, "referenceId", "System.Int32");
                if (name != "waveHolderSaveData") Field(type, "objectId", "System.Int32");
            }
        }

        internal static void Inspect(Action<string> log)
        {
            try { Contract(); }
            catch (Exception ex) { log("Native save codec contract unavailable: " + ex.Message); return; }
            log("Native save codec signatures matched: WriteGame(Stream, SaveContainer), ReadGame(Stream)");
        }

        static unsafe byte ByteValue(P value)
        {
            return *(byte*)N.Unbox(N.ExactObject(value, N.Class("System.Byte")));
        }

        // Only the private empty-container probe may look for a possible
        // header boundary. A complete suffix could also be a nested value.
        // Never use this heuristic to frame a transfer or select a decoder.
        static string SampleShape(byte[] sample, int magicLength)
        {
            int matches = 0;
            string first = "";
            int end = Math.Min(sample.Length, magicLength + 17);
            for (int offset = magicLength; offset < end; ++offset)
            {
                byte tag = sample[offset];
                if ((tag < 0x80 || tag > 0x9f) && (tag < 0xdc || tag > 0xdf)) continue;
                WorldPackLimits.Summary stats;
                try { stats = WorldPackLimits.Inspect(sample, offset, sample.Length - offset); }
                catch (InvalidDataException) { continue; }
                if (++matches == 1)
                    first = " firstOffset=" + offset + " root=" + stats.Root + " nodes=" + stats.Nodes +
                        " depth=" + stats.Depth + " arrays=" + stats.Arrays + " maps=" + stats.Maps +
                        " pairs=" + stats.Pairs + " strings=" + stats.Strings + " binaries=" + stats.Binaries;
            }
            return " candidates=" + matches + first;
        }

        // The empty sample is produced locally. Record only shape and sizes.
        // This cannot authorize a network payload or invoke the game reader.
        static string FramedShape(byte[] sample)
        {
            try
            {
                byte[] plain = WorldEnvelope.Unpack(sample);
                return " envelope=block-array fields=83 decodedBytes=" + plain.Length;
            }
            catch (InvalidDataException) { return " envelope=unsupported"; }
        }

        // Unity main thread only. No caller-supplied data, live world,
        // profile or file access. The diagnostic never invokes ReadGame.
        internal static void InspectSample(Action<string> log)
        {
            string stage = "thread", message;
            try
            {
                Require(N.Bool(N.Static("UnityEngine.Object", "CurrentThreadIsMainThread")), "not on Unity main thread");
                stage = "contract";
                WriterContract();
                N.ExactMethod(N.Class(Save), ".ctor", false, "System.Void");
                Field(Codec, "Magic", "System.Byte[]");
                Field(Codec, "FormatVersion", "System.Byte");
                stage = "capacity";
                int capacity = Math.Min(64 * 1024, N.Int(N.StaticField(Codec, "MaximumFileBytes")));
                Require(capacity > 0, "invalid byte limit");
                byte[] sample;
                using (var buffer = new N.SaveBuffer(capacity))
                {
                    int length;
                    stage = "new";
                    using (var empty = new N.Ref(N.ExactObject(N.New(Save), N.Class(Save))))
                    {
                        stage = "write";
                        length = WithStream(buffer.Value, capacity, true,
                            stream => N.Static(Codec, "WriteGame", stream, empty.Value));
                    }
                    stage = "copy";
                    sample = buffer.Copy(length);
                }
                stage = "header";
                byte version = ByteValue(N.StaticField(Codec, "FormatVersion"));
                P magic = N.StaticField(Codec, "Magic");
                int size = Length(magic, 32);
                bool matches = size > 0 && size <= sample.Length;
                for (int i = 0; matches && i < size; ++i)
                    matches = sample[i] == ByteValue(At(magic, i));
                string prefix = BitConverter.ToString(sample, 0, Math.Min(24, sample.Length)).Replace("-", "");
                stage = "structure";
                message = "Native save sample (empty): bytes=" + sample.Length + " magicLength=" + size +
                    " magicMatch=" + matches + " formatVersion=" + version + " prefix=" + prefix +
                    (matches ? SampleShape(sample, size) + FramedShape(sample) : " candidates=unchecked");
            }
            catch (Exception ex)
            {
                // Keep native error payloads, paths and stack traces out of this diagnostic.
                message = "Native save sample unavailable: stage=" + stage + " error=" + ex.GetType().Name;
            }
            log(message);
        }

        static int Number(P obj, string member) { return N.Int(N.Field(obj, member)); }

        static int Length(P array, int max)
        {
            if (array == P.Zero) return -1;
            int n = N.Int(N.Call(array, "get_Length"));
            Require(n >= 0 && n <= max, "array too large");
            return n;
        }

        static unsafe P At(P array, int index)
        {
            return N.Call(array, "GetValueImpl", (P)(&index));
        }

        // Retain the original values before invoking the codec. A change
        // to the source object during WriteGame must not change the baseline.
        static NativeSaveFacts Audit(P save, int version, LobbySelection selection, IReadOnlyCollection<ulong> corpses,
            NativeSaveFacts baseline, out List<int> values)
        {
            N.ExactObject(save, N.Class(Save));
            Require(Number(save, "saveVersion") == version && Number(save, "missionIndex") == selection.Map &&
                Number(save, "difficultyIndex") == selection.Difficulty &&
                N.Field(save, "sandboxOverrideSaveData") == P.Zero, "wrong version, map or difficulty");
            int seed = Number(save, "mapSeed");
            P active = N.Field(save, "activePerks");
            int count = Length(active, GameStartOptions.MaxPerks);
            int[] perks = new int[Math.Max(0, count)];
            for (int i = 0; i < count; ++i) perks[i] = N.Int(At(active, i));
            P rules = N.Field(save, "endlessOverrideSaveData");
            bool? grow = rules == P.Zero ? (bool?)null :
                N.Bool(N.Field(N.ExactObject(rules, N.Class(Growth)), "waveUnitsHealthIncrease"));
            selection.Options.ValidateObserved(seed, perks, grow);
            int cells = Length(N.Field(save, "fogMapStatic"), MaxCells);
            Require(cells > 0, "missing fog map");
            values = new List<int> { seed, grow.HasValue ? (grow.Value ? 1 : 0) : -1, cells, count };
            values.AddRange(perks);
            foreach (string resource in Resources) values.Add(Number(N.Field(save, "current" + resource), "value"));
            P pickups = N.Field(save, "pickableResourcesSaveData");
            count = Length(pickups, 100000);
            Require(count >= 0, "missing pickup directory");
            values.Add(count);
            var prefabs = new int[count];
            for (int i = 0; i < count; ++i) prefabs[i] = Number(At(pickups, i), "PrefabId");
            values.AddRange(prefabs);

            // Enumerate inside this call while the native save is rooted.
            // The second pass validates against the first directory directly.
            var entries = ReadEntities(save, corpses, values);
            if (baseline == null)
                return new NativeSaveFacts(version, selection.Map, selection.Difficulty, seed, cells,
                    grow, perks, prefabs, entries);
            foreach (var entity in entries)
            {
                NativeSaveFacts.Entity original;
                if (!baseline.References.TryGetValue(entity.ReferenceId, out original) || !entity.Same(original))
                    throw new InvalidDataException("Native save identity changed: " + entity.ReferenceId);
            }
            return baseline;
        }

        static IEnumerable<NativeSaveFacts.Entity> ReadEntities(P save, IReadOnlyCollection<ulong> corpses,
            List<int> values)
        {
            var missing = new HashSet<ulong>(corpses);
            int remaining = MaxEntities;
            for (int i = 0; i < Entities.GetLength(0); ++i)
            {
                string name = Entities[i, 0];
                P array = N.Field(save, name);
                int count = Length(array, remaining);
                values.Add(count);
                remaining -= Math.Max(0, count);
                for (int j = 0; j < count; ++j)
                {
                    P record = At(array, j);
                    int id = Number(record, "referenceId");
                    int? objectId = name == "waveHolderSaveData" ? (int?)null : Number(record, "objectId");
                    values.Add(id);
                    if (objectId.HasValue) values.Add(objectId.Value);
                    if (name == "decorationsSaveData" && id <= 0) continue;
                    Require(id > 0, "invalid reference");
                    if (name == "corpsesSaveData") Require(missing.Remove((ulong)id), "unexpected corpse");
                    bool unit = name == "units", resident = name == "citizens";
                    NativeSaveFacts.FarmPose farm=null;
                    if(name=="farms")
                    {
                        using(var point=new N.Ref(N.ExactObject(N.Field(record,"position"),N.Class("Unity.Mathematics.float2"))))
                            farm=new NativeSaveFacts.FarmPose(Number(record,"parentReferenceId"),
                                N.Float(N.ExactObject(N.Field(point.Value,"x"),N.Class("System.Single"))),
                                N.Float(N.ExactObject(N.Field(point.Value,"y"),N.Class("System.Single"))));
                    }
                    yield return new NativeSaveFacts.Entity(id, name, objectId,
                        unit ? N.Bool(N.Field(record, "isEnemy")) : (bool?)null,
                        unit || name == "buildings" ? Number(record, "squadIndexesMask") : (int?)null,
                        resident ? N.Bool(N.Field(record, "isGhostCitizen")) : (bool?)null,
                        resident ? Number(record, "rootUnitReferecneId") : (int?)null, farm);
                }
            }
            Require(missing.Count == 0, "missing saved corpses");
        }

        static unsafe int Measure(P stream, string method, int limit)
        {
            long value = *(long*)N.Unbox(N.ExactObject(N.Call(stream, method), N.Class("System.Int64")));
            Require(value >= 0 && value <= limit, "invalid " + method);
            return (int)value;
        }

        // A fixed backing array makes the byte limit effective before the
        // first write. A new non-writable stream exposes only the used prefix.
        static unsafe int WithStream(P array, int size, bool write, Action<P> action)
        {
            Require(size > 0 && size <= Length(array, BootstrapWire.MaxFileBytes), "stream limit");
            using (var root = new N.Ref(N.SaveStream()))
            {
                P stream = root.Value;
                int start = 0;
                byte writable = (byte)(write ? 1 : 0), visible = 0;
                N.Call(stream, ".ctor", array, (P)(&start), (P)(&size), (P)(&writable), (P)(&visible));
                try
                {
                    long zero = 0;
                    if (write) N.Call(stream, "SetLength", (P)(&zero));
                    Require(N.Bool(N.Call(stream, "get_CanRead")) && N.Bool(N.Call(stream, "get_CanWrite")) == write &&
                        N.Int(N.Call(stream, "get_Capacity")) == size && Measure(stream, "get_Position", size) == 0 &&
                        Measure(stream, "get_Length", size) == (write ? 0 : size), "unexpected stream configuration");
                    action(stream);
                    if (write) N.Call(stream, "Flush");
                    int length = Measure(stream, "get_Length", size);
                    Require(length > 0 && (write || length == size) && Measure(stream, "get_Position", size) == length,
                        "empty or partially consumed save");
                    return length;
                }
                finally { N.Call(stream, "Dispose"); }
            }
        }

        // The native roundtrip and the independent v112 projection must agree
        // before publishing bytes, a baseline or any reference mapping.
        internal static byte[] EncodeForTransfer(NativeCapture capture, int saveVersion, LobbySelection expected,
            out NativeSaveFacts facts,Action<int,WorldTransfer.Order[]> orders=null)
        {
            facts = null;
            NativeSaveFacts original;
            byte[] data = Encode(capture,saveVersion,expected,out original);
            WorldTransfer.Check(data,original,orders);
            facts = original;
            return data;
        }

        internal static byte[] Encode(NativeCapture capture, int saveVersion, LobbySelection expected)
        {
            NativeSaveFacts unused;
            return Encode(capture, saveVersion, expected, out unused);
        }

        internal static byte[] Encode(NativeCapture capture, int saveVersion, LobbySelection expected,
            out NativeSaveFacts facts)
        {
            facts = null;
            Require(capture != null && capture.Count > 0 && capture.CorpseReferences != null &&
                saveVersion >= 0 && expected != null && expected.Kind == LobbyEntryKind.Map && !expected.Rejoin &&
                expected.MapContentHash != new string('0', 64), "expected a local new-world snapshot");
            expected.Validate();
            var selection = expected.Freeze();
            Require(selection.Options.Sandbox == null && selection.Options.EndlessHealth != EndlessHealthRule.NotApplicable,
                "missing endless rules");
            Require(N.Bool(N.Static("UnityEngine.Object", "CurrentThreadIsMainThread")), "not on Unity main thread");
            Contract();
            int capacity = Math.Min(BootstrapWire.MaxFileBytes, N.Int(N.StaticField(Codec, "MaximumFileBytes")));
            Require(capacity > 0, "invalid byte limit");
            P source = capture.SaveContainer;
            List<int> before;
            NativeSaveFacts baseline = Audit(source, saveVersion, selection, capture.CorpseReferences, null, out before);
            byte[] encoded;
            using (var bytes = new N.SaveBuffer(capacity))
            {
                P array = bytes.Value;
                Require(Length(array, capacity) == capacity, "wrong buffer size");
                int length = WithStream(array, capacity, true,
                    stream => N.Static(Codec, "WriteGame", stream, source));
                WithStream(array, length, false, stream =>
                {
                    P result = N.ExactObject(N.Static(Codec, "ReadGame", stream), N.Class(Save));
                    Require(result != source && capture.SaveContainer == source,
                        "expected an independent save");
                    using (var copy = new N.Ref(result))
                    {
                        List<int> after;
                        Audit(copy.Value, saveVersion, selection, capture.CorpseReferences, baseline, out after);
                        Require(after.Count == before.Count, "saved directory changed");
                        for (int i = 0; i < before.Count; ++i)
                            if (before[i] != after[i]) throw new InvalidDataException("Save values changed at " + i);
                    }
                });
                encoded = bytes.Copy(length);
            }
            facts = baseline;
            return encoded;
        }
    }
}
