// Optional, read-only comparison on local world.json.replica.json files.
// No inputs are automatically discovered and no actor data is printed.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Diagnostics;
using System.Security.Cryptography;
using DnoCoop.GameAdapter;
using Newtonsoft.Json;

class MeasureCheckpoint
{
    static Func<long> allocated;
    static void Measure(string name, Action action)
    {
        action();
        long low = long.MaxValue;
        double ms = Double.MaxValue;
        for (int i=0; i<2; ++i) {
            var sw = Stopwatch.StartNew();
            long start = allocated();
            action();
            long bytes = allocated() - start;
            sw.Stop();
            low = Math.Min(low,bytes);
            ms = Math.Min(ms,sw.Elapsed.TotalMilliseconds);
        }
        Console.WriteLine("{0} allocatedBytes={1} bestMs={2:F2}",name,low,ms);
    }
    static void Run(string path)
    {
        var asm=typeof(ReplicaWireValidator).Assembly;
        var flags=BindingFlags.NonPublic|BindingFlags.Static;
        var check=(Action<byte[],string>)Delegate.CreateDelegate(typeof(Action<byte[],string>),
            asm.GetType("DnoCoop.GameAdapter.CheckpointFog",true).GetMethod("ValidateCommit",flags));
        var encode=(Func<object,byte[]>)Delegate.CreateDelegate(typeof(Func<object,byte[]>),
            asm.GetType("DnoCoop.GameAdapter.CheckpointEncoding",true).GetMethod("Replica",flags));
        byte[] bytes=File.ReadAllBytes(path);
        string hash;
        using(var sha=SHA256.Create())
            using(var stream=File.OpenRead(Path.Combine(Path.GetDirectoryName(path),"world.json")))
                hash=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
        check(bytes,hash);
        var baseline=JsonConvert.DeserializeObject<ReplicaBaseline>(new UTF8Encoding(false,true).GetString(bytes));
        byte[] old=null, current=null;
        Console.WriteLine("cellsPerLayer={0} inputBytes={1}",baseline.Explored.Length,bytes.Length);
        Measure("previous-encode",()=>old=Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(baseline)));
        Measure("current-encode",()=>current=encode(baseline));
        if(!old.SequenceEqual(current)) throw new Exception("different encoding on same runtime");
        Console.WriteLine("sameEncoding=True matchesOriginalFile={0}",current.SequenceEqual(bytes));
        Measure("previous-validation",()=>ReplicaWireValidator.Parse(bytes,hash));
        Measure("current-validation",()=>check(bytes,hash));
        if(!File.ReadAllBytes(path).SequenceEqual(bytes)) throw new Exception("input changed");
    }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s,e) => {
            foreach (var dir in args.Take(2)) {
                string p=Path.Combine(dir,new AssemblyName(e.Name).Name+".dll");
                if(File.Exists(p))return Assembly.LoadFrom(p);
            }
            return null;
        };
        try {
            if(args.Length<3)throw new ArgumentException("modDir referencesDir replicaFiles...");
            allocated=(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Type.EmptyTypes));
            foreach(var path in args.Skip(2)) Run(path);
            Console.WriteLine("PASS read-only managed comparison. No native ECS, storage writes or game launch.");
        } catch(Exception ex) { Console.WriteLine(ex); Environment.ExitCode=1; }
    }
}
