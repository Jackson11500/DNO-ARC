using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
class JitScene {
    static int skipped;
    static bool Prepare(MethodInfo m){try{RuntimeHelpers.PrepareMethod(m.MethodHandle);return true;}catch(System.Security.SecurityException e){if(e.Message.IndexOf("ECall",StringComparison.Ordinal)<0)throw;Console.WriteLine("UNITY RUNTIME REQUIRED: "+m.DeclaringType.Name+"."+m.Name);skipped++;return false;}}
    static void Main(string[] args){try{
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{string name=new AssemblyName(e.Name).Name+".dll";foreach(string dir in args){string p=Path.Combine(dir,name);if(File.Exists(p))return Assembly.LoadFrom(p);}return null;};
        var assembly=Assembly.LoadFrom(Path.Combine(args[0],"DnoCoop.GameAdapter.dll"));var type=assembly.GetType("DnoCoop.GameAdapter.SceneWorld",true);int count=0;
        foreach(var m in type.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static|BindingFlags.DeclaredOnly)){
            var method=m;if(m.ContainsGenericParameters)method=m.MakeGenericMethod(Assembly.LoadFrom(Path.Combine(args[1],"DNO.Main.dll")).GetType("Components.Health",true));if(Prepare(method))count++;
        }
        foreach(string entry in new[]{"ConstructionCommandAdapter:Commit","UnitCommandAdapter:PrepareFormation","NetworkWorld:CreateCatalog","NetworkWorld:ApplyCatalog","NetworkWorld:CapturePickableBaseline","NetworkWorld:FinishPickableBaseline","NetworkWorld:CaptureSlice","NetworkWorld:Apply","NetworkWorld:Dispose","LocalWorkRadiusPresentation:Draw","LocalConstructionPreview:TryWorkRadius"}){var parts=entry.Split(':');var owner=assembly.GetType("DnoCoop.GameAdapter."+parts[0],true);var method=owner.GetMethod(parts[1],BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static);if(Prepare(method))count++;}
        Console.WriteLine("PASS "+count+" methods JIT-validated; "+skipped+" require Unity ECall runtime and were not validated/executed here");
    }catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
}
