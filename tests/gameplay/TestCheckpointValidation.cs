using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.GameAdapter;
using Newtonsoft.Json.Linq;

class TestCheckpointValidation
{
    static int count;
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            foreach (string directory in args) {
                string path = Path.Combine(directory, new AssemblyName(e.Name).Name + ".dll");
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        try {
            Run();
            if (args.Length >= 5) ReadOnlyCheckpoints(args[3], args[4]);
            Console.WriteLine("PASS " + count + " checkpoint crew validation cases; no save mutation; native ECS requires Unity.");
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }

    static JObject Payload()
    {
        var payload = new JObject();
        foreach (string field in new[] { "biomMapFriendly", "biomMapEnemy", "diseases", "fogMapStatic", "buildingQueue", "buildings", "units", "citizens", "farms", "treeSaveData", "berryBushSaveData", "resourcesSourcesSaveData", "corpsesSaveData", "armyTrainingSaveData", "unitQueueCommands", "workersPrioritySaveData", "navigations", "waveHolderSaveData", "ghostCitizenReferences" }) payload[field] = new JArray();
        ((JArray)payload["biomMapFriendly"]).Add(0);
        ((JArray)payload["biomMapEnemy"]).Add(0);
        ((JArray)payload["fogMapStatic"]).Add(0);
        return payload;
    }

    static void Unit(JObject payload, int id)
    {
        ((JArray)payload["units"]).Add(new JObject { { "referenceId", id }, { "parentReferenceId", 0 }, { "placeReferenceId", 0 }, { "waveReferenceId", 0 } });
    }

    static void Citizen(JObject payload, int id, bool ghost, int root)
    {
        ((JArray)payload["citizens"]).Add(new JObject { { "referenceId", id }, { "parentReferenceId", 0 }, { "workerPlaceReference", 0 },
            { "isGhostCitizen", ghost }, { "rootUnitReferecneId", root }, { "inTraining", false } });
    }

    static void Reference(JObject payload, int holder, int citizen)
    {
        ((JArray)payload["ghostCitizenReferences"]).Add(new JObject { { "HolderReferenceId", holder }, { "CitizenReferenceId", citizen }, { "OptionalIndex", 0 } });
    }

    static JObject Crew(bool ghost, int root)
    {
        var payload = Payload(); Unit(payload, 7131); Citizen(payload, 7160, ghost, root); Reference(payload, 7131, 7160); return payload;
    }

    static void Accept(JObject payload, string name)
    {
        string before = payload.ToString();
        int identities = BootstrapReferenceValidator.Validate(payload);
        if (identities != ((JArray)payload["units"]).Count + ((JArray)payload["citizens"]).Count + ((JArray)payload["buildings"]).Count) throw new Exception(name + ": original return value lost");
        if (payload.ToString() != before) throw new Exception(name + ": payload changed");
        count++;
    }

    static void Reject(JObject payload, string expected, string name)
    {
        string before = payload.ToString();
        try { BootstrapReferenceValidator.Validate(payload); }
        catch (InvalidDataException e) {
            if (!e.Message.Contains(expected)) throw new Exception(name + ": wrong error " + e.Message);
            if (payload.ToString() != before) throw new Exception(name + ": rejected payload changed");
            count++; return;
        }
        throw new Exception(name + ": accepted invalid save");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ReadOnlyCheckpoints(string healthy, string damaged)
    {
        // Reflection keeps the test runner independent of Unity's native SaveContainer type.
        var codec = new BootstrapCodec();
        MethodInfo decode = typeof(BootstrapCodec).GetMethod("Decode");
        decode.Invoke(codec, new object[] { File.ReadAllBytes(healthy) });
        count++;
        Console.WriteLine("PASS read-only complete BootstrapCodec.Decode: healthy checkpoint");
        try { decode.Invoke(codec, new object[] { File.ReadAllBytes(damaged) }); }
        catch (TargetInvocationException e) {
            var error = e.InnerException as InvalidDataException;
            if (error == null || !error.Message.Contains("holder=7131, citizen=7160")) throw;
            count++;
            Console.WriteLine("PASS read-only complete BootstrapCodec.Decode: damaged checkpoint rejected: " + error.Message);
            return;
        }
        throw new Exception("Damaged checkpoint unexpectedly passed complete Decode");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        Accept(Payload(), "no crew");
        var p = Payload(); p["ghostCitizenReferences"] = JValue.CreateNull(); Accept(p, "nullable optional references");
        Accept(Crew(true, 0), "native omitted reverse owner");
        Accept(Crew(true, 7131), "matching reverse owner");
        // Minimal projection of the 22:23 damaged relationship: 7131 -> ordinary citizen 7160.
        Reject(Crew(false, 0), "holder=7131, citizen=7160", "released citizen retained by disbanded owner");
        p = Crew(true, 7132); Unit(p, 7132); Reject(p, "conflicting reverse owner=7132", "conflicting owner");
        p = Crew(true, 0); Reference(p, 7131, 7160); Reject(p, "duplicate unit crew", "same owner duplicate slot");
        p = Crew(true, 0); Unit(p, 7132); Reference(p, 7132, 7160); Reject(p, "duplicate unit crew", "shared citizen");
        p = Payload(); Unit(p, 1); for (int i = 0; i < 7; i++) { Citizen(p, 10 + i, true, 0); Reference(p, 1, 10 + i); } Accept(p, "seven crew");
        Citizen(p, 17, true, 0); Reference(p, 1, 17); Reject(p, "exceeds replication bound 7", "eight crew");
        p = Payload(); ((JArray)p["buildings"]).Add(new JObject { { "referenceId", 1 } }); Citizen(p, 2, false, 0); ((JArray)p["citizens"])[0]["inTraining"] = true; Reference(p, 1, 2); Accept(p, "trainer citizen remains native controlled");
        p = Payload(); ((JArray)p["buildings"]).Add(new JObject { { "referenceId", 1 } }); Unit(p, 2); Reference(p, 1, 2); Accept(p, "trainer unit can acquire ghost during native load");
        p = Payload(); Unit(p, 1); Unit(p, 2); Reference(p, 1, 2); Accept(p, "saved unit has no citizen ghost flag");
        p = Payload(); Citizen(p, 2, true, 0); Accept(p, "unowned training ghost unchanged");
        p = Crew(true, 0); ((JArray)p["citizens"]).Clear(); Reject(p, "missing or wrong-kind save reference", "original missing identity check");
        p = Crew(true, 0); Reference(p, 7160, 7131); Reject(p, "missing or wrong-kind save reference", "original wrong kind check");
        p = Crew(true, 0); Unit(p, 7131); Reject(p, "duplicate save identity", "original duplicate identity check");
        p = Crew(false, 0); ((JArray)p["biomMapEnemy"]).Clear(); Reject(p, "terrain/SDF dimensions differ", "original validation runs first");
    }
}
