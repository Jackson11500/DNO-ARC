using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

class TestControlsJit
{
    static void Main(string[] args)
    {
        try
        {
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
                foreach (var path in args) {
                    var file = Path.Combine(path, new AssemblyName(e.Name).Name + ".dll");
                    if (File.Exists(file)) return Assembly.LoadFrom(file);
                }
                return null;
            };
            int compiled = 0, unity = 0;
            foreach (var entry in new[] {
                "DnoCoop.Core:SessionTimeAuthority:Apply",
                "DnoCoop.Runtime:NetworkSession:RequestTime",
                "DnoCoop.Runtime:NetworkSession:AllowManagedUpdate",
                "DnoCoop.Runtime:NetworkSession:AllowPausedConstruction",
                "DnoCoop.Runtime:Plugin:DrawSessionCard",
                "DnoCoop.GameAdapter:TrainingCommandAdapter:SetRally"
            }) {
                var part = entry.Split(':');
                var assembly = Assembly.LoadFrom(Path.Combine(args[0], part[0] + ".dll"));
                var method = assembly.GetType(part[0] + "." + part[1], true).GetMethod(part[2],
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
                try { RuntimeHelpers.PrepareMethod(method.MethodHandle); compiled++; }
                catch (System.Security.SecurityException e) {
                    if (!e.Message.Contains("ECall")) throw;
                    Console.WriteLine("Unity runtime required: " + entry); unity++;
                }
            }
            Console.WriteLine("PASS controls JIT: " + compiled + " methods; " + unity + " require Unity runtime; game not executed.");
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
