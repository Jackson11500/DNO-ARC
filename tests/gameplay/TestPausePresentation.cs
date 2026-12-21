using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.GameAdapter;

class TestPausePresentation
{
    static int checks;
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); checks++; }
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            foreach (string dir in args) { string path = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll"); if (File.Exists(path)) return Assembly.LoadFrom(path); }
            return null;
        };
        try { Run(); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)] static void Run()
    {
        for (int consumed = 0; consumed != 2; consumed++) for (int host = 0; host != 2; host++) for (int movie = 0; movie != 2; movie++)
            Check(PausedHudInput.HostFallback(consumed != 0, host != 0, movie != 0) == (consumed == 0 && host == 1 && movie == 0),
                "host-only fallback never duplicates guest snapshot clicks or bypasses movies");
        foreach (int cursor in new[] { -1, 0, 1, int.MaxValue })
        { Check(PausedHudInput.Index(cursor, 0) == -1, "empty indicator has no location"); Check(PausedHudInput.Index(cursor, -1) == -1, "invalid count has no location"); }
        Check(PausedHudInput.Index(-1, 2) == 0, "corrupt negative cursor resets safely");
        Check(PausedHudInput.Index(10, 2) == 0, "removed references cannot leave stale cursor");
        int next = 0;
        for (int click = 0; click != 12; click++)
        {
            int chosen = PausedHudInput.Index(next, 3);
            Check(chosen == click % 3, "repeated paused and resumed clicks cycle using the same native cursor"); next = chosen + 1;
        }
        Check(PausedHudInput.Index(next, 1) == 0, "row shrink wraps without indexing an old target");
        Check(PausedHudInput.Index(1, 3) == 1, "existing native cursor is retained when row grows");
        int jit = 0, unity = 0;
        foreach (var method in typeof(PausedHudInput).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            Prepare(method, ref jit, ref unity);
        Prepare(typeof(PausedHudInput).Assembly.GetType("DnoCoop.GameAdapter.NetworkWorld", true).GetMethod("CaptureInput"), ref jit, ref unity);
        Console.WriteLine("PASS PausePresentation: " + checks + " authority/movie/cursor assertions; " + jit + " JIT; " + unity + " Unity ECall boundaries. Actual camera and native row buffers require in-game testing.");
    }
    static void Prepare(MethodInfo method, ref int jit, ref int unity)
    {
        try { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; }
        catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; unity++; }
    }
}
