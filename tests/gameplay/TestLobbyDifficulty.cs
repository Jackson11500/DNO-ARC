using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.GameAdapter;

class TestLobbyDifficulty
{
    static int checks;
    static void Check(bool value, string why) { if (!value) throw new Exception(why); checks++; }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            foreach (string dir in args) { string path = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll"); if (File.Exists(path)) return Assembly.LoadFrom(path); }
            return null;
        };
        try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)] static void Run(string[] args)
    {
        // Illustrative fixture, not a hard-coded mapping for any installed map.
        var native = new[] { 5, 3, 0, 1, 2, 4 };
        var order = LobbyDifficulty.Order(6, native);
        Check(order.SequenceEqual(native), "native display ordering is retained");
        Check(!Object.ReferenceEquals(order, native), "a rendered page owns its order snapshot");
        string[] names = { "普通", "困难", "极难", "轻松", "极限", "入门" };
        Check(names[LobbyDifficulty.ActualIndex(order, 0)] == "入门", "display option one resolves its actual native name");
        Check(names[LobbyDifficulty.ActualIndex(order, 5)] == "极限", "last display option does not imply actual index five");
        for (int position = 0; position < order.Length; position++)
        {
            int actual = LobbyDifficulty.ActualIndex(order, position);
            Check(LobbyDifficulty.DisplayIndex(order, actual) == position, "highlight and callback index round-trip");
        }
        Check(LobbyDifficulty.DisplayIndex(order, 5) == 0, "stored index five highlights the first original button");
        Check(LobbyDifficulty.DisplayIndex(order, 99) == -1, "unknown stored index does not select another difficulty");
        foreach (var invalid in new int[][] { null, new[] { 1 }, new[] { 0, 1, 2, 3, 4, 4 }, new[] { -1, 1, 2, 3, 4, 5 }, new[] { 0, 1, 2, 3, 4, 6 } })
            Check(LobbyDifficulty.Order(6, invalid).SequenceEqual(Enumerable.Range(0, 6)), "malformed optional order falls back without losing indices");
        Check(LobbyDifficulty.Order(1, new[] { 0 }).SequenceEqual(new[] { 0 }), "one-difficulty custom/sandbox map");
        Check(LobbyDifficulty.Order(0, null).Length == 0, "empty catalog remains empty");
        foreach (int position in new[] { -1, 6 })
        {
            bool rejected = false;
            try { LobbyDifficulty.ActualIndex(order, position); } catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "out-of-range UI callback cannot select a different difficulty");
        }
        int jit = 0, unity = 0;
        foreach (var type in Types(typeof(LobbyDifficulty))) foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            try { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; }
            catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; unity++; }
        var runtime = Assembly.LoadFrom(Path.Combine(args[0], "DnoCoop.Runtime.dll"));
        var plugin = runtime.GetType("DnoCoop.Runtime.Plugin", true);
        foreach (string name in new[] { "DrawNativeLobby", "DrawLobby", "DrawCheckpointWindow" })
            try { RuntimeHelpers.PrepareMethod(plugin.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).MethodHandle); jit++; }
            catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; unity++; }
        Console.WriteLine("PASS lobby difficulty: " + checks + " mapping assertions; " + jit + " JIT; " + unity + " require Unity. Native assets/localized rendering remain untested.");
    }
    static System.Collections.Generic.IEnumerable<Type> Types(Type type)
    { yield return type; foreach (var child in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) foreach (var item in Types(child)) yield return item; }
}
