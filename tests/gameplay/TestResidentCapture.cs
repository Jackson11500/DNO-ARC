using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.Core;

static class TestResidentCapture
{
    delegate SpawnRecord Take(ref SpawnRecord slot);
    delegate bool Compare(SpawnRecord candidate, SpawnRecord known, ref SpawnRecord slot);
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }

    static void Fill(SpawnRecord s, int i)
    {
        s.Kind = ReplicaEntityKind.Resident;
        s.Citizen = true;
        s.Male = false;
        s.ObjectId = 48;
        s.Parent = 9;
        s.State = new StateRecord { Id = 2, Version = (ulong)i + 1, X = i, Health = 10, RotationW = 1 };
        s.ViewId = 8;
        s.ViewLayer = (byte)(i / 256);
        s.ResidentFlags = 0;
        s.CrewOwner = 0;
    }

    static void Run(string[] args)
    {
        const BindingFlags instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        Check(typeof(SpawnRecord).GetFields(instance).Select(f => f.Name).OrderBy(s => s).SequenceEqual(
            new[] { "Citizen", "CrewCount", "CrewOwner", "Indicator", "Kind", "Male", "Mission", "ObjectId",
                "Parent", "ResidentFlags", "State", "ViewId", "ViewLayer" }.OrderBy(s => s)),
            "SpawnRecord fields changed, review initialization and reset coverage");
        AppDomain.CurrentDomain.AssemblyResolve += (s,e) => {
            foreach (string dir in args) {
                var path = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        var asm = Assembly.LoadFrom(Path.Combine(args[0], "DnoCoop.GameAdapter.dll"));
        var helper = asm.GetType("DnoCoop.GameAdapter.ResidentScratch", true);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var take = (Take)Delegate.CreateDelegate(typeof(Take), helper.GetMethod("Take", flags));
        var compare = (Compare)Delegate.CreateDelegate(typeof(Compare), helper.GetMethod("Compare", flags));
        var reader = asm.GetType("DnoCoop.GameAdapter.ResidentReplica", true)
            .GetMethod("CaptureMetadataCandidate", BindingFlags.NonPublic | BindingFlags.Instance);
        var move = asm.GetType("DnoCoop.GameAdapter.NetworkWorld", true)
            .GetNestedTypes(BindingFlags.NonPublic).Single(t => t.Name.StartsWith("<CaptureSlice>"))
            .GetMethod("MoveNext", BindingFlags.NonPublic | BindingFlags.Instance);
        int jit = 0, native = 0;
        foreach (var m in new[] { reader, move })
        {
            try { RuntimeHelpers.PrepareMethod(m.MethodHandle); jit++; }
            catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; native++; }
        }
        SpawnRecord slot = null, known = null, other = null;
        var queued = new List<Packet>();
        var expected = new List<byte[]>();
        var owned = new HashSet<SpawnRecord>();
        for (int i = 0; i < 4096; ++i)
        {
            var previous = slot;
            var candidate = take(ref slot);
            Check(slot == null && candidate != known && (previous == null || previous == candidate), "ownership");
            owned.Add(candidate);
            Fill(candidate, i);
            if (known != null && compare(candidate, known, ref slot))
            {
                Check(slot == candidate && i % 256 != 0, "only matching metadata returned");
                continue;
            }
            Check(slot == null && i % 256 == 0, "miss or change retains an independent snapshot");
            known = candidate;
            queued.Add(new Packet { Kind = MessageKind.Resident, Epoch = 4, Spawn = candidate });
            var fresh = new SpawnRecord(); Fill(fresh, i);
            expected.Add(Protocol.Encode(new Packet { Kind = MessageKind.Resident, Epoch = 4, Spawn = fresh }));
        }
        Check(owned.Count == 17 && queued.Count == 16, "bounded reuse in synthetic stream");
        for (int i = 0; i < queued.Count; ++i)
            Check(Protocol.Encode(queued[i]).SequenceEqual(expected[i]), "snapshot changed after publication");
        Check(take(ref other) != slot && other == null, "separate enumerators");
        Check(compare(known, known, ref other) && other == null, "known snapshot cannot become spare");
        slot.CrewCount = 6; slot.Mission.Flags = 2; slot.Indicator.Present = 1;
        var reset = take(ref slot);
        Check(reset.CrewCount == 0 && reset.Mission.Same(default(MissionActorState)) &&
            reset.Indicator.Same(default(IndicatorState)), "unused fields retain constructor defaults");
        Console.WriteLine("PASS resident metadata: 4096 synthetic captures, 17 distinct candidates, 16 immutable packets, independent slots, JIT={0}, Unity ECall={1}", jit, native);
    }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
}
