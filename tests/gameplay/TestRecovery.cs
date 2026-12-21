using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

class TestRecovery
{
    static IEnumerable<Type> Types(Type type) { yield return type; foreach (var n in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) foreach (var t in Types(n)) yield return t; }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
            foreach (var path in args) { var file = Path.Combine(path, new AssemblyName(e.Name).Name + ".dll"); if (File.Exists(file)) return Assembly.LoadFrom(file); } return null;
        };
        try
        {
            var assembly = Assembly.LoadFrom(Path.Combine(args[0], "DnoCoop.GameAdapter.dll")); int jit = 0, unity = 0;
            var methods = new List<MethodBase>();
            foreach (string name in new[] { "NetworkWorld", "WavePresentationWorld" })
                methods.AddRange(assembly.GetType("DnoCoop.GameAdapter." + name, true).GetConstructors());
            foreach (var type in Types(assembly.GetType("DnoCoop.GameAdapter.ConstructionRollback", true)))
            {
                methods.AddRange(type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly));
                methods.AddRange(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance));
            }
            foreach (var method in methods)
            {
                try { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; }
                catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; Console.WriteLine("Unity runtime required: " + method.DeclaringType.Name + "." + method.Name); unity++; }
            }
            Console.WriteLine("PASS recovery JIT: " + jit + " methods/constructors; " + unity + " require Unity runtime. Game not started.");
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
