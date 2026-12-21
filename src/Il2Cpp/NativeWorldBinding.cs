using System;
using System.Threading;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // One binding per map, acquired by the hooks on the Unity thread after
    // the host world is ready or before arming a replica. Raw Unity world 0
    // is valid. The local generation is never reused, even on the same world.
    internal sealed class NativeWorldBinding : IDisposable
    {
        const string World="Unity.Entities.World";
        static long serial;
        readonly int owner=Thread.CurrentThread.ManagedThreadId;
        internal readonly N.Ref Root;
        internal readonly ulong RawSequence, Generation;
        bool disposed;

        static P DefaultWorld() { return N.Static(World,"get_DefaultGameObjectInjectionWorld"); }

        internal NativeWorldBinding(P expected=default(P))
        {
            if(!N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")))
                throw new InvalidOperationException("Cannot bind world outside Unity thread");
            var world=expected==P.Zero ? DefaultWorld() : expected;
            if(world==P.Zero || world!=DefaultWorld() || !N.Bool(N.Call(world,"get_IsCreated")))
                throw new InvalidOperationException("No live default world");
            Root=new N.Ref(world);
            try
            {
                RawSequence=N.ReadUInt64(N.Call(world,"get_SequenceNumber"));
                long next=Interlocked.Increment(ref serial);
                if(next<=0 || Root.Value!=world || !Matches())
                    throw new InvalidOperationException("Lost world while acquiring identity");
                Generation=(ulong)next;
            }
            catch { Dispose(); throw; }
        }

        internal bool Matches()
        {
            if(disposed || Thread.CurrentThread.ManagedThreadId!=owner ||
                !N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")))return false;
            var world=Root.Value;
            return world!=P.Zero && world==DefaultWorld() && N.Bool(N.Call(world,"get_IsCreated")) &&
                N.ReadUInt64(N.Call(world,"get_SequenceNumber"))==RawSequence;
        }

        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            Root.Dispose();
        }
    }
}
