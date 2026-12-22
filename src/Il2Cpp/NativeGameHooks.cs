using System;
using System.Runtime.InteropServices;
using System.Threading;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // The managed listener roots its guarded entry. Only its value slot
    // crosses the local ABI. Late calls cannot acquire a newer match.
    internal sealed class NativeGameHooks
    {
        sealed class Listener
        {
            readonly NativeGameHooks hooks;
            internal readonly NativeHookPoint Point;
            internal readonly P Method;
            internal readonly int ArgumentBytes;
            internal readonly NativeLaunch Owner;
            // Address is the guarded C ABI entry for the local producer.
            // Target is only for comparison against the launch's rooted table.
            internal readonly NativeProducerSlot Slot;
            internal readonly P Address,Target;
            readonly Delegate handler,ingress;
            bool reported;

            internal Listener(NativeGameHooks hooks,NativeLaunch owner,NativeHookPoint point)
            {
                this.hooks=hooks;
                Owner=owner;
                Point=point;
                var callbacks=owner.Callbacks;
                var sources=callbacks.Table.Sites;
                switch(point)
                {
                    case NativeHookPoint.BeforeRunGame:Method=sources.RunGame;break;
                    case NativeHookPoint.BeforeManaged:Method=sources.Managed;break;
                    case NativeHookPoint.BeforeUnmanaged:Method=sources.Unmanaged;ArgumentBytes=sources.HandleBytes;break;
                    case NativeHookPoint.BeforePickables:Method=sources.Pickables;break;
                    case NativeHookPoint.AfterNavigations:Method=sources.Mapped;ArgumentBytes=sources.MapBytes;break;
                    case NativeHookPoint.AfterPrepare:Method=sources.Prepared;break;
                    case NativeHookPoint.AfterWorldLoaded:Method=sources.Finished;break;
                    case NativeHookPoint.Confirm:Method=sources.Input;ArgumentBytes=sources.EntityBytes;break;
                    default:throw new InvalidOperationException("Unknown native producer");
                }
                handler=callbacks.Handler(point);
                if(handler==null || Method==P.Zero)throw new InvalidOperationException("Inactive native producer");
                Target=Marshal.GetFunctionPointerForDelegate(handler);
                if(handler is NativeCallbacks.Dispatch)ingress=new NativeCallbacks.Dispatch(FromDispatch);
                else if(handler is NativeCallbacks.Update)ingress=new NativeCallbacks.Update(FromUpdate);
                else if(handler is NativeCallbacks.Mapping)ingress=new NativeCallbacks.Mapping(FromMapping);
                else if(handler is NativeCallbacks.Command)ingress=new NativeCallbacks.Command(FromCommand);
                else throw new InvalidOperationException("Unknown native producer signature");
                Address=Marshal.GetFunctionPointerForDelegate(ingress);
                if(Address==P.Zero || Address==Target)throw new InvalidOperationException("Invalid producer entry");
                Slot=new NativeProducerSlot{Generation=hooks.generation,World=hooks.origin,Point=point,
                    Method=Method,Address=Address,ArgumentBytes=ArgumentBytes};
            }

            int FromDispatch(ulong generation,P world,P method,P instance)
            {
                return generation==hooks.generation && Dispatch(world,method,instance)?1:0;
            }

            int FromUpdate(ulong generation,P world,P method,P handle,int bytes)
            {
                return generation==hooks.generation && Update(world,method,handle,bytes)?1:0;
            }

            int FromMapping(ulong generation,P world,P method,P loader,P map,int bytes)
            {
                return generation==hooks.generation && Mapped(world,method,loader,map,bytes)?1:0;
            }

            int FromCommand(ulong generation,P world,P method,P producer,P entity,int bytes)
            {
                return generation==hooks.generation && Confirm(world,method,producer,entity,bytes)==
                    NativeLaunch.Confirmation.Queued?1:0;
            }

            internal void Subscribe(){hooks.producers.Subscribe(Slot,ingress);}

            internal bool BelongsTo(NativeGameHooks group,NativeHookPoint point)
            {
                return hooks==group && point==Point && Owner==group.launch;
            }

            // Reject foreign and retired calls before touching their arguments.
            // Dispatch may nest (loader -> systems -> confirmation). Closing
            // is one-way and must wait for the outermost call to leave.
            bool Enter(P world,P method)
            {
                if(Thread.CurrentThread.ManagedThreadId!=hooks.thread || !hooks.live ||
                    world!=hooks.origin || method!=Method)return false;
                try
                {
                    var state=hooks.Inspect();
                    if(hooks.owned[(int)Point]!=this || !Slot.Same(state.At(Point)) ||
                        hooks.source.WorldBinding!=Owner.WorldBinding || state.InputFiltered!=1 ||
                        !Owner.Callbacks.Table.Sites.Same(state.Sites) || !hooks.live)
                        throw new InvalidOperationException("Native listener displaced");
                    ++hooks.inside;
                    if(!reported)
                    {
                        reported=true;
                        Owner.Report("producer-enter-"+Point);
                    }
                    return true;
                }
                catch(Exception ex)
                {
                    Owner.CallbackFailed("producer-"+Point,ex);
                    return false;
                }
            }

            // Methods take the actual source MethodInfo and borrowed values
            // while the original producer still owns them. No converted box,
            // map, handle or command survives the synchronous dispatch.
            internal bool Dispatch(P world,P method,P instance)
            {
                var call=handler as NativeCallbacks.Dispatch;
                if(call==null || !Enter(world,method))return false;
                try {return call(hooks.generation,world,method,instance)==1;}
                finally {--hooks.inside;}
            }

            internal bool Update(P world,P method,P handle,int bytes)
            {
                var call=handler as NativeCallbacks.Update;
                if(call==null || !Enter(world,method))return false;
                try {return call(hooks.generation,world,method,handle,bytes)==1;}
                finally {--hooks.inside;}
            }

            internal bool Mapped(P world,P method,P loader,P map,int bytes)
            {
                var call=handler as NativeCallbacks.Mapping;
                if(call==null || !Enter(world,method))return false;
                try {return call(hooks.generation,world,method,loader,map,bytes)==1;}
                finally {--hooks.inside;}
            }

            // Both results suppress local execution. Queued is a receipt for
            // the intercepted event, never permission to run a game command.
            internal NativeLaunch.Confirmation Confirm(P world,P method,P producer,P entity,int bytes)
            {
                var call=handler as NativeCallbacks.Command;
                if(call==null || !Enter(world,method))return NativeLaunch.Confirmation.Suppressed;
                try
                {
                    return call(hooks.generation,world,method,producer,entity,bytes)==1?
                        NativeLaunch.Confirmation.Queued:NativeLaunch.Confirmation.Suppressed;
                }
                finally {--hooks.inside;}
            }
        }

        readonly int thread=Thread.CurrentThread.ManagedThreadId;
        readonly NativeProducers producers;
        readonly NativeGamePort source;
        readonly ulong generation;
        readonly P origin;
        // A partially failed producer can retain a function pointer even
        // after its slot disappears. Hold every thunk through confirmed drain.
        readonly Listener[] owned=new Listener[(int)NativeHookPoint.Confirm+1];
        NativeLaunch launch;
        int inside;
        bool live,closing;

        internal NativeGameHooks(NativeGamePort source,NativeWorldBinding binding)
        {
            this.source=source;
            producers=source.Producers;
            Require(producers!=null);
            generation=binding.Generation;
            origin=binding.Root.Value;
            Require(generation!=0 && origin!=P.Zero && binding.Matches() && source.WorldBinding==binding);
        }

        void Require(bool ok)
        {
            if(!ok || thread!=Thread.CurrentThread.ManagedThreadId)
                throw new InvalidOperationException("Invalid game hook binding");
        }

        NativeProducerState Inspect()
        {
            Require(source.Producers==producers);
            var state=producers.Read();
            Require(source.Producers==producers);
            return state;
        }

        internal bool Ready(NativeSites sites)
        {
            var state=Inspect();
            return state.InputFiltered==1 && sites.Same(state.Sites);
        }

        P Read(ref NativeProducerState state,NativeHookPoint point)
        {
            var slot=state.At(point);
            if(slot.Empty)return P.Zero;
            var listener=owned[(int)point];
            Require(listener!=null && listener.BelongsTo(this,point) && listener.Slot.Same(slot));
            return listener.Target;
        }

        // Independent readback from all eight source slots also detects
        // unexpected guest filters on a host, swapped roles and partial drain.
        internal NativeCallbackTable Snapshot()
        {
            if(thread!=Thread.CurrentThread.ManagedThreadId)
                throw new InvalidOperationException("Callback readback on foreign thread");
            var state=Inspect();
            var result=new NativeCallbackTable{
                RunGame=Read(ref state,NativeHookPoint.BeforeRunGame),
                Managed=Read(ref state,NativeHookPoint.BeforeManaged),
                Unmanaged=Read(ref state,NativeHookPoint.BeforeUnmanaged),
                Pickables=Read(ref state,NativeHookPoint.BeforePickables),
                Mapped=Read(ref state,NativeHookPoint.AfterNavigations),
                Prepared=Read(ref state,NativeHookPoint.AfterPrepare),
                Finished=Read(ref state,NativeHookPoint.AfterWorldLoaded),
                Confirm=Read(ref state,NativeHookPoint.Confirm)};
            if(!result.Same(default(NativeCallbackTable)))
            {
                result.Sites=state.Sites;
                result.Generation=generation;
            }
            return result;
        }

        internal void Install(NativeLaunch owner,NativeHookPoint point,P method,P entry,int size)
        {
            Require(!closing && !live && owner!=null && owner.WorldSequence==generation &&
                owner.WorldBinding==source.WorldBinding && owner.WorldBinding.Matches() &&
                (launch==null || launch==owner) && Inspect().At(point).Empty);
            launch=owner;
            var listener=new Listener(this,owner,point);
            Require(owned[(int)point]==null && listener.Method==method &&
                listener.ArgumentBytes==size && listener.Target==entry);
            owned[(int)point]=listener;
            listener.Subscribe();
            Require(listener.Slot.Same(Inspect().At(point)));
        }

        internal void Activate(NativeLaunch owner)
        {
            Require(!live && !closing && owner==launch && owner.Callbacks.Table.Same(Snapshot()));
            if(producers.Local!=null)producers.Local.Activate(owner.Callbacks.Table.Sites);
            live=true;
            if(producers.Local!=null)owner.Report("local-producers-ready");
            owner.Report("producers-bound");
        }

        internal bool Disconnect(NativeLaunch owner)
        {
            Require(owner!=null && (launch==null || launch==owner));
            closing=true;
            live=false;
            if(inside!=0 || !producers.Disconnect(generation,origin) || !Snapshot().Same(default(NativeCallbackTable)))return false;
            Array.Clear(owned,0,owned.Length);
            launch=null;
            owner.Report("producers-released");
            return true;
        }
    }
}
