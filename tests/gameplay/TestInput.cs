using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

class TestInput
{
    static int checkedMethods, unityRequired;
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static void Prepare(MethodInfo method)
    {
        try { RuntimeHelpers.PrepareMethod(method.MethodHandle); checkedMethods++; }
        catch (System.Security.SecurityException e)
        {
            if (e.Message.IndexOf("ECall", StringComparison.Ordinal) < 0) throw;
            Console.WriteLine("UNITY RUNTIME REQUIRED: " + method.DeclaringType.Name + "." + method.Name);
            unityRequired++;
        }
    }
    static void Main(string[] args)
    {
        try
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                string name = new AssemblyName(e.Name).Name + ".dll";
                foreach (string dir in args) { string path = Path.Combine(dir, name); if (File.Exists(path)) return Assembly.LoadFrom(path); }
                return null;
            };
            var adapter = Assembly.LoadFrom(Path.Combine(args[0], "DnoCoop.GameAdapter.dll"));
            var helper = adapter.GetType("DnoCoop.GameAdapter.InputSupport", true);
            var allow = helper.GetMethod("AllowNativeCommand");
            var list = new HashSet<string>(StringComparer.Ordinal) { "Components.Commands.CameraMoveCommandData" };
            Func<string, bool, bool> permitted = (name, armed) => (bool)allow.Invoke(null, new object[] { list, name, armed });
            foreach (bool replica in new[] { false, true })
            {
                Check(permitted("Components.Commands.CameraMoveCommandData", replica), "Original local command lost");
                foreach (string name in new[] { "ClickUIIndicatorLeftCommand", "ClickUIIndicatorRightCommand" })
                    Check(permitted("Components.Commands." + name, replica) == !replica, "HUD role isolation failed");
                foreach (string name in new[] { "Components.Commands.UnitCommands.UnitAttackPointCommand",
                    "Components.RawComponents.UIComponents.UIBridgeCommandCopyBuildingForConstructionCommand", "UnknownCommand" })
                    Check(!permitted(name, replica), "Unexpected native input permitted: " + name);
            }
            Check(list.Count == 1, "Existing whitelist mutated");
            Console.WriteLine("PASS host HUD accepted; replica HUD remains isolated; existing local commands preserved; unimplemented commands remain blocked.");
            var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            foreach (var method in helper.GetMethods(flags)) Prepare(method);
            Prepare(adapter.GetType("DnoCoop.GameAdapter.ReplicaGate", true).GetMethod("FilterInput", flags));
            Prepare(adapter.GetType("DnoCoop.GameAdapter.LocalConstructionPreview", true).GetMethod("Consume", flags));
            var runtime = Assembly.LoadFrom(Path.Combine(args[0], "DnoCoop.Runtime.dll"));
            Prepare(runtime.GetType("DnoCoop.Runtime.NetworkSession", true).GetMethod("NotifyResult", flags));
            Console.WriteLine("PASS " + checkedMethods + " input methods JIT-validated; " + unityRequired + " require Unity ECall. No in-game input was executed.");
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
