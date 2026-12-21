using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using DnoCoop.Core;
using DnoCoop.GameAdapter;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

static class TestCheckpointEncoding
{
    const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    const string Text = "\u5408\u4f5c\u5b58\u6863\ud83c\udff0\t\r\n\"\\\u0000\u2028\u2029";
    static int checks;

    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        checks++;
    }

    static void Same(byte[] expected, byte[] actual, string name)
    {
        Check(expected.SequenceEqual(actual), name + " bytes changed");
    }

    // The two original p103 conversion expressions are the reference, down to
    // the serializer overload and UTF-8 replacement behavior.
    static byte[] PreviousBootstrap(JObject root)
    {
        return Encoding.UTF8.GetBytes(root.ToString(Formatting.None));
    }

    static byte[] PreviousReplica(object value)
    {
        return Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value));
    }

    static void EncodeWorld()
    {
        // Utility.SaveContainer has a plain managed constructor. Do not enter a
        // world or call the native capture routines to obtain this sample.
        var codec = new BootstrapCodec();
        var method = typeof(BootstrapCodec).GetMethod("Encode");
        var type = method.GetParameters()[0].ParameterType;
        var save = Activator.CreateInstance(type);
        var config = type.GetField("serializedMissionConfig");
        var serializer = (JsonSerializer)typeof(BootstrapCodec)
            .GetField("serializer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(codec);
        type.GetField("difficultyIndex").SetValue(save, 5);
        type.GetField("shorelineSDF").SetValue(save, new float[] { 0, -0.125f, 1e-26f, 19.125f });
        type.GetField("fogMapStatic").SetValue(save, new int[] { 1, -1, 0, 9 });
        foreach (string value in new string[] { null, "", Text })
        {
            config.SetValue(save, value);
            var payload = JObject.FromObject(save, serializer);
            if (!String.IsNullOrEmpty(value)) payload["serializedMissionConfig"] = JValue.CreateNull();
            var original = new JObject {
                { "format", 1 }, { "gameHash", BootstrapCodec.GameHash },
                { "schemaHash", codec.SchemaHash }, { "worldEpoch", 1 }, { "payload", payload }
            };
            var bytes = (byte[])method.Invoke(codec, new object[] { save });
            Same(PreviousBootstrap(original), bytes, "BootstrapCodec.Encode");
            Check((string)config.GetValue(save) == value, "native save object mutated");
        }
    }

    static ReplicaBaseline Sample()
    {
        var hash = new string('A', 64);
        return new ReplicaBaseline {
            BootstrapHash = hash,
            Explored = new[] { 0, 1, Int32.MinValue, Int32.MaxValue },
            Visible = new[] { 1, 0, 7, 0 },
            Objects = new[] {
                new ReplicaObjectState { Id = 1, ObjectId = 85, X = 3.125f, Y = -1.5f, Z = 1e-24f,
                    Health = 89.75f, AttackTimer = 1e7f, Disabled = true, BarFill = 0.75f },
                new ReplicaObjectState { Id = UInt64.MaxValue, ObjectId = 12, Z = -0.0f, BarFill = null }
            },
            Campaign = Convert.ToBase64String(new CampaignProgress { CatalogHash = hash }.Encode()),
            Commands = Convert.ToBase64String(new CommandCheckpoint().Encode())
        };
    }

    sealed class CustomInts : JsonConverter
    {
        public int Calls;
        public override bool CanConvert(Type type) { return type == typeof(int[]); }
        public override object ReadJson(JsonReader reader, Type type, object existing, JsonSerializer serializer)
        {
            throw new NotSupportedException();
        }
        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            Calls++;
            writer.WriteValue("custom-" + ((int[])value).Length);
        }
    }

    static void CheckReplica(Func<object, byte[]> encode)
    {
        var sample = Sample();
        Check(JsonConvert.DefaultSettings == null, "unconfigured defaults for ordinary encoding");
        var previous = PreviousReplica(sample);
        var result = encode(sample);
        Same(previous, result, "format 5");
        ReplicaWireValidator.Parse(result, sample.BootstrapHash);
        var other = new { Other = new[] { -8, 0, 5 }, Longs = new[] { Int64.MinValue, 1L } };
        Same(PreviousReplica(other), encode(other), "unrelated object and arrays");
        var values = new[] { 0, 1, -17, 9, Int32.MaxValue, Int32.MinValue, 0 };
        Same(PreviousReplica(values), encode(values), "unrelated root integer array");
        var shared = Sample();
        shared.Explored = shared.Visible = values;
        Same(PreviousReplica(shared), encode(shared), "aliased fog arrays");
        shared.Explored = null;
        shared.Visible = new int[0];
        Same(PreviousReplica(shared), encode(shared), "null and empty preserve serializer semantics");
        Check(JsonConvert.DefaultSettings == null, "local writer changed global defaults");
        sample.Campaign = Text;
        sample.Objects[1].Health = Single.NaN;
        var defaults = JsonConvert.DefaultSettings;
        int calls = 0;
        try
        {
            JsonConvert.DefaultSettings = delegate {
                calls++;
                return new JsonSerializerSettings { Formatting = Formatting.Indented,
                    StringEscapeHandling = StringEscapeHandling.EscapeNonAscii,
                    FloatFormatHandling = FloatFormatHandling.DefaultValue };
            };
            Same(PreviousReplica(sample), encode(sample), "custom default settings");
            Check(calls == 2, "exactly one serializer per encoding");
            var custom = new CustomInts();
            JsonConvert.DefaultSettings = () => new JsonSerializerSettings { Converters = { custom } };
            Same(PreviousReplica(sample), encode(sample), "user-supplied int[] converter");
            Check(custom.Calls == 4, "both arrays passed to configured converter on both paths");
            JsonConvert.DefaultSettings = delegate { calls++; return null; };
            Same(PreviousReplica(sample), encode(sample), "null settings from factory");
            Check(calls == 4, "factory called once even if it returns null");
            var failure = new InvalidOperationException("settings failed");
            JsonConvert.DefaultSettings = delegate { throw failure; };
            try { encode(sample); throw new Exception("settings error silently ignored"); }
            catch (InvalidOperationException e) { Check(e == failure, "factory error propagation"); }
        }
        finally { JsonConvert.DefaultSettings = defaults; }
        Same(previous, result, "returned buffer ownership");
    }

    static void ByteLimit(Type writer)
    {
        // Feed a page repeatedly to test the exact cap without constructing an
        // oversized object graph or allocating a second 64 MiB result.
        using (var stream = (Stream)Activator.CreateInstance(writer, BindingFlags.NonPublic |
            BindingFlags.Instance, null, new object[] { "limit" }, null))
        {
            var page = new byte[32768];
            for (int i = 0; i < 2048; i++) stream.Write(page, 0, page.Length);
            Check(stream.Length == 67108864, "64 MiB inclusive");
            try { stream.Write(page, 0, 1); throw new Exception("accepted oversized output"); }
            catch (InvalidDataException e) { Check(e.Message == "limit", "byte cap"); }
        }
    }

    static long Measure(Func<byte[]> encode, Func<long> allocated)
    {
        encode();
        long best = Int64.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            long before = allocated();
            byte[] bytes = encode();
            best = Math.Min(best, allocated() - before);
            GC.KeepAlive(bytes);
        }
        return best;
    }

    static void Compare(string name, Func<byte[]> original, Func<byte[]> next)
    {
        byte[] expected = original();
        Same(expected, next(), name);
        var counter = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
        if (counter == null) { Console.WriteLine(name + " allocation counter unavailable"); return; }
        var allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), counter);
        long before = Measure(original, allocated), after = Measure(next, allocated);
        Console.WriteLine("{0} outputBytes={1} allocatedBytes={2}->{3}", name, expected.Length, before, after);
        Check(after < before, name + " temporary allocation did not decrease");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var type = typeof(BootstrapCodec).Assembly.GetType("DnoCoop.GameAdapter.CheckpointEncoding", true);
        var bootstrap = (Func<JObject, byte[]>)Delegate.CreateDelegate(typeof(Func<JObject, byte[]>),
            type.GetMethod("Bootstrap", Static));
        var replica = (Func<object, byte[]>)Delegate.CreateDelegate(typeof(Func<object, byte[]>),
            type.GetMethod("Replica", Static));
        EncodeWorld();
        CheckReplica(replica);
        var root = new JObject {
            { "text", Text }, { "badUtf16", "\ud800and\udc00" },
            { "values", new JArray(null, 1.25f, -2.125d, 123.400m, Double.NaN, Single.PositiveInfinity, false) }
        };
        Same(PreviousBootstrap(root), bootstrap(root), "UTF-8 and floats");
        // Six chars precede the value. Split a surrogate pair directly at a
        // StreamWriter boundary and check an exact output page, plus neighbours.
        foreach (var n in new[] { 4088, 4089, 32758, 32759, 32760, 65527 })
        {
            var edge = new JObject { { "x", new string('x', n) } };
            Same(PreviousBootstrap(edge), bootstrap(edge), "page edge");
            edge["x"] = new string('x', n) + Text.Substring(4);
            Same(PreviousBootstrap(edge), bootstrap(edge), "surrogate split");
        }
        var large = new JObject { { "payload", new string('A', 1048576) + Text } };
        Compare("bootstrap-json", () => PreviousBootstrap(large), () => bootstrap(large));
        var grid = Sample();
        grid.Explored = new int[131072];
        grid.Visible = Enumerable.Repeat(1, 131072).ToArray();
        Compare("replica-json", () => PreviousReplica(grid), () => replica(grid));
        ByteLimit(type);
    }

    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            foreach (string dir in args)
            {
                string path = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Run();
            Console.WriteLine("PASS checkpoint UTF-8: {0} checks, managed synthetic data only. No ECS or file saves.", checks);
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
