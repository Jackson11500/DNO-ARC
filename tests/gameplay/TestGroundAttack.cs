using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Components.Structs;
using DnoCoop.GameAdapter;
using Unity.Mathematics;
using Utility;

class TestGroundAttack
{
    static int checks;
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); checks++; }
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            foreach (string dir in args) { string path = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll"); if (File.Exists(path)) return Assembly.LoadFrom(path); }
            return null;
        };
        try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)] static void Run(string[] args)
    {
        for (int i = 0; i <= 4; i++) Check(GroundAttack.AllowAction(i), "native action remains local " + i);
        foreach (int i in new[] { -1, 5, 255, int.MaxValue }) Check(!GroundAttack.AllowAction(i), "unknown native action rejected");
        foreach (float v in new[] { -10000f, 0f, 10000f }) Check(GroundAttack.ValidPoint(v, -v), "finite wire coordinate boundary");
        foreach (float v in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 10001f, -10001f })
        { Check(!GroundAttack.ValidPoint(v, 0), "bad x rejected"); Check(!GroundAttack.ValidPoint(0, v), "bad z rejected"); }
        var data = new UnitBaseData { minAttackRange = 4f, maxAttackRange = 12f };
        var range = new UnitAttackUtility(1f, 0f, float2.zero, data);
        bool move;
        Check(!range.IsInAttackRange(new float2(3.99f, 0), out move) && !move, "native minimum range forbids too-close point");
        Check(range.IsInAttackRange(new float2(4f, 0), out move), "minimum boundary accepted");
        Check(range.IsInAttackRange(new float2(12f, 0), out move), "normal native range accepted");
        Check(range.IsInAttackRange(new float2(13f, 0), out move), "unit radius and maximum equality retained");
        Check(!range.IsInAttackRange(new float2(13.01f, 0), out move) && move, "outside range requests original navigation utility");
        Check(!range.IsInAttackRange(new float2(10f, 10f), out move) && move, "distance is Euclidean, not rectangle");
        int jit = 0, unity = 0;
        foreach (var type in Types(typeof(GroundAttack))) foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            Prepare(method, ref jit, ref unity);
        foreach (string[] method in new[] { new[] { "UnitCommandAdapter", "Commit" }, new[] { "NetworkWorld", "CaptureTowerCombatInput" }, new[] { "ReplicaGate", "FilterInput" } })
            Prepare(typeof(GroundAttack).Assembly.GetType("DnoCoop.GameAdapter." + method[0], true).GetMethod(method[1], BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance), ref jit, ref unity);
        Console.WriteLine("PASS GroundAttack: " + checks + " native range/action/point assertions; " + jit + " JIT; " + unity + " Unity ECall boundaries. ECS shooting/visual behavior requires real-game testing.");
    }
    static void Prepare(MethodInfo method, ref int jit, ref int unity)
    {
        try { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; }
        catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; unity++; }
    }
    static System.Collections.Generic.IEnumerable<Type> Types(Type t)
    { yield return t; foreach (var c in t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) foreach (var v in Types(c)) yield return v; }
}
