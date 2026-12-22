using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using DnoCoop.Core;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed class NativeCapture
    {
        internal int Count = 2;
        internal P SaveContainer = Native.Source;
        internal IReadOnlyCollection<ulong> CorpseReferences = new ulong[] { 801 };
    }

    // Only in-memory test doubles. This includes the final Marshal.Copy
    // argument vector and an actual fixed-capacity System.IO.MemoryStream.
    internal static unsafe partial class Native
    {
        internal static readonly P Source = (P)1, Copy = (P)2;
        static readonly P Buffer = (P)3, Writer = (P)4, Reader = (P)5, CopyMethod = (P)6;
        static readonly P Empty = (P)7, Magic = (P)8;
        static readonly P GridObject=(P)201, IntGrid=(P)202, FloatGrid=(P)203;
        internal static Array Grid;
        internal static bool Rewriting;
        internal static readonly byte[] Header = { 0x44, 0x4e, 0x4f, 0x23, 2, 1 };
        internal static byte[] Sample;
        internal static int Created;
        static byte[] Written { get { return Created == 0 ? Payload : Sample; } }
        internal static readonly byte[] Payload = { 22, 0, 18, 23, 29, 2, 27, 255, 131 };
        internal static readonly P Scratch = Marshal.AllocHGlobal(8);
        internal static int Pins, Streams, Writes, Reads, Copies, Calls, Allocated;
        internal static string Fault;
        static MemoryStream stream;
        static byte[] bytes;
        static readonly HashSet<string> Required = new HashSet<string>();
        static readonly List<string> Types = new List<string> { "" };
        static readonly List<string> Fields = new List<string> { "" };
        static readonly string[] Ids = { "treeSaveData", "berryBushSaveData", "resourcesSourcesSaveData", "buildings",
            "enemyCitizenInterestPointsSaveData", "enemyCitizensSaveData", "caravansSaveDataSaveData", "waveHolderSaveData",
            "decorationsSaveData", "corpsesSaveData", "units", "citizens", "farms" };
        static readonly string[] Data = { "Tree", "BerryBush", "ResourceSources", "Building", "EnemyCitizenInterestPoint",
            "EnemyCitizens", "Caravans", "WaveHolder", "Decorations", "Corpse", "Unit", "Citizen", "Farm" };

        internal static void Reset(string fault)
        {
            if (Pins != 0 || Streams != 0 || stream != null) throw new Exception("Leaked resources after " + Fault);
            Fault = fault;
            bytes = null;
            Grid = null;
            Rewriting = false;
            Created = 0;
            Sample = null;
            Calls = Writes = Reads = Copies = Allocated = 0;
        }
        internal static P New(string type)
        {
            if (type != "Utility.SaveContainer" || Sample == null || Created++ != 0)
                throw new Exception("Unexpected constructor");
            if (Fault == "constructor") throw new InvalidDataException("Private error detail");
            return Empty;
        }
        internal static P Need(P obj, string what)
        {
            if (obj == P.Zero) throw new InvalidDataException(what);
            return obj;
        }
        internal static P Class(string type)
        {
            if (!Types.Contains(type)) Types.Add(type);
            return (P)Types.IndexOf(type);
        }
        internal static P ExactObject(P obj, P type)
        {
            if(obj==GridObject && (Fault=="grid type" || type!=Class(Grid.GetType().FullName)))
                throw new InvalidDataException("Grid type changed");
            if (obj == P.Zero || (type == Class("System.Byte[]") && obj != Buffer) ||
                (type == Class("Utility.SaveContainer") && obj != Source && obj != Copy && obj != Empty) ||
                (type == Class("System.Byte") && obj != Scratch))
                throw new InvalidDataException("Wrong type");
            return obj;
        }
        internal static P ExactMethod(P klass, string member, bool isStatic, string result, params string[] args)
        {
            if (Fault == "no read ABI" && member == "ReadGame") throw new MissingMethodException(member);
            Required.Add(Types[(int)klass] + "\t" + (isStatic ? "static method" : "method") + "\t" +
                member + "\t" + args.Length + "\t" + result + "\t" + String.Join(", ", args));
            if(member=="Copy" && args[0]=="System.IntPtr")
            {
                if(args[1]=="System.Int32[]")return IntGrid;
                if(args[1]=="System.Single[]")return FloatGrid;
                throw new Exception("Wrong grid signature");
            }
            return member == "Copy" ? CopyMethod : (P)100;
        }
        internal static P ParameterClass(P method, int i)
        {
            if(i==1 && method==IntGrid)return Class("System.Int32[]");
            if(i==1 && method==FloatGrid)return Class("System.Single[]");
            if (method != CopyMethod || i != 0) throw new Exception("Wrong parameter");
            return Class("System.Byte[]");
        }
        internal static string FieldShape(string type, string field)
        {
            string shape;
            int d = Array.IndexOf(Ids, field);
            if (d >= 0) shape = "Utility." + Data[d] + "SaveData[]";
            else if (field.StartsWith("current")) shape = "Components.RawComponents.Current" + field.Substring(7);
            else switch (field)
            {
                case "position": shape = "Unity.Mathematics.float2"; break;
                case "x": case "y": shape = "System.Single"; break;
                case "MaximumFileBytes": case "missionIndex": case "difficultyIndex": case "saveVersion":
                case "mapSeed": case "value": case "objectId": case "referenceId": case "PrefabId":
                case "squadIndexesMask": case "rootUnitReferecneId": case "parentReferenceId":
                    shape = "System.Int32"; break;
                case "activePerks": case "fogMapStatic": shape = "System.Int32[]"; break;
                case "Magic": shape = "System.Byte[]"; break;
                case "FormatVersion": shape = "System.Byte"; break;
                case "endlessOverrideSaveData":
                    shape = "System.Nullable`1<ScriptableObjectDefinitions.ConfigOverrides.EndlessOverrideSaveData>"; break;
                case "sandboxOverrideSaveData":
                    shape = "System.Nullable`1<ScriptableObjectDefinitions.ConfigOverrides.SandboxOverrideSaveData>"; break;
                case "waveUnitsHealthIncrease": case "isEnemy": case "isGhostCitizen": shape = "System.Boolean"; break;
                case "pickableResourcesSaveData": shape = "Utility.PickableResourcesSaveData[]"; break;
                default: throw new Exception(field);
            }
            Required.Add(type + "\tfield\t" + field + "\t\t" + shape + "\t");
            return shape;
        }
        internal static void Verify(string path)
        {
            var missing = new HashSet<string>(Required);
            foreach (string row in File.ReadLines(path))
            {
                string[] parts = row.Split('\t');
                if (parts.Length != 7) continue;
                var args = parts[6].Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries);
                missing.Remove(String.Join("\t", parts.Skip(1).Take(5)) + "\t" +
                    String.Join(", ", args.Select(a => a.Split(' ')[0])));
            }
            if (missing.Count != 0) throw new Exception("Missing declarations: " + String.Join("\n", missing));
            Console.WriteLine("PASS offline metadata: {0} declarations", Required.Count);
        }
        internal sealed class Ref : IDisposable
        {
            internal P Value;
            internal Ref(P obj) { Value = Need(obj, "handle"); ++Pins; }
            public void Dispose() { Need(Value, "release twice"); Value = P.Zero; --Pins; }
        }
        internal static P Unbox(P obj) { return obj; }
        internal static float Float(P value) { return (float)(int)value; }
        internal static int Int(P value) { return (int)value; }
        internal static bool Bool(P value) { return value != P.Zero; }
        static P Flag(bool value) { return (P)(value ? 1 : 0); }
        static P BoxLong(long value) { Marshal.WriteInt64(Scratch, value); return Scratch; }
        static P il2cpp_array_new(P type, UIntPtr count)
        {
            ++Calls;
            Allocated = (int)count.ToUInt32();
            if(type==Class("System.Int32") || type==Class("System.Single"))
            {
                if(Grid!=null || Allocated<1 || Allocated>WorldPackLimits.MaxArrayItems)
                    throw new Exception("Wrong grid allocation");
                Grid=type==Class("System.Int32") ? (Array)new int[Allocated] : new float[Allocated];
                return GridObject;
            }
            if (type != Class("System.Byte") || bytes != null || Allocated < 1 || Allocated > BootstrapWire.MaxFileBytes)
                throw new Exception("Wrong buffer allocation");
            if (Fault == "large cap") throw new InvalidDataException("Stop after cap inspection");
            bytes = new byte[Allocated];
            return Buffer;
        }
        static P il2cpp_object_new(P type)
        {
            if (type != Class("System.IO.MemoryStream") || stream != null || bytes == null) throw new Exception("Stream lifetime");
            return Writes == 0 ? Writer : Reader;
        }
        static P il2cpp_runtime_invoke(P method, P receiver, P* args, out P error)
        {
            if(method==IntGrid || method==FloatGrid)
            {
                if(receiver!=P.Zero || *(P*)args[0]==P.Zero || args[1]!=GridObject || *(int*)args[2]!=0 ||
                    *(int*)args[3]!=Grid.Length || Pins!=1 || Streams!=0 || Reads!=0 || Writes!=0)
                    throw new Exception("Invalid grid copy contract");
                ++Copies;
                error=Flag(Fault=="grid copy");
                if(error!=P.Zero)return P.Zero;
                if(method==IntGrid)Marshal.Copy(*(P*)args[0],(int[])Grid,0,Grid.Length);
                else Marshal.Copy(*(P*)args[0],(float[])Grid,0,Grid.Length);
                return P.Zero;
            }
            if (method != CopyMethod || receiver != P.Zero || args[0] != Buffer || *(int*)args[1] != 0 ||
                *(int*)args[3] != Written.Length || Streams != 0 || Pins != 1 || Reads != (Created == 0 ? 1 : 0))
                throw new Exception("Invalid Marshal.Copy contract");
            ++Copies;
            error = Flag(Fault == "copy error");
            if (error == P.Zero) Marshal.Copy(bytes, 0, *(P*)args[2], Written.Length);
            return P.Zero;
        }
        static P Slot(string name, bool decoded)
        {
            if (!Fields.Contains(name)) Fields.Add(name);
            return (P)((decoded ? 2000 : 1000) + Fields.IndexOf(name));
        }
        internal static P Field(P obj, string name)
        {
            ++Calls;
            if (Sample != null) throw new Exception("The empty probe must not inspect game data");
            bool decoded = obj == Copy || (int)obj >= 2000;
            bool fault = decoded && Fault == name;
            switch (name)
            {
                case "saveVersion": return (P)(fault ? 6 : 7);
                case "missionIndex": return (P)(fault ? 9 : 4);
                case "difficultyIndex": return (P)(fault ? 0 : 5);
                case "mapSeed": return (P)(fault ? 99 : 23);
                case "sandboxOverrideSaveData": return Flag(fault);
                case "waveUnitsHealthIncrease": return Flag(fault);
                case "value": return (P)(fault || (Fault == "source mutation" && Writes != 0) ? 42 : 25);
                case "PrefabId": return (P)(fault ? 34 : 33);
                case "objectId": return (P)(fault ? 31 : 30);
                case "parentReferenceId":return (P)(fault?1:4);
                case "x":return (P)(fault?9:8);
                case "y":return (P)(fault?12:11);
                case "isEnemy": case "isGhostCitizen": return Flag(!fault);
                case "rootUnitReferecneId": return (P)(fault ? 12 : 11);
                case "squadIndexesMask":
                    bool building = Fields[(int)obj % 1000] == "buildings";
                    if (decoded && Fault == (building ? "building squad" : "unit squad")) return (P)9;
                    return (P)(building ? 4 : 7);
                case "referenceId":
                    string array = Fields[(int)obj % 1000];
                    if (array == "corpsesSaveData") return (P)(decoded && Fault == "corpse" ? 800 : 801);
                    if (array == "decorationsSaveData" && Fault != "decorations") return P.Zero;
                    if (Fault == "source duplicate" || (decoded && Fault == "duplicate")) return (P)1;
                    int id = Array.IndexOf(Ids, array) + 1;
                    return (P)(fault ? id + 100 : id);
                case "pickableResourcesSaveData": if (Fault == "no pickups") return P.Zero; break;
            }
            return Slot(name, decoded);
        }
        internal static P StaticField(string type, string name)
        {
            ++Calls;
            if (type != "Utility.SaveSerialization.SaveFileCodec") throw new Exception("Unexpected static field");
            if (name == "Magic") return Fault == "no magic" ? P.Zero : Magic;
            if (name == "FormatVersion") return BoxLong(0x7f000002);
            if (name != "MaximumFileBytes") throw new Exception(name);
            if(Rewriting && Fault!="zero cap")return (P)Sample.Length;
            return (P)(Fault == "large cap" || Fault == "sample cap" ? Int32.MaxValue : Fault == "zero cap" ? 0 :
                Fault == "exceeds limit" ? Payload.Length - 1 : Fault == "exact cap" ? Payload.Length : 64);
        }
        internal static P Static(string type, string method, params P[] args)
        {
            ++Calls;
            if (method == "CurrentThreadIsMainThread") return Flag(Fault != "worker");
            if (type != "Utility.SaveSerialization.SaveFileCodec" || stream == null) throw new Exception(method);
            if (method == "WriteGame")
            {
                if (args[0] != Writer || args[1] != (Sample == null ? Source : Empty) ||
                    !stream.CanWrite || stream.Length != 0 || Writes++ != 0)
                    throw new Exception("Invalid write");
                if (Fault == "write error") throw new InvalidDataException("Write failed");
                if (Fault != "empty") stream.Write(Written, 0, Written.Length);
                if (Fault == "unfinished") stream.Position--;
                return P.Zero;
            }
            if (method == "ReadGame")
            {
                if (args[0] != Reader || stream.CanWrite || stream.Length != Payload.Length || Writes != 1 || Reads++ != 0)
                    throw new Exception("Invalid read stream");
                if (Fault == "read error") throw new InvalidDataException("Read failed");
                for (int i = 0; i < Payload.Length; ++i)
                    if (stream.ReadByte() != Payload[i]) throw new Exception("Different bytes read");
                if (stream.ReadByte() != -1) throw new Exception("Padding visible to decoder");
                if (Fault == "trailing bytes") stream.Position--;
                return Fault == "null read" ? P.Zero : Fault == "alias" ? Source : Copy;
            }
            throw new Exception(method);
        }
        internal static P Call(P obj, string method, params P[] args)
        {
            ++Calls;
            if (obj == Buffer && method == "get_Length") return (P)bytes.Length;
            if (obj == GridObject && method == "get_Length") return (P)(Grid.Length+(Fault=="grid size"?1:0));
            if (obj == Magic && method == "get_Length") return (P)(Fault == "long magic" ? 33 : 4);
            if (obj == Magic && method == "GetValueImpl") return BoxLong(0x2b00 + Header[*(int*)args[0]]);
            if ((int)obj >= 1000)
            {
                string member = Fields[(int)obj % 1000];
                bool decoded = (int)obj >= 2000;
                if (method == "get_Length")
                {
                    if (member == "activePerks") return (P)(Fault == "perks overflow" ? 129 : 2);
                    if (member == "fogMapStatic") return (P)(Fault == "no fog" ? 0 : decoded && Fault == "fog" ? 24 : 25);
                    if (member == "units" && Fault == "entities overflow") return (P)500001;
                    if (member == "citizens" && decoded && Fault == "directory length") return P.Zero;
                    return (P)1;
                }
                if (method == "GetValueImpl")
                {
                    if (member != "activePerks") return obj;
                    int i = *(int*)args[0];
                    if (decoded && Fault == "perk order") i = 1 - i;
                    return (P)(i == 0 || (decoded && Fault == "perks") ? 32 : 43);
                }
                throw new Exception(method);
            }
            if (obj != Writer && obj != Reader) throw new Exception("Unexpected receiver");
            switch (method)
            {
                case ".ctor":
                    if (args.Length != 5 || args[0] != Buffer || *(int*)args[1] != 0 || *(byte*)args[4] != 0)
                        throw new Exception("Expected private fixed-capacity stream");
                    stream = new MemoryStream(bytes, 0, *(int*)args[2], *(byte*)args[3] != 0, false);
                    ++Streams;
                    return P.Zero;
                case "SetLength": stream.SetLength(*(long*)args[0]); return P.Zero;
                case "get_Length":
                    if (Fault == "oversized length" && Writes != 0) return BoxLong(1L << 34);
                    if (Fault == "negative length" && Writes != 0) return BoxLong(-1);
                    return BoxLong(stream.Length);
                case "get_Position": return BoxLong(stream.Position);
                case "get_Capacity": return (P)(Fault == "changed capacity" ? 65 : stream.Capacity);
                case "get_CanRead": return Flag(stream.CanRead);
                case "get_CanWrite": return Flag(stream.CanWrite || Fault == "reader writable");
                case "Flush": stream.Flush(); return P.Zero;
                case "Dispose":
                    stream.Dispose();
                    stream = null;
                    --Streams;
                    if (Fault == "dispose error") throw new InvalidDataException("Dispose failed");
                    return P.Zero;
                default: throw new Exception(method);
            }
        }
    }

    internal static class TestNativeSaveCodec
    {
        static int checks;
        static NativeSaveFacts published;
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("FAIL " + name);
            ++checks;
            Console.WriteLine("PASS " + name);
        }
        static byte[] Encode(string fault)
        {
            Native.Reset(fault);
            var capture = new NativeCapture();
            var expected = new LobbySelection { Kind = LobbyEntryKind.Map, Revision = 1, Epoch = 1, Map = 4, Difficulty = 5,
                MapContentHash = new string('2', 64), Options = new GameStartOptions {
                    Seed = fault == "mapSeed" || fault == "random" ? 0 : 23, Perks = new[] { 32, 43 },
                    EndlessHealth = EndlessHealthRule.Fixed } };
            if (fault == "disposed") capture.Count = 0;
            if (fault == "missing hash") expected.MapContentHash = new string('0', 64);
            if (fault == "wrong selection") expected.Map = 8;
            if (fault == "rejoin") expected.Rejoin = true;
            if (fault == "missing rule") expected.Options.EndlessHealth = EndlessHealthRule.NotApplicable;
            if (fault == "transfer")
                return NativeSaveCodec.EncodeForTransfer(capture,7,expected,out published);
            return NativeSaveCodec.Encode(fault == "null" ? null : capture, fault == "wrong version" ? 5 : 7, expected, out published);
        }
        static void Reject(string name, bool noCalls)
        {
            bool failed = false;
            try { Encode(name); }
            catch (InvalidDataException) { failed = true; }
            catch (MissingMethodException) { failed = name == "no read ABI"; }
            catch (NotSupportedException) { failed = name == "exceeds limit"; }
            catch (InvalidOperationException) { failed = name == "copy error"; }
            Check(failed && published == null && Native.Pins == 0 && Native.Streams == 0 &&
                (Native.Copies == 0 || name == "copy error" || (name == "transfer" && Native.Copies == 1)) &&
                (!noCalls || Native.Calls == 0), "reject + clean: " + name);
        }
        static string Probe(string fault, params byte[] body)
        {
            return ProbeSample(fault, Native.Header.Concat(body).ToArray());
        }

        static string ProbeSample(string fault, byte[] sample)
        {
            Native.Reset(fault);
            Native.Sample = sample;
            if (fault == "mismatch") Native.Sample[0] ^= 1;
            string result = null;
            NativeSaveCodec.InspectSample(line => {
                if (result != null || Native.Pins != 0 || Native.Streams != 0 || Native.Reads != 0 ||
                    line.Length > 384 || line.Contains("Private error detail"))
                    throw new Exception("Unbounded probe or live state");
                result = line;
            });
            return result;
        }

        static void TestProbe()
        {
            string line = Probe("no read ABI", 0x93, 1, 0x81, 0xa1, 65, 0xc3, 0xc4, 1, 0xff);
            Check(line.Contains("bytes=15 magicLength=4 magicMatch=True formatVersion=2") &&
                line.Contains("prefix=444E4F230201930181A141C3C401FF") &&
                line.Contains("candidates=1 firstOffset=6 root=Array nodes=6 depth=3 arrays=1 maps=1 pairs=1 strings=1 binaries=1") &&
                Native.Created == 1 && Native.Writes == 1 && Native.Copies == 1 && Native.Allocated == 64,
                "isolated sample, byte version and complete suffix without ReadGame");
            Check(line.Contains("envelope=unsupported"), "bare data is not a framed save");
            var framed = new byte[] { 68, 78, 79, 83, 65, 86, 69, 0, 1, 1, 0x92, 0xd4, 98, 86,
                0xc6, 0, 0, 0, 88, 0xf0, 71, 0xdc, 0, 83 }.Concat(Enumerable.Repeat((byte)0xc0,83)).ToArray();
            // The mock exposes only the first four bytes as its magic.
            byte old = Native.Header[3];
            try
            {
                Native.Header[3] = 83;
                Check(ProbeSample("sample cap", framed).Contains("envelope=block-array fields=83 decodedBytes=86"),
                    "local framed shape without native read");
                framed[23] = 82;
                Check(ProbeSample("sample cap", framed).Contains("envelope=unsupported"),
                    "malformed frame stays diagnostic");
            }
            finally { Native.Header[3] = old; }
            Check(Probe("", 0x91, 0x90).Contains("candidates=2 firstOffset=6"), "nested suffixes reported as ambiguous");
            Check(Probe("", 0x81, 0xa1, 65, 1).Contains("firstOffset=6 root=Map"), "possible map payload");
            Check(Probe("", 0x91, 0xc0, 0).Contains("candidates=0"), "trailing data is not a valid suffix");
            Check(Probe("", 0x91, 0xd4, 100, 1).Contains("candidates=0"), "typeless extension refused");
            Check(Probe("", 0xc0).Contains("candidates=0"), "terminal scalar is not a container candidate");
            Check(Probe("mismatch", 0x90).Contains("candidates=unchecked") &&
                Probe("no magic", 0x90).Contains("candidates=unchecked"), "absent or different magic prevents scan");
            byte[] large = new byte[58];
            large[0] = 0x91;
            large[1] = 0xc4;
            large[2] = 55;
            large[57] = 0xaa;
            line = Probe("sample cap", large);
            Check(Native.Allocated == 65536 && line.Contains("bytes=64") &&
                line.Split(' ').Single(x => x.StartsWith("prefix=")).Length == 55 &&
                !line.Contains("AA") && line.Contains("candidates=1"), "64 KiB cap and 24-byte prefix");
            large[0] = large[1] = large[2] = 0;
            large[57] = 0x90;
            Check(Probe("", large).Contains("candidates=0"), "never search arbitrary deep offsets");
            foreach (var fault in new[] { "worker", "zero cap", "constructor", "write error", "empty", "unfinished",
                "dispose error", "copy error", "long magic", "oversized length", "negative length" })
            {
                line = Probe(fault, 0x90);
                Check(line.StartsWith("Native save sample unavailable: stage=") && !line.Contains("prefix") &&
                    ((fault != "worker" && fault != "zero cap") || (Native.Created == 0 && Native.Allocated == 0)),
                    "sample failure isolated: " + fault);
            }
            Check(Probe("", new byte[59]).Contains("stage=write") && Native.Copies == 0,
                "oversized sample cannot grow fixed stream");
        }

        static void ReplicaIO()
        {
            foreach(Array values in new Array[]{
                Enumerable.Range(0,6144).Select(i=>i-3072).ToArray(),
                Enumerable.Range(0,6144).Select(i=>-12.5f+i/8f).ToArray()})
            {
                Native.Reset("");
                var initial=values.Cast<object>().ToArray();
                using(var output=Native.CopyRecordGrid(values))
                {
                    Array.Clear(values,0,values.Length);
                    Check(Native.Grid.Cast<object>().SequenceEqual(initial) && Native.Copies==1 && Native.Pins==1,
                        "native grid copied exactly once "+values.GetType().Name);
                }
                Check(Native.Pins==0,"grid handle released");
                foreach(string site in new[]{"grid type","grid size","grid copy"})
                {
                    Native.Reset(site);
                    try {using(Native.CopyRecordGrid(values)){} throw new Exception("accepted "+site);}
                    catch(InvalidDataException) {if(site=="grid copy")throw;}
                    catch(InvalidOperationException) {if(site!="grid copy")throw;}
                    Check(Native.Pins==0 && Native.Copies==(site=="grid copy"?1:0),"clean "+site);
                }
            }
            foreach(Array invalid in new Array[]{null,new int[0],new byte[7],new double[10]})
            {
                Native.Reset("");
                try {using(Native.CopyRecordGrid(invalid)){} throw new Exception("accepted invalid array");}
                catch(InvalidDataException) { Check(Native.Calls==0 && Native.Pins==0,"reject before grid allocation"); }
            }
            // This fixture checks the writer and framing only. Type and value
            // equality are checked by TestWorldRecordReader on a typed map.
            var frame = new byte[] { 68,78,79,83,65,86,69,0,1,1,0x92,0xd4,98,86,
                0xc6,0,0,0,88,0xf0,71,0xdc,0,83 }.Concat(Enumerable.Repeat((byte)0xc0,83)).ToArray();
            foreach(string site in new[]{"","worker","zero cap","write error","unfinished","copy error","bad frame"})
            {
                Native.Reset(site);
                Native.Rewriting=true;
                Native.Sample=(byte[])frame.Clone();
                if(site=="bad frame")Native.Sample[0]=0;
                var container=Native.New("Utility.SaveContainer");
                try
                {
                    var plain=NativeSaveCodec.RewriteReplica(container);
                    Check(site=="" && plain.SequenceEqual(WorldEnvelope.Unpack(frame)) && Native.Copies==1 &&
                        Native.Writes==1,"replica rewritten once");
                }
                catch(InvalidDataException) { if(site=="" || site=="copy error")throw; }
                catch(InvalidOperationException) { if(site!="copy error")throw; }
                Check(Native.Pins==0 && Native.Reads==0 && Native.Streams==0 &&
                    ((site!="worker" && site!="zero cap") || Native.Allocated==0),
                    "no ReadGame or leaked writer "+site);
            }
        }

        static void Test(string[] args)
        {
            string message = "";
            Native.Reset("");
            NativeSaveCodec.Inspect(s => message = s);
            Check(message.Contains("signatures matched") && Native.Calls == 0 && Native.Pins == 0, "metadata inspection only");
            TestProbe();
            ReplicaIO();
            if (args.Length > 0) Native.Verify(args[0]);
            Native.Reset("no read ABI");
            NativeSaveCodec.Inspect(s => message = s);
            Check(message.Contains("ReadGame") && Native.Calls == 0, "read ABI failure detected offline");

            byte[] bytes = Encode("");
            Check(bytes.SequenceEqual(Native.Payload) && Native.Writes == 1 && Native.Reads == 1 && Native.Copies == 1 &&
                Native.Streams == 0 && Native.Pins == 0 && Native.Allocated == 64, "independent round trip, no padding or retained handles");
            Check(published.SaveVersion == 7 && published.Map == 4 && published.Difficulty == 5 && published.Growth == false &&
                published.FogCells == 25 && published.Seed == 23 && published.Perks.SequenceEqual(new[] { 32, 43 }) &&
                published.PickableCount == 1 && published.PickupPrefabs[0] == 33, "local world facts and ordered pickup prefabs");
            var ids = published.References;
            Check(ids[13].Kind=="farms" && ids[13].Field.Parent==4 && ids[13].Field.X==8 && ids[13].Field.Z==11,
                "farm owner and frozen plane coordinates");
            Check(ids.Count == 12 && !ids.ContainsKey(0) && ids[801].Kind == "corpsesSaveData" && ids[801].ObjectId == 30 &&
                ids[8].Kind == "waveHolderSaveData" && ids[8].ObjectId == null, "skip anonymous decorations and preserve wave IDs");
            Check(ids[11].Kind == "units" && ids[11].ReferenceId == 11 && ids[11].ObjectId == 30 &&
                ids[11].SquadMask == 7 && ids[11].IsEnemy == true && ids[11].RootUnitId == null &&
                ids[4].SquadMask == 4 && ids[4].IsEnemy == null && ids[12].IsGhostCitizen == true &&
                ids[12].RootUnitId == 11 && ids[12].SquadMask == null, "unit, building and crew metadata");
            Encode("random");
            Check(published.Seed == 23, "random lobby seed retains the actual generated value");
            Encode("decorations");
            Check(published.References.Count == 13 && published.References[9].Kind == "decorationsSaveData" &&
                ids.Count == 12, "all thirteen native identity groups, independent result per encode");
            var units = new[] { new NativeSaveFacts.Entity(7, "units", 77, false, 3) };
            int[] perks = { 1 }, pickups = { 2 };
            var managed = new NativeSaveFacts(7, 4, 5, 23, 25, false, perks, pickups, units);
            units[0] = default(NativeSaveFacts.Entity);
            perks[0] = pickups[0] = 0;
            Check(managed.References[7].ObjectId == 77 && managed.Perks[0] == 1 && managed.PickupPrefabs[0] == 2,
                "plain managed transfer fixture is isolated from input mutation");
            bytes[0] = 0;
            Reject("transfer",false);
            Check(Encode("exact cap").SequenceEqual(Native.Payload) && Native.Allocated == Native.Payload.Length, "exact-size local copy");
            foreach (string fault in new[] { "null", "disposed", "rejoin", "missing hash", "missing rule" }) Reject(fault, true);
            foreach (string fault in new[] { "worker", "no read ABI", "wrong version", "wrong selection", "no pickups", "no fog",
                "perks overflow", "entities overflow", "zero cap", "exceeds limit", "changed capacity", "write error", "empty",
                "unfinished", "oversized length", "negative length", "reader writable", "read error", "trailing bytes",
                "null read", "alias", "source mutation", "missionIndex", "difficultyIndex", "saveVersion", "mapSeed",
                "sandboxOverrideSaveData", "waveUnitsHealthIncrease", "perks", "perk order", "fog", "value", "PrefabId",
                "referenceId", "objectId", "source duplicate", "duplicate", "corpse", "directory length",
                "parentReferenceId", "x", "y", "unit squad", "building squad", "isEnemy", "isGhostCitizen", "rootUnitReferecneId",
                "dispose error", "copy error" })
                Reject(fault, false);
            Reject("large cap", false);
            Check(Native.Allocated == BootstrapWire.MaxFileBytes && Native.Writes == 0, "wire limit enforced before write");
            Native.Reset("");
            var buffer = new Native.SaveBuffer(8);
            try
            {
                foreach (int invalid in new[] { -1, 0, 9, Int32.MaxValue })
                {
                    bool failed = false;
                    try { buffer.Copy(invalid); } catch (InvalidDataException) { failed = true; }
                    Check(failed && Native.Copies == 0, "reject invalid copy length " + invalid);
                }
            }
            finally { buffer.Dispose(); }
            bool released = false;
            try { buffer.Copy(4); } catch (InvalidDataException) { released = true; }
            Check(released && Native.Pins == 0 && Native.Copies == 0, "reject copy after disposal");
            Console.WriteLine("Checks passed " + checks);
        }
        static void Main(string[] args)
        {
            try { Test(args); }
            catch(Exception error)
            {
                Console.Error.WriteLine("Codec fixture failed at {0} ({1}) {2}",Native.Fault,error.GetType().Name,error.Message);
                throw;
            }
            finally { Marshal.FreeHGlobal(Native.Scratch); }
        }
    }
}
