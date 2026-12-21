using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.Core;
using DnoCoop.GameAdapter;
class TestConstructionCleanup {
    static int count;
    static void Check(bool value,string message){if(!value)throw new Exception(message);count++;}
    static void Main(string[] args){
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{foreach(string dir in args){string path=Path.Combine(dir,new AssemblyName(e.Name).Name+".dll");if(File.Exists(path))return Assembly.LoadFrom(path);}return null;};
        try{Run();Console.WriteLine("PASS "+count+" construction result gating assertions; native ECS cleanup requires Unity");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(){
        Check(!SceneWorld.NeedsConstructionCleanup(null),"No result must not clean");
        foreach(ResultCode code in Enum.GetValues(typeof(ResultCode))){
            Check(!SceneWorld.NeedsConstructionCleanup(new CommandResult{Code=code,Applied=0}),"No placed building must not clean: "+code);
            Check(!SceneWorld.NeedsConstructionCleanup(new CommandResult{Code=code,Applied=-1}),"Invalid count must not clean: "+code);
            Check(SceneWorld.NeedsConstructionCleanup(new CommandResult{Code=code,Applied=1})==(code==ResultCode.Committed||code==ResultCode.Partial),"Only committed/partial placement cleans: "+code);
        }
        Check(SceneWorld.NeedsConstructionCleanup(new CommandResult{Code=ResultCode.Partial,Applied=5}),"Mixed wall batch still cleans committed sections");
    }
}
