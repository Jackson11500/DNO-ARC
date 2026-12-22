using System;
using System.Runtime.InteropServices;
using System.Threading;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Local, x64 C ABI. A source can copy this value while it is attaching,
    // but may call Address only until its own detach has drained. No managed
    // reference, incoming packet or address obtained over the network.
    [StructLayout(LayoutKind.Sequential,Pack=8)]
    internal struct NativeProducerSlot
    {
        internal ulong Generation;
        internal P World,Method,Address;
        internal int ArgumentBytes;
        internal NativeHookPoint Point;

        internal bool Empty
        {
            get{return Generation==0 && World==P.Zero && Method==P.Zero && Address==P.Zero &&
                ArgumentBytes==0 && Point==0;}
        }

        internal bool Same(NativeProducerSlot other)
        {
            return Generation==other.Generation && World==other.World && Method==other.Method &&
                Address==other.Address && ArgumentBytes==other.ArgumentBytes && Point==other.Point;
        }
    }

    // Inspect returns one coherent observation of the original installed
    // methods AND the live per-match recipients. Sites remain available
    // before the first subscription. Unbound recipient slots are all zero.
    [StructLayout(LayoutKind.Sequential,Pack=8)]
    internal struct NativeProducerState
    {
        internal int Schema,InputFiltered;
        internal NativeSites Sites;
        internal NativeProducerSlot RunGame,Managed,Unmanaged,Pickables,Mapped,Prepared,Finished,Confirm;

        internal NativeProducerSlot At(NativeHookPoint point)
        {
            switch(point)
            {
                case NativeHookPoint.BeforeRunGame:return RunGame;
                case NativeHookPoint.BeforeManaged:return Managed;
                case NativeHookPoint.BeforeUnmanaged:return Unmanaged;
                case NativeHookPoint.BeforePickables:return Pickables;
                case NativeHookPoint.AfterNavigations:return Mapped;
                case NativeHookPoint.AfterPrepare:return Prepared;
                case NativeHookPoint.AfterWorldLoaded:return Finished;
                case NativeHookPoint.Confirm:return Confirm;
                default:throw new ArgumentOutOfRangeException("point");
            }
        }
    }

    // Only trusted installation code in this process supplies these typed
    // operations. Never construct a delegate from a returned address.
    internal sealed class NativeProducers
    {
        internal const int Schema=1,SlotBytes=40,StateBytes=408;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int Inspect(int schema,int bytes,out NativeProducerState state);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int Attach(int schema,int bytes,ref NativeProducerSlot slot);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int Detach(int schema,ulong generation,P world);

        readonly int thread=Thread.CurrentThread.ManagedThreadId;
        readonly Inspect inspect;
        readonly Attach attach;
        readonly Detach detach;

        internal NativeProducers(Inspect inspect,Attach attach,Detach detach)
        {
            if(inspect==null || attach==null || detach==null || P.Size!=8 ||
                Marshal.SizeOf(typeof(NativeProducerSlot))!=SlotBytes ||
                Marshal.SizeOf(typeof(NativeProducerState))!=StateBytes)
                throw new InvalidOperationException("Unsupported native producer contract");
            this.inspect=inspect;
            this.attach=attach;
            this.detach=detach;
        }

        void CheckThread()
        {
            if(thread!=Thread.CurrentThread.ManagedThreadId)
                throw new InvalidOperationException("Foreign producer thread");
        }

        internal NativeProducerState Read()
        {
            CheckThread();
            NativeProducerState state;
            if(inspect(Schema,StateBytes,out state)!=1 || state.Schema!=Schema ||
                (state.InputFiltered!=0 && state.InputFiltered!=1))
                throw new InvalidOperationException("Native producer inspection failed");
            return state;
        }

        internal void Subscribe(NativeProducerSlot slot)
        {
            CheckThread();
            var request=slot;
            if(slot.World==P.Zero || slot.Generation==0 || slot.Method==P.Zero || slot.Address==P.Zero ||
                slot.ArgumentBytes<0 || (uint)slot.Point>(uint)NativeHookPoint.Confirm ||
                attach(Schema,SlotBytes,ref request)!=1 || !slot.Same(request))
                throw new InvalidOperationException("Native producer attachment failed");
        }

        internal bool Disconnect(ulong generation,P world)
        {
            CheckThread();
            if(generation==0 || world==P.Zero)throw new InvalidOperationException("Missing producer owner");
            int status=detach(Schema,generation,world);
            if(status!=0 && status!=1)throw new InvalidOperationException("Native producer detach failed");
            return status==1;
        }
    }
}
