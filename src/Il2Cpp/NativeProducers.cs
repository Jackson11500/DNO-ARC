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

    // Per-match managed endpoints for local IL2CPP interceptors. The installer
    // must inspect the actual installed methods and report the live input
    // filter. Resolving metadata alone cannot satisfy this contract.
    internal sealed class NativeLocalHooks
    {
        internal delegate bool InspectInstalled(out NativeSites installed);
        readonly InspectInstalled inspect;
        readonly Func<bool> drain;
        readonly NativeWorldBinding binding;
        readonly ulong generation;
        readonly P origin;
        readonly bool host;
        readonly int thread=Thread.CurrentThread.ManagedThreadId;
        readonly NativeProducerSlot[] slots=new NativeProducerSlot[8];
        readonly Delegate[] targets=new Delegate[8];
        int count,inside;
        bool armed,closing,closed,inspecting,draining;

        internal NativeLocalHooks(bool host,NativeWorldBinding binding,InspectInstalled inspect,Func<bool> drain)
        {
            if(binding==null || inspect==null || drain==null || !binding.Matches() ||
                binding.Generation==0 || binding.Root.Value==P.Zero)
                throw new InvalidOperationException("Missing local hook installation");
            this.host=host;
            this.binding=binding;
            this.inspect=inspect;
            this.drain=drain;
            generation=binding.Generation;
            origin=binding.Root.Value;
        }

        bool Owner {get{return thread==Thread.CurrentThread.ManagedThreadId;}}
        internal bool Active {get{return Owner && armed && !closing;}}
        internal bool For(bool role,NativeWorldBinding world)
        {
            return Owner && !closing && role==host && binding==world && count==0;
        }

        internal NativeProducerState Read()
        {
            if(!Owner || inspecting)throw new InvalidOperationException("Invalid local hook inspection");
            var state=new NativeProducerState{Schema=NativeProducers.Schema};
            if(closed)return state;
            inspecting=true;
            try {state.InputFiltered=inspect(out state.Sites)?1:0;}
            finally {inspecting=false;}
            state.RunGame=slots[0];state.Managed=slots[1];state.Unmanaged=slots[2];state.Pickables=slots[3];
            state.Mapped=slots[4];state.Prepared=slots[5];state.Finished=slots[6];state.Confirm=slots[7];
            return state;
        }

        // Accept only the rooted managed entry itself. Never turn an address
        // from a slot, installation snapshot or packet into a delegate.
        internal void Subscribe(NativeProducerSlot slot,Delegate target)
        {
            int i=(int)slot.Point;
            if(!Owner || armed || closing || inspecting || target==null || !binding.Matches() ||
                slot.Generation!=generation || slot.World!=origin || (uint)i>=8 ||
                i!=(host?7:count) || !slots[i].Empty || target.GetInvocationList().Length!=1 ||
                slot.Address!=Marshal.GetFunctionPointerForDelegate(target))
                throw new InvalidOperationException("Invalid local hook attachment");
            var state=Read();
            var sites=state.Sites;
            int size=0;
            P method;
            Type signature=typeof(NativeCallbacks.Dispatch);
            switch(slot.Point)
            {
                case NativeHookPoint.BeforeRunGame:method=sites.RunGame;break;
                case NativeHookPoint.BeforeManaged:method=sites.Managed;break;
                case NativeHookPoint.BeforeUnmanaged:
                    method=sites.Unmanaged;size=sites.HandleBytes;signature=typeof(NativeCallbacks.Update);break;
                case NativeHookPoint.BeforePickables:method=sites.Pickables;break;
                case NativeHookPoint.AfterNavigations:
                    method=sites.Mapped;size=sites.MapBytes;signature=typeof(NativeCallbacks.Mapping);break;
                case NativeHookPoint.AfterPrepare:method=sites.Prepared;break;
                case NativeHookPoint.AfterWorldLoaded:method=sites.Finished;break;
                case NativeHookPoint.Confirm:
                    method=sites.Input;size=sites.EntityBytes;signature=typeof(NativeCallbacks.Command);break;
                default:throw new InvalidOperationException("Unknown local hook");
            }
            if(state.InputFiltered!=1 || method==P.Zero || slot.Method!=method || slot.ArgumentBytes!=size ||
                target.GetType()!=signature || closing || !binding.Matches())
                throw new InvalidOperationException("Local hook site changed");
            slots[i]=slot;
            targets[i]=target;
            ++count;
        }

        internal void Activate(NativeSites expected)
        {
            if(!Owner || armed || closing || inspecting || count!=(host?1:8))
                throw new InvalidOperationException("Incomplete local hooks");
            var state=Read();
            if(!expected.Same(state.Sites) || state.InputFiltered!=1 || !binding.Matches())
                throw new InvalidOperationException("Local hook site changed");
            armed=true;
        }

        // The installer retains this instance, never a bare recipient. A
        // stale or foreign event cannot even inspect the borrowed argument.
        Delegate Entry(NativeHookPoint point,ulong id,P world,P method)
        {
            int i=(int)point;
            if(!Owner || !armed || inspecting || closing || id!=generation || world!=origin ||
                method==P.Zero || (uint)i>=8 || method!=slots[i].Method)return null;
            return targets[i];
        }

        internal int Dispatch(NativeHookPoint point,ulong id,P world,P method,P instance)
        {
            var call=Entry(point,id,world,method) as NativeCallbacks.Dispatch;
            if(call==null)return 0;
            ++inside;
            try {return call(id,world,method,instance);}
            finally {--inside;}
        }

        internal int Update(ulong id,P world,P method,P handle,int bytes)
        {
            var call=Entry(NativeHookPoint.BeforeUnmanaged,id,world,method) as NativeCallbacks.Update;
            if(call==null)return 0;
            ++inside;
            try {return call(id,world,method,handle,bytes);}
            finally {--inside;}
        }

        internal int Mapped(ulong id,P world,P method,P loader,P map,int bytes)
        {
            var call=Entry(NativeHookPoint.AfterNavigations,id,world,method) as NativeCallbacks.Mapping;
            if(call==null)return 0;
            ++inside;
            try {return call(id,world,method,loader,map,bytes);}
            finally {--inside;}
        }

        // The return value is only a queue receipt. Always suppress the
        // original local game command, even on rejection or during shutdown.
        internal int Confirm(ulong id,P world,P method,P producer,P entity,int bytes)
        {
            var call=Entry(NativeHookPoint.Confirm,id,world,method) as NativeCallbacks.Command;
            if(call==null)return 0;
            ++inside;
            try {return call(id,world,method,producer,entity,bytes);}
            finally {--inside;}
        }

        internal bool Disconnect(ulong id,P world)
        {
            if(!Owner || inspecting || draining || id!=generation || world!=origin)
                throw new InvalidOperationException("Foreign local hook removal");
            if(closed)return true;
            armed=false;
            closing=true;
            if(inside!=0)return false;
            draining=true;
            try {if(!drain())return false;}
            finally {draining=false;}
            Array.Clear(targets,0,targets.Length);
            Array.Clear(slots,0,slots.Length);
            closed=true;
            return true;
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
        internal readonly NativeLocalHooks Local;
        internal NativeProducers(NativeLocalHooks local)
        {
            if(local==null || P.Size!=8)throw new InvalidOperationException("Unsupported local hooks");
            Local=local;
        }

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
            if(Local!=null)return Local.Read();
            NativeProducerState state;
            if(inspect(Schema,StateBytes,out state)!=1 || state.Schema!=Schema ||
                (state.InputFiltered!=0 && state.InputFiltered!=1))
                throw new InvalidOperationException("Native producer inspection failed");
            return state;
        }

        internal void Subscribe(NativeProducerSlot slot,Delegate target)
        {
            CheckThread();
            if(Local!=null){Local.Subscribe(slot,target);return;}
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
            if(Local!=null)return Local.Disconnect(generation,world);
            int status=detach(Schema,generation,world);
            if(status!=0 && status!=1)throw new InvalidOperationException("Native producer detach failed");
            return status==1;
        }
    }
}
