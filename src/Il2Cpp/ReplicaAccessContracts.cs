using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Implemented by the actual dispatch/input interceptors, not the menu.
    // BoundaryId is unique and increasing for each fenced callback, zero
    // elsewhere. Unloaded requires positive confirmation for this exact map.
    internal interface IReplicaAccessFence
    {
        NativeWorldBinding Binding { get; }
        bool IsReplica { get; }
        bool ManagedHookReady { get; }
        bool InputFiltered { get; }
        ulong BoundaryId { get; }
        bool Unloaded(ulong generation);
    }

    // The native ISystem interceptor must acquire a fresh boxed SystemHandle
    // from this World and transfer its root to the caller. It must independently
    // validate the binding, handle and fence inside each operation. No guessed
    // SystemState address or fallback from a missing interceptor.
    internal interface IUnmanagedReplicaAccess
    {
        NativeWorldBinding Binding { get; }
        bool HookReady { get; }
        N.Ref Resolve(ReplicaSystem system, int version, ulong boundary);
        bool ReadEnabled(ReplicaSystem system, N.Ref handle, int version, ulong boundary);
        void WriteEnabled(ReplicaSystem system, N.Ref handle, int version, ulong boundary, bool enabled);
    }
}
