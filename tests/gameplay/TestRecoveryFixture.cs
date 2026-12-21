using System;
using System.Linq;
using DnoCoop.GameAdapter;

class TestRecoveryFixture
{
    static int checks;
    static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
    static void Main() { try { Run(); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run()
    {
        var world = new World(); CrewReferences.Invalid = true;
        try { new NetworkWorld(world, o => { }, s => { }); throw new Exception("invalid crew accepted"); }
        catch (InvalidOperationException e) { Check(Object.ReferenceEquals(e, CrewReferences.Failure), "crew exception replaced"); }
        Check(CrewReferences.Calls == 1 && Owned.Attempts == 0 && EntityQuery.Created == 0 && WavePresentationWorld.Count == 0, "preflight must precede resources");
        CrewReferences.Invalid = false; Owned.ThrowAt = 7; Owned.ThrowDisposeAt = 5;
        try { new NetworkWorld(world, o => { if (!(o is int)) throw new Exception("audit failure"); }, s => { }); throw new Exception("injected failure accepted"); }
        catch (InvalidOperationException e) { Check(Object.ReferenceEquals(e, Owned.Failure), "construction exception replaced"); }
        Check(Owned.Disposed.SequenceEqual(new[] { 6, 5, 4, 3, 2, 1 }), "rollback order or continuation after cleanup failure");
        Check(WavePresentationWorld.Count == 0 && EntityQuery.Created == EntityQuery.Disposed, "failed constructor leaked registration/query");
        Check(!WorkerPriorityUi.Enabled && !SandboxUi.Enabled && !NetworkWorld.Active, "UI/activity survived failed constructor");
        Check(world.Disposed == 0, "game-owned World disposed");
        Owned.Attempts = 0; Owned.ThrowAt = 0; Owned.ThrowDisposeAt = 0; Owned.Disposed.Clear();
        int repaired = 0; var successful = new NetworkWorld(world, o => { repaired = (int)o; }, s => { });
        Check(repaired == 7 && CrewReferences.Calls == 3 && NetworkWorld.Active, "successful retry lost original repair/audit");
        Check(WavePresentationWorld.Count == 1 && Owned.Attempts == 22 && WorkerPriorityUi.Enabled && SandboxUi.Enabled, "retry incomplete");
        int queries = EntityQuery.Created;
        try { new WavePresentationWorld(world, null); throw new Exception("duplicate accepted"); } catch (ArgumentException) { checks++; }
        Check(EntityQuery.Created == queries && WavePresentationWorld.Count == 1, "duplicate failed after allocation or removed healthy registration");
        successful.Dispose();
        Check(Owned.Disposed.Count == 22 && EntityQuery.Created == EntityQuery.Disposed && WavePresentationWorld.Count == 0, "normal disposal changed");
        Check(world.Disposed == 0 && !NetworkWorld.Active, "normal owner boundary changed");
        var scope = new ConstructionRollback(); int reset = 0;
        scope.TrackReset("once", delegate { reset++; }); scope.Rollback(null); scope.Rollback(null);
        Check(reset == 1, "rollback is not idempotent");
        Console.WriteLine("PASS " + checks + " production-transform managed recovery assertions; preflight, partial failure, cleanup/audit failures, retry and normal disposal.");
    }
}
