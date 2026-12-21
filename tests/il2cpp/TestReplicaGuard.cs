using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using DnoCoop.Il2Cpp;

static partial class TestReplicaGuard
{
    static int checks;
    static readonly string[] Blocked = {
        "Systems.DeadProcessor", "Systems.FoodConsumingSystem", "Systems.PeoplePopulationSystem",
        "Systems.ResourceSystems.ResourceProduceSystem", "Systems.HealthTrackSystem",
        "Systems.FightSystems.AttackSearchSystem", "Systems.FightSystems.DealMeleeDamageSystem",
        "Systems.FightSystems.ProjectileTrackSystem", "Systems.FightSystems.UnitCommandSystem",
        "Systems.FightSystems.AttackPointTrackSystem", "Systems.EnemyCitizenSimulationSystem",
        "Systems.FogOfWarCalculationSystem", "Systems.FogOfWarModifySystem", "Systems.ArmyTrainingSystem",
        "Systems.GameWorldLoaderSystem", "Systems.SaveLoadSystem"
    };

    static void Check(bool value, string label)
    {
        if (!value) throw new Exception(label);
        ++checks;
        Console.WriteLine("PASS " + label);
    }

    static void Reject<T>(Action action, string label) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, label); return; }
        throw new Exception("Expected rejection: " + label);
    }

    internal sealed partial class World : IReplicaLifecycleWorld
    {
        public bool IsMainThread { get; set; }
        bool boundary;
        internal Func<bool> Fenced {get;set;}
        public bool AtBoundary { get {return Fenced==null?boundary:Fenced();} set {boundary=value;} }
        public bool IsReplica { get; set; }
        public bool IsCreated { get; set; }
        public bool ManagedHookReady { get; set; }
        public bool UnmanagedHookReady { get; set; }
        public bool InputFiltered { get; set; }
        public ulong SequenceNumber { get; set; }
        public int Version { get; set; }
        public int ManagedCount { get { return Systems.Count(s => s.Managed); } }
        public int UnmanagedCount { get { return Systems.Count - ManagedCount; } }
        public readonly List<ReplicaSystem> Systems = new List<ReplicaSystem>();
        public readonly Dictionary<ulong, bool> State = new Dictionary<ulong, bool>();
        public readonly List<ulong> Writes = new List<ulong>();
        public int Jobs, Snapshots;
        public bool Omit, IgnoreWrite;
        public Action AfterWrite;
        public bool LifecycleHooksReady { get; set; }
        public bool BoundToHost { get; set; }
        public int Baselines, Starts, LoadSteps, UnloadSteps;
        public ulong Removed;
        public Action<ReplicaLifecycle> Load;
        public Action Unload, Apply;

        public void RunLoaderStep(ReplicaLifecycle callbacks)
        {
            LoadSteps++;
            Load(callbacks);
        }
        public void ApplyBaseline()
        {
            Baselines++;
            if (Apply != null) Apply();
            else BoundToHost = true;
        }
        public void RunUnloaderStep()
        {
            UnloadSteps++;
            if (Unload != null) Unload();
        }
        public bool Unloaded(ulong sequence) { return Removed == sequence; }

        public void StandardLoad(ReplicaLifecycle callbacks)
        {
            callbacks.BeforeLoadPickableResources(SequenceNumber, () => { });
            callbacks.AfterLoadNavigations(SequenceNumber, () => { });
            callbacks.AfterPrepareSystems(SequenceNumber);
            callbacks.AfterWorldLoadingFinished(SequenceNumber, () => ++Starts);
        }

        public World(ulong generation=101)
        {
            LifecycleHooksReady = true;
            Load = StandardLoad;
            SequenceNumber = generation;
            Version = 10;
            IsMainThread = AtBoundary = IsReplica = IsCreated = ManagedHookReady =
                UnmanagedHookReady = InputFiltered = true;
            Add(1, true, "DNO.Main", "Systems.CameraControllerSystem", true);
            Add(2, true, "DNO.Main", "Systems.DeadProcessor", true);
            Add(3, false, "Unity.Transforms", "Unity.Transforms.LocalToWorldSystem", true);
            Add(4, false, "DNO.Main", "Systems.ManagedComponentLifetimeSystem", true);
            Add(5, true, "DNO.Main", "Systems.FogOfWarCalculationSystem", false);
            Add(6, true, "DNO.Main", "Systems.DrawSystems.AttackRangeDrawSystem", false);
        }

        public void Add(ulong id, bool managed, string assembly, string name, bool enabled)
        {
            Systems.Add(new ReplicaSystem(SequenceNumber, id, managed, assembly, name));
            State.Add(id, enabled);
        }
        public void CompleteAllTrackedJobs() { ++Jobs; }
        public ReplicaSystem[] Snapshot()
        {
            if (Jobs == 0) throw new Exception("Inventory before fence");
            ++Snapshots;
            return (Omit ? Systems.Skip(1) : Systems).ToArray();
        }
        public bool ReadEnabled(ReplicaSystem system)
        {
            if (!IsCreated || !AtBoundary || !IsMainThread || !IsReplica || Jobs == 0 ||
                SequenceNumber != system.World || !Systems.Any(s => s.Same(system)))
                throw new Exception("Unsafe handle access");
            return State[system.Handle];
        }
        public void WriteEnabled(ReplicaSystem system, bool enabled)
        {
            ReadEnabled(system);
            Writes.Add(system.Handle);
            if (!IgnoreWrite) State[system.Handle] = enabled;
            if (AfterWrite != null) AfterWrite();
        }
    }

    static void Inventory()
    {
        var w = new World();
        var guard = new ReplicaGuard(w);
        Check(Blocked.All(n => !ReplicaGuard.InPolicy(new ReplicaSystem(1, 2, true, "DNO.Main", n))) &&
            Blocked.All(n => !ReplicaGuard.InPolicy(new ReplicaSystem(1, 2, false, "DNO.Main", n))),
            "AI, economy, damage, death, fog, training and native loader blocked for both kinds");
        Check(!ReplicaGuard.InPolicy(new ReplicaSystem(1, 2, false, "DNO.Main", "Systems.CameraControllerSystem")) &&
            !ReplicaGuard.InPolicy(new ReplicaSystem(1, 2, true, "Other", "Systems.CameraControllerSystem")) &&
            !ReplicaGuard.InPolicy(new ReplicaSystem(1, 2, true, "DNO.Main", "Systems.CameraControllerSystem.Other")) &&
            !ReplicaGuard.InPolicy(default(ReplicaSystem)), "no name prefix, implementation or assembly substitutes");
        Check(!guard.AllowUpdate(w.Systems[0]), "closed before arm");
        guard.Arm();
        Check(guard.Armed && guard.DisabledCount == 3 && w.Writes.Count == 2 &&
            !w.State[2] && !w.State[4] && !w.State[5] && !w.State[6], "managed and unmanaged stopped, original disabled bits respected");
        w.AtBoundary = false;
        Check(guard.AllowUpdate(w.Systems[0]) && guard.AllowUpdate(w.Systems[2]) &&
            !guard.AllowUpdate(w.Systems[1]) && !guard.AllowUpdate(w.Systems[3]) &&
            !guard.AllowUpdate(w.Systems[4]), "per-update permit only known local systems");
        Check(!guard.AllowUpdate(new ReplicaSystem(101, 88, true, "DNO.Main", "Systems.CameraControllerSystem")) &&
            !guard.AllowUpdate(new ReplicaSystem(101, 1, true, "DNO.Main", "Systems.GameCursorSystem")),
            "unregistered handle and forged runtime identity refused");
        bool foreign = true;
        var thread = new Thread(() => { foreign = guard.AllowUpdate(w.Systems[0]); });
        thread.Start();
        thread.Join();
        Check(!foreign, "off-thread update refused even if adapter reports main thread");
        w.InputFiltered = false;
        Check(!guard.AllowUpdate(w.Systems[0]), "filter loss closes gate during update");
        w.InputFiltered = true;
        w.State[4] = w.State[5] = true;
        Check(!guard.AllowUpdate(w.Systems[3]) && !guard.AllowUpdate(w.Systems[4]), "late re-enable cannot run");
        w.AtBoundary = true;
        guard.Enforce();
        Check(w.Snapshots == 1 && w.Jobs == 2 && !w.State[4] && !w.State[5], "stable inventory, enabled bits still checked");
        w.Systems.RemoveAt(1);
        w.State.Remove(2);
        w.Add(65538, true, "DNO.Main", "Systems.DeadProcessor", false);
        w.Add(7, false, "Unknown", "New.System", true);
        w.Version++;
        Check(!guard.AllowUpdate(w.Systems[0]), "changed inventory blocks even local updates until reverified");
        guard.Enforce();
        Check(w.Snapshots == 2 && guard.DisabledCount == 4 && !w.State[7], "new unmanaged system blocked after refresh");
        guard.Restore();
        Check(!guard.Armed && !guard.AllowUpdate(w.Systems[0]) && w.State[4] && !w.State[5] &&
            !w.State[65538] && w.State[7] && !w.State[6] && !w.State.ContainsKey(2),
            "restore only live generations with their own original bit");
        int writes = w.Writes.Count;
        guard.Restore();
        Check(w.Writes.Count == writes, "repeat restore does nothing");
    }

    static void Failures()
    {
        foreach (var setup in new Action<World>[] {
            x => x.IsMainThread = false, x => x.AtBoundary = false, x => x.IsReplica = false,
            x => x.IsCreated = false, x => x.ManagedHookReady = false, x => x.UnmanagedHookReady = false,
            x => x.InputFiltered = false, x => x.Omit = true, x => x.Systems.Add(x.Systems[0])
        })
        {
            var world = new World();
            setup(world);
            var replica = new ReplicaGuard(world);
            Reject<InvalidOperationException>(replica.Arm, "unsafe or incomplete inventory rejected");
            Check(world.Writes.Count == 0 && !replica.Armed, "no native writes on admission failure");
        }
        var w = new World();
        var guard = new ReplicaGuard(w);
        w.AfterWrite = () => { if (w.Writes.Count == 2) throw new IOException("after write"); };
        Reject<IOException>(guard.Arm, "partial mutation aborted");
        Check(!guard.Armed && guard.Faulted && w.State[2] && w.State[4] && w.Writes.Count == 4 &&
            w.Writes[1] == w.Writes[2] && w.Writes[0] == w.Writes[3], "attempted writes rolled back in reverse");
        w = new World { IgnoreWrite = true };
        guard = new ReplicaGuard(w);
        Reject<InvalidOperationException>(guard.Arm, "readback verifies even a non-throwing setter");
        w = new World();
        guard = new ReplicaGuard(w);
        w.AfterWrite = () => ++w.Version;
        Reject<AggregateException>(guard.Arm, "mid-write version change explicitly reports incomplete rollback");
        Check(w.Writes.Count == 1 && guard.Faulted && !guard.AllowUpdate(w.Systems[0]), "never write through stale version");
        w.AfterWrite = null;
        guard.Restore();
        Check(w.State[2] && w.State[4], "fresh-inventory cleanup can retry interrupted rollback");
        w = new World();
        guard = new ReplicaGuard(w);
        guard.Arm();
        w.SequenceNumber++;
        Reject<InvalidOperationException>(guard.Enforce, "different world cannot inherit a previous guard");
        Reject<InvalidOperationException>(guard.Restore, "different world cannot receive stale enabled bits");
        Check(w.Writes.Count == 2 && !guard.Armed, "no writes on world replacement");
        w = new World();
        guard = new ReplicaGuard(w);
        guard.Arm();
        w.Add(8, true, "Unknown", "Unregistered", true);
        Reject<InvalidOperationException>(guard.Enforce, "unversioned inventory mismatch rejected");
        w = new World();
        guard = new ReplicaGuard(w);
        guard.Arm();
        w.Version++;
        w.Systems[1] = new ReplicaSystem(w.SequenceNumber, 2, false, "Other", "Replacement");
        Reject<InvalidOperationException>(guard.Enforce, "same handle cannot silently change type or kind");
        w = new World();
        guard = new ReplicaGuard(w);
        guard.Arm();
        w.AfterWrite = () => { if (w.Writes.Count == 4) throw new IOException("restore"); };
        Reject<IOException>(guard.Restore, "restore failure rolls back teardown");
        Check(!w.State[2] && !w.State[4] && guard.Faulted, "no partial reactivation");
        guard.Restore();
        Check(w.State[2] && w.State[4], "retry restore succeeds");
        w = new World();
        guard = new ReplicaGuard(w);
        guard.Arm();
        w.IsCreated = false;
        guard.Restore();
        Check(w.Writes.Count == 2, "destroyed world not touched");
    }

    static void Lifecycle()
    {
        var w = new World();
        w.Add(7, true, "DNO.Main", "Systems.GameWorldLoaderSystem", true);
        w.Add(8, true, "DNO.Main", "Systems.GameWorldUnloaderSystem", true);
        var life = new ReplicaLifecycle(w);
        var sequence = w.SequenceNumber;
        var events = new List<string>();
        life.BeginLoad();
        life.BeforeInitialization();
        life.BeforeSimulation();
        Check(!w.Systems.Any(life.AllowUpdate) && w.Writes.Count == 0, "preregistered load gate closed without disabling the loader early");
        w.Load = c =>
        {
            c.BeforeLoadPickableResources(sequence, () => events.Add("pickables"));
            c.AfterLoadNavigations(sequence, () => events.Add("mapping"));
            c.AfterPrepareSystems(sequence);
            Check(!w.State[2] && !w.State[4] && !w.State[7] && !w.State[8] &&
                !w.Systems.Any(c.AllowUpdate), "PrepareSystems callback immediately freezes the world, including loaders");
        };
        life.LoadStep();
        w.State[4] = true;
        life.BeforeInitialization();
        life.BeforeSimulation();
        Check(!w.State[4] && !life.FrozenAndBound && w.Baselines == 0, "no host binding until loading finished");
        w.Load = c => c.AfterWorldLoadingFinished(sequence, () =>
        {
            Check(w.BoundToHost && !w.Systems.Any(c.AllowUpdate) && !w.State[2], "original start runs fenced after baseline");
            events.Add("start");
            w.State[4] = true;
        });
        w.Apply = () =>
        {
            events.Add("baseline");
            w.BoundToHost = w.State[2] = true;
        };
        life.LoadStep();
        life.LoadStep();
        life.BeforeInitialization();
        Check(w.LoadSteps == 2 && w.Baselines == 0 && events.Count == 2, "initialization cannot consume start or reenter finished loader");
        life.BeforeSimulation();
        life.BeforeSimulation();
        Check(w.Baselines == 1 && string.Join(",", events) == "pickables,mapping,baseline,start" &&
            !w.State[4] && life.FrozenAndBound, "exactly one baseline and one start before simulation");
        Check(life.AllowUpdate(w.Systems[0]) && !life.AllowUpdate(w.Systems[1]) &&
            !life.AllowUpdate(w.Systems[6]) && !life.AllowUpdate(w.Systems[7]), "no ordinary dispatch exemption for lifecycle systems");
        w.Add(9, false, "Unknown", "New.System", true);
        w.Version++;
        Check(!life.FrozenAndBound && !life.AllowUpdate(w.Systems[0]), "stale inventory cannot confirm world transfer");
        life.BeforeInitialization();
        Check(life.FrozenAndBound && !w.State[9], "new handle quarantined before confirming transfer");
        var signal = new Thread(life.BeginUnload);
        signal.Start();
        signal.Join();
        Check(!life.FrozenAndBound && !w.Systems.Any(life.AllowUpdate), "disconnect immediately closes both kinds of dispatch");
        w.Removed = sequence + 1;
        Check(!life.UnloadStep() && !w.State[2] && !w.State[4] && !w.State[8], "another world's unload cannot reactivate systems");
        w.Unload = () =>
        {
            Check(!w.State[2] && !w.State[8] && !w.Systems.Any(life.AllowUpdate), "dedicated unload remains fenced");
            w.Removed = sequence;
        };
        bool unsafeUpdate = false;
        w.AfterWrite = () => unsafeUpdate |= w.Systems.Any(life.AllowUpdate);
        Check(life.UnloadStep() && !unsafeUpdate && w.State[2] && w.State[4] && w.State[8] &&
            !w.State[5] && !w.Systems.Any(life.AllowUpdate), "restore only after detachment, never dispatch during restoration");
        Check(life.UnloadStep() && w.UnloadSteps == 2, "completed unload is idempotent");
        Reject<InvalidOperationException>(life.BeginLoad, "a closed load cannot be reused");
    }

    static void PartyLoad()
    {
        var w=new World();
        var life=new ReplicaLifecycle(w);
        life.BeginPartyLoad();
        life.LoadStep();
        life.BeforeSimulation();
        life.BeforeSimulation();
        Check(w.Baselines==1 && w.Starts==0 && life.FrozenAndBound && !w.Systems.Any(life.AllowUpdate),
            "party binds once without spending start on local load");
        life.PermitPartyStart();
        life.BeforeInitialization();
        Check(w.Starts==0 && !life.PartyStarted,"no start on packet acceptance or initialization");
        life.BeforeSimulation();
        life.BeforeSimulation();
        Check(w.Starts==1 && life.PartyStarted && !w.Systems.Any(life.AllowUpdate),
            "start once before Ready without releasing dispatch");
        life.ReleaseParty();
        Check(life.AllowUpdate(w.Systems[0]) && !life.AllowUpdate(w.Systems[1]),"clock only releases presentation");
        w=new World();
        life=new ReplicaLifecycle(w);
        life.BeginPartyLoad();
        life.LoadStep();
        life.BeforeSimulation();
        life.PermitPartyStart();
        life.BeginUnload();
        Reject<InvalidOperationException>(life.BeforeSimulation,"disconnect cancels accepted start");
        Check(w.Starts==0 && !w.Systems.Any(life.AllowUpdate),"cancelled start stays sealed");
        w=new World();
        life=new ReplicaLifecycle(w);
        life.BeginPartyLoad();
        life.LoadStep();
        life.BeforeSimulation();
        Reject<InvalidOperationException>(life.ReleaseParty,"no release without start");
    }

    static void LifecycleFailures()
    {
        foreach(var fault in new[]{"early","missing","twice","wrong-source","cancel","unbound"})
        {
            int calls=0;
            var adapter=new World();
            var gate=new ReplicaLifecycle(adapter);
            gate.BeginPartyLoad();
            if(fault!="unbound")gate.BindMapping(p=>{calls++;if(fault=="cancel")gate.BeginUnload();});
            adapter.Load=c=>{
                if(fault!="early")c.BeforeLoadPickableResources(101,()=>{});
                c.AfterLoadNavigations(fault=="wrong-source"?102UL:101UL,
                    fault=="missing"?IntPtr.Zero:(IntPtr)700,()=>{});
                if(fault=="twice")c.AfterLoadNavigations(101,(IntPtr)700,()=>{});
            };
            Reject<InvalidOperationException>(gate.LoadStep,"navigation mapping rejected "+fault);
            Check(calls==(fault=="twice" || fault=="cancel"?1:0) &&
                !adapter.Systems.Any(gate.AllowUpdate),"mapping callback bounds "+fault);
        }
        foreach (var action in new Action<ReplicaLifecycle>[] {
            c => c.AfterPrepareSystems(102), c => c.AfterLoadNavigations(101, () => { }),
            c => { c.AfterPrepareSystems(101); c.AfterPrepareSystems(101); },
            c => c.BeforeLoadPickableResources(101, () => c.AfterPrepareSystems(101)),
            c => c.BeforeSimulation(), c => c.BeginUnload(),
            c => { try { c.AfterPrepareSystems(102); } catch (InvalidOperationException) { } }
        })
        {
            var x = new World { Load = action };
            var failed = new ReplicaLifecycle(x);
            failed.BeginLoad();
            Reject<InvalidOperationException>(failed.LoadStep, "stale, duplicated, nested or cancelled loader callback refused");
            Check(!x.Systems.Any(failed.AllowUpdate) && !failed.UnloadStep(), "loader fault leaves dispatch closed");
        }
        var w = new World { LifecycleHooksReady = false };
        var life = new ReplicaLifecycle(w);
        Reject<InvalidOperationException>(life.BeginLoad, "missing lifecycle callbacks block admission");
        w = new World();
        life = new ReplicaLifecycle(w);
        life.BeginLoad();
        w.AtBoundary = false;
        Reject<InvalidOperationException>(life.LoadStep, "timer or non-root update cannot advance native loader");
        Check(w.LoadSteps == 0 && w.Writes.Count == 0, "no loading outside root fence");
        w = new World();
        life = new ReplicaLifecycle(w);
        life.BeginLoad();
        life.LoadStep();
        w.Apply = () => { w.BoundToHost = true; life.BeginUnload(); };
        Reject<InvalidOperationException>(life.BeforeSimulation, "disconnect during baseline stops the pending start");
        Check(w.Starts == 0 && !life.FrozenAndBound && !life.UnloadStep(), "aborted transfer remains sealed");
        w = new World();
        life = new ReplicaLifecycle(w);
        life.BeginLoad();
        life.LoadStep();
        w.Apply = () => { };
        Reject<InvalidOperationException>(life.BeforeSimulation, "baseline without positive binding cannot start");
        Check(w.Starts == 0 && !w.Systems.Any(life.AllowUpdate), "failed binding never spends deferred start");
        w.Removed = w.SequenceNumber;
        w.IsCreated = false;
        Check(life.UnloadStep() && w.Writes.Count == 2, "destroyed replica never receives restoration writes");
        w = new World();
        life = new ReplicaLifecycle(w);
        life.BeginLoad();
        life.LoadStep();
        life.BeforeSimulation();
        w.BoundToHost = false;
        Check(!life.AllowUpdate(w.Systems[0]), "lost binding immediately blocks local updates");
        Reject<InvalidOperationException>(life.BeforeInitialization, "boundary rejects lost binding");
        w.Unload = () => { w.Removed = w.SequenceNumber++; };
        Reject<InvalidOperationException>(() => life.UnloadStep(), "unload cannot restore bits into a replacement world");
        Check(w.Writes.Count == 2 && !w.Systems.Any(life.AllowUpdate), "replacement world untouched");
        w = new World();
        life = new ReplicaLifecycle(w);
        life.BeginLoad();
        life.LoadStep();
        life.BeginUnload();
        w.Unload = () => w.Removed = w.SequenceNumber;
        w.AfterWrite = () => { if (w.Writes.Count == 3) throw new IOException("restore"); };
        Reject<IOException>(() => life.UnloadStep(), "failed teardown cannot authorize hook removal");
        Check(!w.State[2] && !w.State[4] && !w.Systems.Any(life.AllowUpdate) &&
            life.UnloadStep() && w.UnloadSteps == 1 && w.Starts == 0, "teardown retries restoration without relaunching unload or start");
    }

    // A candidate list from the 1.0.223_r metadata. It cannot establish
    // which systems are actually present or what runs in a live World.
    static void Audit(string[] args)
    {
        var bases = new Dictionary<string, string>();
        var entries = new SortedDictionary<string, string>();
        foreach (string line in File.ReadLines(args[0]))
        {
            var fields = line.Split('\t');
            int separator = fields[0].IndexOf(':');
            if (separator <= 0 || fields.Length < 2) continue;
            string full = fields[0].Substring(separator + 1);
            if (!full.StartsWith("Systems.", StringComparison.Ordinal) && !full.StartsWith("Unity.", StringComparison.Ordinal))
                continue;
            bases[full] = fields[1];
            entries[fields[0]] = fields[1];
        }
        var unmanaged = new HashSet<string>();
        const string loader = "DNO.Main\tSystems.GameWorldLoaderSystem\tmethod\t";
        var callbacks = new HashSet<string>(StringComparer.Ordinal) {
            loader + "LoadPickableResources\t1\tSystem.Void\tUnity.Entities.EntityCommandBuffer& buffer",
            loader + "LoadNavigations\t1\tSystem.Void\tUnity.Collections.NativeParallelHashMap`2<System.Int32,Unity.Entities.Entity> mapping",
            loader + "PrepareSystems\t0\tSystem.Void",
            loader + "WorldLoadingFinished\t0\tSystem.Void",
            "DNO.Main\tSystems.GameWorldUnloaderSystem\tmethod\tCompleteUnloading\t0\tSystem.Void",
            "DNO.Main\tSystems.GameStateSystems.UIInputHandler\tmethod\tOnUpdateSimulation\t0\tSystem.Void",
            "Unity.Entities\tUnity.Entities.ComponentSystemGroup\tmethod\tOnUpdate\t0\tSystem.Void",
            "Unity.Entities\tUnity.Entities.EntityManager\tmethod\tCompleteAllTrackedJobs\t0\tSystem.Void"
        };
        foreach (string line in File.ReadLines(args[1]))
        {
            if (callbacks.Count != 0) callbacks.Remove(line.TrimEnd());
            if (!line.Contains("\tmethod\tOnUpdate\t1\tSystem.Void\tUnity.Entities.SystemState& ")) continue;
            var fields = line.Split('\t');
            unmanaged.Add(fields[0] + ":" + fields[1]);
        }
        int matched = 0, total = 0;
        var denied = new HashSet<string>();
        using (var file = new StreamWriter(args[2]))
        {
            file.WriteLine("Type\tBase\tKind\tPolicy");
            foreach (var row in entries)
            {
                string type = row.Value;
                for (int i = 0; i < 20 && type != "Unity.Entities.ComponentSystemBase"; ++i)
                {
                    if (!bases.TryGetValue(type, out type)) break;
                }
                bool managed = type == "Unity.Entities.ComponentSystemBase";
                if (!managed && (!unmanaged.Contains(row.Key) || row.Value != "System.ValueType")) continue;
                string[] identity = row.Key.Split(':');
                bool permitted = ReplicaGuard.InPolicy(new ReplicaSystem(1, 1, managed, identity[0], identity[1]));
                if (permitted) matched++;
                else denied.Add(row.Key);
                total++;
                file.WriteLine(row.Key + "\t" + row.Value + "\t" + (managed ? "managed" : "unmanaged") +
                    "\t" + (permitted ? "local" : "deny"));
            }
        }
        int expected = 0;
        foreach (string kind in new[] { "Managed", "Unmanaged" })
            expected += ((HashSet<string>)typeof(ReplicaGuard).GetField(kind,
                BindingFlags.NonPublic | BindingFlags.Static).GetValue(null)).Count;
        Check(matched == expected, matched + "/" + expected + " policy entries resolve with expected assembly and kind");
        Check(Blocked.All(k => denied.Contains("DNO.Main:" + k)), "all critical denied systems resolved in current inventory");
        Check(callbacks.Count == 0, "eight lifecycle signatures present (static metadata only)");
        Check(denied.Contains("DNO.Main:Systems.GameWorldUnloaderSystem") &&
            denied.Contains("DNO.Main:Systems.SceneLoadingSystem") && denied.Contains("DNO.Main:Systems.ProfileSystem"),
            "lifecycle does not grant regular dispatch to unload, scene load or profile writes");
        Console.WriteLine("Static candidates " + total + ", local " + matched + ", other " + denied.Count);
    }

    static void Main(string[] args)
    {
        Console.WriteLine("Runtime " + Environment.Version);
        Inventory();
        Failures();
        Lifecycle();
        PartyLoad();
        LifecycleFailures();
        if (args.Length != 0) Audit(args);
        Console.WriteLine("Checks passed " + checks);
    }
}
