using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.Core;

static class TestFinaleInfantry
{
    const int Mission = -1286678774;
    delegate bool Match(SpawnRecord actor, MissionActorState marker, int mission, MissionOutcome outcome, int prefab);
    static int checks;
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        checks++;
    }

    static SpawnRecord Actor(ulong id)
    {
        return new SpawnRecord {
            ObjectId = 678, Mission = new MissionActorState { Flags = 1 },
            State = new StateRecord { Id = id, Version = 56707, Flags = 35, RotationW = 1,
                BarFill = 1, Health = 40, AttackAnimationSpeed = 1, Animation = 1 }
        };
    }

    static SpawnRecord RoundTrip(SpawnRecord actor)
    {
        var bytes = Protocol.Encode(new Packet { Kind = MessageKind.Spawn, Epoch = 10, Spawn = actor }, 6);
        return Protocol.Decode(bytes, 6).Spawn;
    }

    static void Run(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            foreach (var dir in args) {
                var file = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
                if (File.Exists(file)) return Assembly.LoadFrom(file);
            }
            return null;
        };
        var asm = Assembly.LoadFrom(Path.Combine(args[0], "DnoCoop.GameAdapter.dll"));
        var flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var helper = asm.GetType("DnoCoop.GameAdapter.FinaleInfantry", true);
        var match = (Match)Delegate.CreateDelegate(typeof(Match), helper.GetMethod("Matches", flags));
        var infantry = asm.GetType("DnoCoop.GameAdapter.InfantryReplica", true);
        int jit = 0, native = 0;
        foreach (var m in new[] { helper.GetMethod("Allows", flags), infantry.GetMethod("Capture", flags),
            infantry.GetMethod("Create", flags), infantry.GetMethod("ValidateFaction", flags) })
        {
            try { RuntimeHelpers.PrepareMethod(m.MethodHandle); jit++; }
            catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; native++; }
        }
        for (ulong i = 1; i <= 1200; i++)
        {
            var actor = Actor(i);
            var marker = actor.Mission;
            actor.Mission = default(MissionActorState); // host captures the live marker before assigning the field
            Check(match(actor, marker, Mission, MissionOutcome.Won, 678), "host marker");
            actor.Mission = marker;
            var decoded = RoundTrip(actor);
            Check(decoded.State.Id == i && decoded.State.Flags == 35 && decoded.State.HideInFog == 0 &&
                match(decoded, decoded.Mission, Mission, MissionOutcome.Won, 678), "replica marker and absent fog");
        }
        var ordinary = Actor(1400);
        ordinary.State.Flags |= 4;
        ordinary.State.HideInFog = .75f;
        var normal = RoundTrip(ordinary);
        Check(normal.State.Flags == 39 && normal.State.HideInFog == .75f &&
            !match(normal, normal.Mission, Mission, MissionOutcome.Won, 678), "normal enemy with same prefab");

        var valid = Actor(1);
        Check(!match(valid, valid.Mission, 42, MissionOutcome.Won, 678), "map");
        Check(!match(valid, valid.Mission, Mission, MissionOutcome.Lost, 678), "loss");
        Check(!match(valid, valid.Mission, Mission, MissionOutcome.Running, 678), "no outcome");
        Check(!match(valid, valid.Mission, Mission, MissionOutcome.Won, 679), "configured prefab mismatch");
        valid.ObjectId = 679;
        Check(match(valid, valid.Mission, Mission, MissionOutcome.Won, 679), "uses actual configured ID");
        foreach (var change in new Action<SpawnRecord>[] {
            a => a.Citizen = true, a => a.Male = true, a => a.Kind = ReplicaEntityKind.Resident,
            a => a.Parent = 2, a => a.CrewOwner = 2, a => a.CrewCount = 1,
            a => a.Mission.Flags = 0, a => a.Mission.Flags = 3, a => a.Mission.Main = 1,
            a => a.Mission.Additional = 1, a => a.State.HideInFog = .5f, a => a.State.Flags |= 4
        })
        {
            var bad = Actor(1);
            change(bad);
            Check(!match(bad, bad.Mission, Mission, MissionOutcome.Won, 678), "invalid finale actor");
        }
        Console.WriteLine("PASS {0} finale checks, 1200 spawn round trips, ordinary fog preserved, {1} JIT, {2} Unity ECall boundaries. No native ECS execution.",checks,jit,native);
    }

    public static void Main(string[] args)
    {
        try { Run(args); }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
