using System;
using System.Collections.Generic;
using System.IO;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // No native imports. A pointer here is an index into a closed table of
    // local test objects. Unknown operations fail even in the optional path.
    internal static unsafe partial class Native
    {
        internal const string Root = "Utility.SaveContainer", Market = "Utility.MarketSaveData",
            Flight = "Components.AirshipFlight", Writer = "Utility.SaveSerialization.SaveFileCodec";
        internal static readonly Dictionary<string,string> Rows = new Dictionary<string,string> {
            { "manaCounter", "Utility.ManaCounterSaveData" }, { "buildings", "Utility.BuildingSaveData" },
            { "units", "Utility.UnitSaveData" }, { "pickableResourcesSaveData", "Utility.PickableResourcesSaveData" }
        };
        static readonly List<string> objects = new List<string> { "" };
        static readonly Dictionary<string,P> fields = new Dictionary<string,P>();
        static readonly HashSet<P> held = new HashSet<P>();
        internal static readonly byte[] Frame = { 17, 25, 39, 45 }, Plain = { 82, 99 };
        internal static int Limit, Capacity, Created, Arrays, Streams, Writes, Copies, Unpacked, Inspected;
        internal static bool Buffer, HasFlight;
        internal static string Fault, Violation;
        internal static int Pins { get { return held.Count; } }
        internal static void Reset(string fault, int limit)
        {
            Fault = fault;
            Limit = limit;
            Violation = null;
            Capacity = Created = Arrays = Streams = Writes = Copies = Unpacked = Inspected = 0;
            HasFlight = false;
            fields.Clear();
        }
        internal static void Expect(bool ok, string detail)
        {
            if (ok) return;
            Violation = detail;
            throw new InvalidOperationException(detail);
        }
        internal static void Fail(string point)
        {
            if (Fault == point) throw new InvalidDataException("Private detail " + point);
        }
        internal static P Id(string name)
        {
            int i = objects.IndexOf(name);
            if (i >= 0) return (P)i;
            objects.Add(name);
            return (P)(objects.Count - 1);
        }
        static string Name(P value) { return objects[(int)value]; }
        static P Need(P value, string message)
        {
            if (value == P.Zero) throw new InvalidOperationException(message);
            return value;
        }
        internal sealed class Ref : IDisposable
        {
            internal P Value;
            internal Ref(P value)
            {
                Value = Need(value,"missing reference");
                Expect(held.Add(value),"duplicate reference");
            }
            public void Dispose()
            {
                Expect(held.Remove(Value),"invalid release");
                Value = P.Zero;
            }
        }
        internal sealed class SaveBuffer : IDisposable
        {
            internal SaveBuffer(int size)
            {
                Expect(!Buffer && size > 0 && size <= Limit && size <= 65536,"unbounded buffer");
                Fail("buffer");
                Capacity = size;
                Buffer = true;
            }
            internal P Value { get { return Id("buffer"); } }
            internal byte[] Copy(int length)
            {
                Expect(Buffer && Streams == 0 && Pins == 0 && Writes == 1 && Copies++ == 0 &&
                    length == Frame.Length && length <= Capacity,"invalid copy");
                Fail("copy");
                return Frame;
            }
            public void Dispose() { Expect(Buffer,"double buffer release"); Buffer = false; }
        }
        internal static P Class(string name) { return Id(name); }
        internal static P New(string name)
        {
            Expect(name == Root && Buffer && Created++ == 0,"unexpected container");
            Fail("constructor");
            return Id(name);
        }
        internal static P ExactObject(P value, P klass)
        {
            if (value == P.Zero || value != klass) throw new InvalidDataException("Private detail object type");
            return value;
        }
        internal static P EmptyBox(P klass)
        {
            Expect(klass == Id(Market) || klass == Id(Flight),"unexpected box");
            if (klass == Id(Flight)) Fail("flight-box");
            return klass;
        }
        static void ValueClass(P klass)
        {
            Expect(Rows.ContainsValue(Name(klass)),"unapproved array type");
            if (Name(klass) == Rows["units"]) Fail("reference-type");
        }
        static P il2cpp_array_new(P klass, UIntPtr count)
        {
            Expect(Rows.ContainsValue(Name(klass)) && count.ToUInt64() == 1 && held.Contains(Id(Root)),
                "wrong allocation");
            Arrays++;
            if (Fault == "allocation" && Arrays == 3) return P.Zero;
            return Id(Name(klass) + "[]");
        }
        internal static void PutReference(P target, string name, P array)
        {
            Expect(target == Id(Root) && held.Contains(target) && held.Contains(array) &&
                Rows.ContainsKey(name) && array == Id(Rows[name] + "[]") && !fields.ContainsKey(name),
                "record assignment");
            if (Fault != "ignored-row" || name != "units") fields.Add(name,array);
        }
        internal static P Field(P target, string member)
        {
            Expect((target == Id(Root) && (Rows.ContainsKey(member) || member == "marketSaveData")) ||
                (target == Id(Market) && member == "airshipFlight"),"invalid field read");
            P value;
            return fields.TryGetValue(member,out value) ? value : P.Zero;
        }
        internal static P ExactMethod(P klass, string name, bool isStatic, string result, params string[] args)
        {
            string signature = Name(klass) + "." + name + "(" + String.Join(",",args) + ")->" + result;
            Expect(!isStatic && (signature == Root + "..ctor()->System.Void" ||
                signature == "System.Type.GetField(System.String)->System.Reflection.FieldInfo" ||
                signature == "System.Reflection.FieldInfo.SetValue(System.Object,System.Object)->System.Void"),
                "unexpected method " + signature);
            if (name == "SetValue") Fail("no-setter");
            return Id(signature);
        }
        internal static P StringValue(string name) { return Id(name); }
        internal static P TypeOf(string name) { return Id(name); }
        internal static P Call(P receiver, string method, params P[] args)
        {
            if (method == "GetField")
            {
                Expect(args.Length == 1 && held.Contains(args[0]) &&
                    ((receiver == Id(Market) && args[0] == Id("airshipFlight")) ||
                    (receiver == Id(Root) && args[0] == Id("marketSaveData"))),"invalid reflection lookup");
                if (Fault == "missing-info") return P.Zero;
                return Id("info." + Name(args[0]));
            }
            bool inner = receiver == Id("info.airshipFlight");
            Expect(method == "SetValue" && (inner || receiver == Id("info.marketSaveData")) && args.Length == 2 &&
                held.Contains(receiver) && held.Contains(args[0]) && held.Contains(args[1]) &&
                args[0] == Id(inner ? Market : Root) && args[1] == Id(inner ? Flight : Market),"invalid setter");
            string field = inner ? "airshipFlight" : "marketSaveData";
            Fail("before-" + field);
            if (Fault != "ignored-" + field)
                fields.Add(field,Fault == "wrong-" + field ? Id("wrong") : args[1]);
            Fail("after-" + field);
            return P.Zero;
        }
        internal static P StaticField(string type, string name)
        {
            Expect(type == Writer && name == "MaximumFileBytes","unexpected static field");
            return (P)Limit;
        }
        internal static int Int(P value) { return (int)value; }
        internal static bool Bool(P value) { return value != P.Zero; }
        internal static P Static(string type, string name, params P[] args)
        {
            if (type == "UnityEngine.Object" && name == "CurrentThreadIsMainThread" && args.Length == 0)
                return Fault == "thread" ? P.Zero : (P)1;
            Expect(type == Writer && name == "WriteGame" && args.Length == 2 && args[0] == Id("stream") &&
                args[1] == Id(Root) && Streams == 1 && held.Contains(args[1]) && Writes++ == 0,
                "unexpected call " + name);
            foreach (var row in Rows)
                Expect(Field(args[1],row.Key) == Id(row.Value + "[]"),"missing record");
            P market = Field(args[1],"marketSaveData");
            HasFlight = market != P.Zero;
            if (HasFlight) Expect(market == Id(Market) && Field(market,"airshipFlight") == Id(Flight),"partial flight");
            Fail("write");
            return P.Zero;
        }
    }

    internal static partial class NativeSaveCodec
    {
        const string Save = N.Root, Codec = N.Writer;
        static void Require(bool ok, string detail) { if (!ok) throw new InvalidDataException(detail); }
        static void WriterContract() { N.Fail("writer"); }
        static void Field(string type, string name, string expected)
        {
            if (N.Rows.ContainsKey(name))
            {
                N.Expect(type == Save && expected == N.Rows[name] + "[]","array contract");
                if (name == "buildings") N.Fail("row-contract");
            }
            else
            {
                bool inner = name == "airshipFlight";
                N.Expect((inner || name == "marketSaveData") && type == (inner ? N.Market : Save) &&
                    expected == "System.Nullable`1<" + (inner ? N.Flight : N.Market) + ">","nullable contract");
                N.Fail("nullable-contract");
            }
        }
        static int Length(P array, int max)
        {
            N.Expect(array != P.Zero && max == 1,"record count limit");
            return N.Fault == "count" ? 0 : 1;
        }
        static int WithStream(P buffer, int size, bool write, Action<P> action)
        {
            N.Expect(N.Buffer && buffer == N.Id("buffer") && size == N.Capacity && write && N.Streams == 0,
                "unexpected stream");
            N.Streams++;
            try { action(N.Id("stream")); return N.Frame.Length; }
            finally { N.Streams--; }
        }
    }

    internal static class WorldEnvelope
    {
        internal static byte[] Unpack(byte[] sample)
        {
            N.Expect(sample == N.Frame && N.Copies == 1 && !N.Buffer && N.Unpacked++ == 0,"invalid envelope input");
            N.Fail("envelope");
            return N.Plain;
        }
    }
    internal static class WorldSchemaCheck
    {
        internal struct Report { internal int Records, OpaqueTypes; internal string Formatters; }
        internal static Report Inspect(byte[] plain)
        {
            N.Expect(plain == N.Plain && N.Unpacked == 1 && N.Inspected++ == 0,"invalid schema input");
            N.Fail("shape");
            return new Report { Records = 17, OpaqueTypes = 4, Formatters = "1/3/5" };
        }
    }

    internal static class TestNativeLayout
    {
        static int checks;
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new Exception(N.Fault + " " + reason);
            checks++;
        }
        static string Run(string fault, int limit)
        {
            N.Reset(fault,limit);
            var logs = new List<string>();
            NativeSaveCodec.InspectLayout(logs.Add);
            Check(N.Violation == null,N.Violation);
            Check(!N.Buffer && N.Pins == 0 && N.Streams == 0,"leaked resources");
            Check(logs.Count == 1 && !logs[0].Contains("Private") && !logs[0].Contains("\n"),"diagnostic scope");
            return logs[0];
        }
        static void Success(string fault, bool flight, int limit = Int32.MaxValue)
        {
            string message = Run(fault,limit);
            Check(message == "Native layout sample (synthetic): bytes=4 flight=" + flight +
                " records=17 opaqueTypes=4 formatters=1/3/5",message);
            Check(N.Created == 1 && N.Arrays == 4 && N.HasFlight == flight &&
                N.Capacity == Math.Min(65536,limit),"incorrect synthetic input");
            Check(N.Writes == 1 && N.Copies == 1 && N.Unpacked == 1 && N.Inspected == 1,"incomplete probe");
        }
        static void Failure(string fault, string stage, int limit = 65536)
        {
            string message = Run(fault,limit);
            Check(message.StartsWith("Native layout unavailable: stage=" + stage + " error="),message);
            bool write = stage == "write" || stage == "copy" || stage == "envelope" || stage == "shape";
            Check(N.Writes == (write ? 1 : 0) && N.Copies == (write && stage != "write" ? 1 : 0) &&
                N.Unpacked == (stage == "envelope" || stage == "shape" ? 1 : 0) &&
                N.Inspected == (stage == "shape" ? 1 : 0),"continued past failure");
            if (stage == "thread" || stage == "writer") Check(N.Created == 0 && N.Arrays == 0,"created before preflight");
        }
        static int Main()
        {
            Console.WriteLine("Runtime " + Environment.Version);
            try
            {
                Success("normal",true);
                Success("small",true,64);
                Failure("thread","thread");
                Failure("writer","writer");
                Failure("zero","writer",0);
                Failure("negative","writer",-1);
                Failure("buffer","writer");
                Failure("constructor","container");
                foreach (string fault in new[] { "row-contract", "reference-type", "allocation", "count", "ignored-row" })
                    Failure(fault,"records");
                foreach (string fault in new[] { "no-setter", "flight-box", "nullable-contract", "missing-info",
                    "before-airshipFlight", "after-airshipFlight", "wrong-airshipFlight", "ignored-airshipFlight",
                    "before-marketSaveData", "ignored-marketSaveData" }) Success(fault,false);
                // Optional setter failures can leave data in the container.
                // A partially assigned market must never reach WriteGame.
                Failure("after-marketSaveData","flight");
                Failure("wrong-marketSaveData","flight");
                foreach (string stage in new[] { "write", "copy", "envelope", "shape" }) Failure(stage,stage);
                Success("retry",true);
                foreach(string scenario in new[]{"normal","seed","shape","envelope","writer"})
                {
                    N.Reset(scenario,65536);
                    int seeds=0,reads=0;
                    string report=null;
                    NativeSaveCodec.InspectLayout(line=>report=line,root=>{
                        Check(N.Buffer && N.Pins>0 && N.Writes==0 && root==N.Id(N.Root),"seed outside sample");
                        ++seeds;
                        N.Fail("seed");
                    },bytes=>{
                        Check(report!=null && N.Pins==0 && !N.Buffer && bytes==N.Plain && N.Inspected==1,
                            "rebuild must use verified copy after writer cleanup");
                        ++reads;
                    });
                    Check(seeds==(scenario=="writer"?0:1) && reads==(scenario=="normal"?1:0) &&
                        N.Pins==0 && !N.Buffer && N.Streams==0,"synthetic reconstruction isolation");
                }
                Console.WriteLine("Checks passed " + checks);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("Fixture failed: " + ex);
                return 1;
            }
        }
    }
}
