using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DnoCoop.Core;
using DnoCoop.GameAdapter;

static class TestCheckpointFog
{
    static readonly string Hash = new string('A', 64);
    static Action<byte[],string> check;
    static Func<byte[],byte[]> view;
    static int checks;

    static void Assert(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        ++checks;
    }
    static string Grid(int cells)
    {
        var b = new StringBuilder(2 * cells);
        for (int i = 0; i < cells; ++i) { if (i > 0) b.Append(','); b.Append(i & 1); }
        return b.ToString();
    }
    static string Fixture(string a, string b)
    {
        return "{\"Format\":5,\"BootstrapHash\":\"" + Hash + "\",\"Explored\":[" + a +
            "],\"Visible\":[" + b + "],\"Objects\":[],\"Spells\":\"" +
            Convert.ToBase64String(new SpellCheckpoint().Encode()) + "\",\"Commands\":\"" +
            Convert.ToBase64String(new CommandCheckpoint().Encode()) + "\",\"Campaign\":\"" +
            Convert.ToBase64String(new CampaignProgress { CatalogHash = Hash }.Encode()) + "\"}";
    }
    static Type Error(Action f)
    {
        try { f(); return null; } catch (Exception e) { return e.GetType(); }
    }
    static void Compare(byte[] bytes, bool accept, bool fast, string hash)
    {
        var saved = (byte[])bytes.Clone();
        var expected = Error(() => ReplicaWireValidator.Parse(bytes,hash));
        var result = Error(() => check(bytes,hash));
        Assert(accept == (expected == null) && result == expected, "differing validation " + expected + " / " + result);
        Assert(fast == !Object.ReferenceEquals(view(bytes),bytes), "incorrect fast path");
        Assert(saved.SequenceEqual(bytes), "source mutated");
    }
    static void Case(string text, bool accept, bool fast)
    {
        Compare(Encoding.UTF8.GetBytes(text), accept, fast, Hash);
    }
    static void Run(string[] args)
    {
        var type = typeof(ReplicaWireValidator).Assembly.GetType("DnoCoop.GameAdapter.CheckpointFog", true);
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        check = (Action<byte[],string>)Delegate.CreateDelegate(typeof(Action<byte[],string>), type.GetMethod("ValidateCommit", flags));
        view = (Func<byte[],byte[]>)Delegate.CreateDelegate(typeof(Func<byte[],byte[]>), type.GetMethod("ValidationView", flags));
        string grid = Grid(2048);
        string sample = Fixture(grid,grid);
        Case(sample, true, true);
        Case(Fixture("1","0"), true, false);
        Case(Fixture("",""), false, false);
        Case(Fixture(grid,grid + ",1"), false, false);
        Case(" " + sample, true, false);
        foreach (var value in new[] { "0", "1", "-1", "2", "2147483647", "-2147483648", " 1 " })
            Case(Fixture(grid + "," + value, grid + ",0"), true, value == "0" || value == "1");
        foreach (var value in new[] { "2147483648", "-2147483649", "99999999999999999999999999999", "null", "false", "1.0", "1e1", "\"1\"", "[0]", "{}", "0,1", "1 0", "0:1" })
        {
            Case(Fixture(grid + "," + value,grid + ",1"), false, false);
            Case(Fixture(grid + ",0",grid + "," + value), false, false);
        }
        Compare(Encoding.UTF8.GetBytes(sample), false, true, new string('C',64));
        Case(sample + "{}",false,true);
        Case(sample.Replace("\"Objects\":[]","\"Objects\":[],\"Explored\":[0]"),false,true);
        Case(sample.Replace("\"Objects\":[]","\"Objects\":[{\"Id\":1,\"Id\":1}]"),false,true);
        Case(sample.Replace("\"Objects\":[]","\"Objects\":[[[[[[[[[1]]]]]]]]]"),false,true);
        Case(sample.Replace("\"Spells\":\"","\"Spells\":\"!"),false,true);
        Case(sample.Replace("\"Commands\":\"","\"Commands\":\"!"),false,true);
        Case(sample.Replace("\"Campaign\":\"","\"Campaign\":\"!"),false,true);
        Case(sample.Substring(0,sample.Length - 1),false,true);
        var broken = Encoding.UTF8.GetBytes(sample);
        broken[broken.Length-4] = 0xff;
        Compare(broken,false,true,Hash);
        var loaded = ReplicaWireValidator.Parse(Encoding.UTF8.GetBytes(sample),Hash);
        Assert(loaded["Explored"].Count() == 2048 && loaded["Visible"].Count() == 2048, "full load");
        string large = Grid(1000000);
        var bytes = Encoding.UTF8.GetBytes(Fixture(large,large));
        check(bytes,Hash);
        Assert(view(bytes).Length == bytes.Length - 3999996, "full dimension scan");
        Console.WriteLine("PASS {0} checkpoint fog assertions including unmodified input, 1M cells per layer, strict JSON, full load and original fallback.",checks);
    }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s,e) => {
            string file = new AssemblyName(e.Name).Name + ".dll";
            foreach (var dir in args) if (File.Exists(Path.Combine(dir,file))) return Assembly.LoadFrom(Path.Combine(dir,file));
            return null;
        };
        try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
