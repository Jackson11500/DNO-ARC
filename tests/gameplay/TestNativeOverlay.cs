using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

class TestNativeOverlay
{
    static int bindings;
    static void Check(bool value, string message) { if (!value) throw new Exception(message); bindings++; }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { foreach (string directory in args) { string path = Path.Combine(directory, new AssemblyName(e.Name).Name + ".dll"); if (File.Exists(path)) return Assembly.LoadFrom(path); } return null; };
        try { Run(args[0]); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
    static void NativeListContract(Type type)
    {
        var constructor = type.GetConstructors().Single(c => c.GetParameters().Length == 2 && c.GetParameters()[0].ParameterType == typeof(int));
        Type allocator = constructor.GetParameters()[1].ParameterType;
        Check(allocator.Name == "Allocator" || allocator.GetMethods(BindingFlags.Public | BindingFlags.Static).Any(m => m.Name == "op_Implicit" && m.ReturnType == allocator && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name == "Allocator"), "NativeList allocator conversion");
        Type value = type.GetGenericArguments()[0];
        Check(type.GetMethods().Count(m => m.Name == "Add" && m.GetParameters().Length == 1 && (m.GetParameters()[0].ParameterType == value || m.GetParameters()[0].ParameterType == value.MakeByRefType())) == 1, "NativeList Add overload");
        Check(typeof(IDisposable).IsAssignableFrom(type), "NativeList disposal");
        Check(type.GetMethod("AsParallelWriter") != null, "Native radius append writer");
    }
    static void Run(string directory)
    {
        var adapter = Assembly.LoadFrom(Path.Combine(directory, "DnoCoop.GameAdapter.dll"));
        var overlay = adapter.GetType("DnoCoop.GameAdapter.NativeConstructionOverlay", true);
        RuntimeHelpers.RunClassConstructor(overlay.TypeHandle);
        var nativeBindings = overlay.GetNestedType("Bindings", BindingFlags.NonPublic);
        RuntimeHelpers.RunClassConstructor(nativeBindings.TypeHandle);
        foreach (var field in nativeBindings.GetFields(BindingFlags.Static | BindingFlags.NonPublic).Where(f => f.IsInitOnly)) Check(field.GetValue(null) != null, "Unbound native field " + field.Name);
        var game = Assembly.Load("DNO.Main");
        var system = game.GetType("Systems.ConstructionSystems.ConstructionSystem", true);
        var state = game.GetType("Systems.GameStateSystems.GameStateUpdateHandler", true);
        foreach (string field in new[] { "_inConstructionAffectorFood", "_inConstructionAffectorHousemates", "_inConstructionAffectorProduce", "_inConstructionAffectorHospital", "_inConstructionAffectorArmyLimiter", "_inConstructionRadiusAffector" })
            Check(state.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic) != null, "Native affector query " + field);
        foreach (string name in new[] { "FillFogCellJob", "FillAllowedCellJob", "FillPlacementsCellJob" }) {
            var job = system.GetNestedType(name, BindingFlags.NonPublic); Check(job != null, "Missing native job " + name);
            foreach (string field in name == "FillFogCellJob" ? new[] { "_space", "_globalSpace", "_cellFlags", "_modeType" } : name == "FillAllowedCellJob" ? new[] { "_cellFlags", "_modeType", "_sectionBuildingData" } : new[] { "_space", "_cellFlags", "_globalMap", "_rotationMap", "_buildingWorldHalfSize", "_buildingObjectId", "_faction" })
                Check(job.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic) != null, "Missing native job field " + name + "." + field);
        }
        NativeListContract((Type)nativeBindings.GetField("radiusListType", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null));
        NativeListContract((Type)nativeBindings.GetField("positionListType", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null));
        var policy = overlay.GetNestedType("RefreshPolicy", BindingFlags.Public);
        object gate = Activator.CreateInstance(policy);
        Func<int, bool> begin = frame => (bool)policy.GetMethod("BeginFrame").Invoke(gate, new object[] { frame });
        Func<double, bool, bool> refresh = (time, changed) => (bool)policy.GetMethod("NeedsRefresh").Invoke(gate, new object[] { time, changed });
        Action<double> commit = time => policy.GetMethod("Commit").Invoke(gate, new object[] { time });
        Check(begin(100) && refresh(1, false), "First preview refresh"); commit(1);
        Check(!begin(100), "Repeated OnGUI same frame must not rerun jobs/upload");
        Check(begin(101) && !refresh(1.05, false), "Unchanged preview uses native mask cache");
        Check(refresh(1.05, true), "Coordinate/rotation/route changes refresh immediately");
        Check(refresh(1.13, false), "Dynamic fog/occupancy refresh deadline");
        Check(refresh(0.1, false), "Clock reset cannot retain stale cache");
        int prepared = 0, native = 0;
        foreach (var type in new[] { overlay }.Concat(overlay.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)))
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)) {
                if (method.ContainsGenericParameters || method.GetMethodBody() == null) continue;
                try { RuntimeHelpers.PrepareMethod(method.MethodHandle); prepared++; }
                catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; native++; Console.WriteLine("UNITY REQUIRED " + type.Name + "." + method.Name + ": native ECall"); }
            }
        var release = overlay.GetMethod("Release");
        release.Invoke(null, new object[] { null }); Check(true, "Release before first preview");
        Console.WriteLine("PASS native overlay contracts: " + bindings + " bindings/cache/lifecycle assertions; " + prepared + " methods JIT; " + native + " native ECall methods require Unity. Native jobs, GPU mask and cancellation visuals require Unity.");
    }
}
