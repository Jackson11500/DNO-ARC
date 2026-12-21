using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.Runtime;
using UnityEngine;

class TestPresencePresentation
{
    static int checks;
    static void Check(bool value, string why) { if (!value) throw new Exception(why); checks++; }
    static bool Near(float a, float b) { return Math.Abs(a - b) < .001f; }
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
        Check(PresencePresentation.NormalizeMode(-1) == 1 && PresencePresentation.NormalizeMode(3) == 1, "bad saved preference falls back to pointer");
        int mode = 0;
        for (int i = 0; i < 12; i++) { Check(mode == i % 3, "hotkey cycles all three display states"); mode = PresencePresentation.NextMode(mode); }
        Check(PresencePresentation.Shortcut(-10) == KeyCode.F7 && PresencePresentation.Shortcut(99) == KeyCode.F7, "bad saved shortcut is safe default");
        Check(PresencePresentation.Shortcut(0) == KeyCode.F6 && PresencePresentation.Shortcut(1) == KeyCode.F7 && PresencePresentation.Shortcut(2) == KeyCode.F9 && PresencePresentation.Shortcut(3) == KeyCode.F10, "available Ctrl shortcuts are deterministic");
        Check(PresencePresentation.Fresh(100, 103) && !PresencePresentation.Fresh(100, 103.01), "stale cursor expires at bounded wall-clock age");
        Check(!PresencePresentation.Fresh(102, 100) && !PresencePresentation.Fresh(double.NaN, 100) && !PresencePresentation.Fresh(100, double.PositiveInfinity), "invalid timestamps never draw");
        Check(PresencePresentation.SafeName("<b>队友</b>\r\n名字", 40) == "<b>队友</b>  名字", "name line breaks sanitized; markup remains literal for richText=false");
        Check(PresencePresentation.SafeName(null, 30) == "昵称待同步", "unknown nickname never invented");
        Check(!Char.IsHighSurrogate(PresencePresentation.SafeName("ab\ud83d\ude03cd", 4)[2]), "name truncation does not split surrogate pair");
        Check(PresencePresentation.LatencyLabel(2, true, -1) == "测量中", "unknown latency is never fake zero");
        Check(PresencePresentation.LatencyLabel(2, false, 12) == "已离线" && PresencePresentation.LatencyLabel(0, true, 0) == "房主", "host/local and disconnected labels accurate");
        Check(PresencePresentation.LatencyLabel(2, true, 124) == "124 ms", "measured latency shown in milliseconds");
        PresencePresentation.SetRoster(new[] { "房主", "队友" }, new[] { true, true });
        Check(PresencePresentation.ExtraHeight() == 152, "two-player card uses only two rows");
        PresencePresentation.SetRoster(new[] { "房主", "队友", "离线玩家", "", "", "" }, new[] { true, true, false, false, false, true });
        Check(PresencePresentation.ExtraHeight() == 208, "named disconnected and unnamed connected players retain rows");
        for (int a = 0; a < 6; a++) for (int b = a + 1; b < 6; b++)
        { Color ca = PresencePresentation.PlayerColor(a), cb = PresencePresentation.PlayerColor(b); Check(ca.r != cb.r || ca.g != cb.g || ca.b != cb.b, "each slot has distinct marker and row color"); }
        Vector2 ground;
        Check(PresencePresentation.GroundPoint(new Vector3(20, 10, 30), new Vector3(1, -1, 2), 1000, out ground) && Near(ground.x, 30) && Near(ground.y, 50), "ray produces absolute map coordinate rather than relative screen point");
        Check(PresencePresentation.GroundPoint(new Vector3(120, 10, -70), new Vector3(1, -1, 2), 1000, out ground) && Near(ground.x, 130) && Near(ground.y, -50), "camera translation translates world footprint");
        Check(PresencePresentation.GroundPoint(new Vector3(20, 20, 30), new Vector3(1, -1, 2), 1000, out ground) && Near(ground.x, 40) && Near(ground.y, 70), "camera height changes footprint");
        Check(!PresencePresentation.GroundPoint(new Vector3(0, 10, 0), new Vector3(1, 0, 0), 1000, out ground), "horizon ray does not create infinite trapezoid");
        Check(!PresencePresentation.GroundPoint(new Vector3(0, 10, 0), new Vector3(1, 1, 0), 1000, out ground), "ground behind camera is rejected");
        Check(!PresencePresentation.GroundPoint(new Vector3(0, float.NaN, 0), new Vector3(1, -1, 0), 1000, out ground), "nonfinite ray is rejected");
        Check(!PresencePresentation.GroundPoint(new Vector3(0, 10, 0), new Vector3(1000, -.001f, 0), 1000, out ground), "far oblique intersection is bounded without deforming corner");
        Check(PresencePresentation.GroundPoint(new Vector3(-20, 10, 30), new Vector3(0, -1, 0), 1000, out ground) && Near(ground.x, -20) && Near(ground.y, 30), "orthographic vertical corner retains map XZ");
        Vector2 start = new Vector2(-10, 50), end = new Vector2(110, 50);
        Check(PresencePresentation.ClipLine(ref start, ref end, 100, 100) && Near(start.x, 0) && Near(end.x, 100) && Near(start.y, 50), "long footprint edge clipped to viewport");
        start = new Vector2(-20, -20); end = new Vector2(-10, -10);
        Check(!PresencePresentation.ClipLine(ref start, ref end, 100, 100), "outside segment omitted");
        start = new Vector2(50, -10); end = new Vector2(50, 200);
        Check(PresencePresentation.ClipLine(ref start, ref end, 100, 100) && Near(start.y, 0) && Near(end.y, 100), "vertical edge clips without division by zero");
        start = new Vector2(10, 10); end = new Vector2(40, 40);
        Check(PresencePresentation.ClipLine(ref start, ref end, 100, 100) && Near(start.x, 10) && Near(end.x, 40), "onscreen edge unchanged");
        start = new Vector2(float.NaN, 10); end = new Vector2(40, 40);
        Check(!PresencePresentation.ClipLine(ref start, ref end, 100, 100), "nonfinite projection rejected");
        start = new Vector2(0, 0); end = new Vector2(10, 10);
        Check(!PresencePresentation.ClipLine(ref start, ref end, float.PositiveInfinity, 100), "invalid viewport rejected");
        int jit = 0, unity = 0;
        foreach (var method in typeof(PresencePresentation).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            try { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; }
            catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; unity++; }
        }
        Console.WriteLine("PASS PresencePresentation: " + checks + " mode/identity/geometry/clipping assertions; " + jit + " JIT; " + unity + " Unity ECall boundaries. Actual camera, GUI and PlayerPrefs require in-game validation.");
    }
}
