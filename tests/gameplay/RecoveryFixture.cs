using System;
using System.Collections.Generic;

// A managed stand-in transformed by the exact production Recovery.exe. It can
// exercise constructor exceptions/retry without starting Unity or the game.
namespace DnoCoop.GameAdapter
{
    public class World : IDisposable
    {
        public int Disposed;
        public EntityManager EntityManager { get { return new EntityManager(); } }
        public void Dispose() { Disposed++; }
    }
    public struct EntityManager { public EntityQuery CreateEntityQuery() { return new EntityQuery(true); } }
    public struct EntityQuery : IDisposable
    {
        public static int Created, Disposed;
        public EntityQuery(bool value) { Created++; }
        public void Dispose() { Disposed++; }
    }
    public class Owned : IDisposable
    {
        public static int Attempts, ThrowAt, ThrowDisposeAt;
        public static readonly Exception Failure = new InvalidOperationException("original construction failure");
        public static readonly List<int> Disposed = new List<int>();
        readonly int id;
        public Owned() { id = ++Attempts; if (id == ThrowAt) throw Failure; }
        public void Dispose() { Disposed.Add(id); if (id == ThrowDisposeAt) throw new InvalidOperationException("cleanup failure"); }
    }
    public static class CrewReferences
    {
        public static bool Invalid; public static int Calls;
        public static readonly Exception Failure = new InvalidOperationException("Loaded crew has missing or duplicate ownership");
        public static int RestoreLoadedOwners(EntityManager manager) { Calls++; if (Invalid) throw Failure; return 7; }
    }
    public static class WorkerPriorityUi { public static bool Enabled; public static void Enable() { Enabled = true; } public static void Reset() { Enabled = false; } }
    public static class SandboxUi { public static bool Enabled; public static void Enable() { Enabled = true; } public static void Reset() { Enabled = false; } }
    public sealed class WavePresentationWorld : IDisposable
    {
        static readonly Dictionary<World, WavePresentationWorld> instances = new Dictionary<World, WavePresentationWorld>();
        readonly World world; readonly EntityQuery holders;
        public static int Count { get { return instances.Count; } }
        public WavePresentationWorld(World world, Action<object> audit) { this.world = world; holders = world.EntityManager.CreateEntityQuery(); instances.Add(world, this); }
        public void Dispose() { instances.Remove(world); holders.Dispose(); }
    }
    public sealed class NetworkWorld : IDisposable
    {
        static bool active; public static bool Active { get { return active; } }
        readonly World world; readonly EntityManager manager;
        readonly Owned r01, r02, r03, r04, r05, r06, r07, r08, r09, r10, r11, r12, r13, r14, r15, r16, r17, r18, r19, r20, r21, r22;
        readonly WavePresentationWorld wavePresentation;
        readonly EntityQuery cameraQuery, selectionQuery;
        public NetworkWorld(World world, Action<object> audit, Action<string> notify)
        {
            this.world = world; manager = world.EntityManager;
            r01 = new Owned(); r02 = new Owned(); r03 = new Owned(); r04 = new Owned();
            wavePresentation = new WavePresentationWorld(world, audit); active = true;
            audit(CrewReferences.RestoreLoadedOwners(manager));
            r05 = new Owned(); r06 = new Owned(); WorkerPriorityUi.Enable(); SandboxUi.Enable();
            r07 = new Owned(); r08 = new Owned(); r09 = new Owned(); r10 = new Owned(); r11 = new Owned(); r12 = new Owned();
            r13 = new Owned(); r14 = new Owned(); r15 = new Owned(); r16 = new Owned(); r17 = new Owned(); r18 = new Owned();
            r19 = new Owned(); r20 = new Owned(); r21 = new Owned(); r22 = new Owned();
            cameraQuery = manager.CreateEntityQuery(); selectionQuery = manager.CreateEntityQuery();
        }
        public void Dispose()
        {
            r01.Dispose(); r02.Dispose(); r03.Dispose(); r04.Dispose(); r05.Dispose(); r06.Dispose(); r07.Dispose(); r08.Dispose();
            r09.Dispose(); r10.Dispose(); r11.Dispose(); r12.Dispose(); r13.Dispose(); r14.Dispose(); r15.Dispose(); r16.Dispose();
            r17.Dispose(); r18.Dispose(); r19.Dispose(); r20.Dispose(); r21.Dispose(); r22.Dispose(); wavePresentation.Dispose();
            cameraQuery.Dispose(); selectionQuery.Dispose(); WorkerPriorityUi.Reset(); SandboxUi.Reset(); active = false;
        }
    }
}
