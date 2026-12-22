using System;
using System.Runtime.InteropServices;
using System.Threading;
using DnoCoop.Core;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Map-specific content is deliberately managed. No file path, save data
    // or replica object is sent through the native scheduling callbacks.
    internal interface INativeBattlefield : INativeGameplay
    {
        bool Supports(LobbySelection selected);
        void ValidatePayload(string path,SessionManifest manifest);
        void PrepareReplica(ulong tick,MapReplica baseline,NativeSaveFacts facts);
    }

    [Flags]
    internal enum NativeGameFlags
    {
        Available=1,DecoderVerified=2,CaptureVerified=4,OwnsWorld=8,
        Unloaded=16,ConfirmedUnload=32,RecoveryInitialization=64,
        NoPendingLoopWrites=128,Stopped=256,UnloadRequested=512
    }

    [StructLayout(LayoutKind.Sequential,Pack=8)]
    internal struct NativeGameState
    {
        internal int Schema,Host;
        internal ulong Generation,RawSequence;
        internal P World;
        internal NativeGameFlags Flags;
        internal int Reserved;
    }

    // One local connection for one Unity World. All commands name the
    // original generation explicitly, including during partial installation.
    internal sealed class NativeGamePort
    {
        internal const int Schema=1,StateBytes=40;
        internal enum Operation { Stop=1,RequestUnload=2 }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int Inspect(int schema,int bytes,out NativeGameState state);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int Control(int schema,Operation operation,ulong generation,P world);

        internal readonly NativeProducers Producers;
        internal readonly INativeBattlefield Battlefield;
        internal readonly NativeWorldBinding WorldBinding;
        readonly int owner=Thread.CurrentThread.ManagedThreadId;
        readonly bool host;
        readonly P origin;
        readonly Inspect inspect;
        readonly Control control;
        const NativeGameFlags Known=NativeGameFlags.Available|NativeGameFlags.DecoderVerified|
            NativeGameFlags.CaptureVerified|NativeGameFlags.OwnsWorld|NativeGameFlags.Unloaded|
            NativeGameFlags.ConfirmedUnload|NativeGameFlags.RecoveryInitialization|
            NativeGameFlags.NoPendingLoopWrites|NativeGameFlags.Stopped|NativeGameFlags.UnloadRequested;
        readonly System.Diagnostics.Stopwatch elapsed=System.Diagnostics.Stopwatch.StartNew();
        Action<string> log;
        bool inside,bound,stopping,requested,unloaded,stopped,stopSent,reportedWait,reportedError;

        internal void Bind(bool role,NativeWorldBinding binding,Action<string> report)
        {
            RequireOwner();
            if(bound || role!=host || binding!=WorldBinding || !binding.Matches())
                throw new InvalidOperationException("Wrong game port registration");
            bound=true;
            log=report;
            Report("connected");
        }

        void Report(string stage)
        {
            try
            {
                if(log!=null)log("Game port stage="+stage+" role="+(host?"host":"guest")+
                    " generation="+WorldBinding.Generation+" elapsedMs="+elapsed.ElapsedMilliseconds);
            }
            catch { }
        }

        InvalidOperationException Failure(string stage)
        {
            if(!reportedError){reportedError=true;Report(stage);}
            return new InvalidOperationException("Game port "+stage);
        }

        internal NativeGamePort(bool host,NativeWorldBinding binding,INativeBattlefield battlefield,
            NativeProducers producers,Inspect inspect,Control control)
        {
            if(binding==null || battlefield==null || battlefield.WorldBinding!=binding || !binding.Matches() ||
                producers==null || inspect==null || control==null || Marshal.SizeOf(typeof(NativeGameState))!=StateBytes)
                throw new InvalidOperationException("Invalid game port");
            this.host=host;
            WorldBinding=binding;
            origin=binding.Root.Value;
            Battlefield=battlefield;
            Producers=producers;
            this.inspect=inspect;
            this.control=control;
        }

        void RequireOwner()
        {
            if(inside || owner!=Thread.CurrentThread.ManagedThreadId ||
                WorldBinding.Root.Value!=origin || Battlefield.WorldBinding!=WorldBinding)
                throw new InvalidOperationException("Game port owner changed");
        }

        NativeGameFlags Read()
        {
            RequireOwner();
            if(!bound)throw new InvalidOperationException("Unbound game port");
            NativeGameState state;
            inside=true;
            try
            {
                if(inspect(Schema,StateBytes,out state)!=1)throw Failure("state-unavailable");
            }
            finally {inside=false;}
            RequireOwner();
            if(state.Schema!=Schema || state.Reserved!=0 || state.Host!=(host?1:0) ||
                state.World!=origin || state.Generation!=WorldBinding.Generation ||
                state.RawSequence!=WorldBinding.RawSequence)
                throw Failure("foreign-state");
            var f=state.Flags;
            bool gone=(f&NativeGameFlags.Unloaded)!=0,halted=(f&NativeGameFlags.Stopped)!=0;
            if((f&~Known)!=0 || (gone && (f&NativeGameFlags.OwnsWorld)!=0) ||
                ((f&NativeGameFlags.ConfirmedUnload)!=0 && !gone) || (unloaded && !gone) ||
                (stopped && !halted) || (host && (f&(NativeGameFlags.RecoveryInitialization|
                    NativeGameFlags.NoPendingLoopWrites|NativeGameFlags.UnloadRequested))!=0) ||
                (!host && (f&NativeGameFlags.CaptureVerified)!=0))
                throw Failure("invalid-state");
            bool left=gone && !unloaded,halt=halted && !stopped;
            unloaded=gone;
            stopped=halted;
            if(halt)Report("stopped");
            if(left)Report("world-left");
            return f;
        }

        bool Has(NativeGameFlags flag){return (Read()&flag)==flag;}
        internal bool Unloaded {get{return Has(NativeGameFlags.Unloaded);}}
        internal bool CanRelease
        {
            get{return Has(host?NativeGameFlags.Unloaded:NativeGameFlags.Unloaded|NativeGameFlags.ConfirmedUnload);}
        }
        internal bool RecoveryInitialization {get{return !host && Has(NativeGameFlags.RecoveryInitialization);}}
        internal bool NoPendingPlayerLoopWrites {get{return !host && Has(NativeGameFlags.NoPendingLoopWrites);}}

        bool Active(NativeGameFlags needs)
        {
            var flags=Read();
            return !stopping && !unloaded && !stopped && WorldBinding.Matches() &&
                (flags&(NativeGameFlags.Available|needs))==(NativeGameFlags.Available|needs);
        }

        internal bool Armed(bool role,LobbySelection choice)
        {
            return role==host && choice!=null && Active(0) && Battlefield.Supports(choice) && Active(0);
        }
        internal bool DecoderVerified {get{return Active(NativeGameFlags.DecoderVerified);}}
        internal bool CaptureContractVerified
        {
            get{return host && Active(NativeGameFlags.DecoderVerified|NativeGameFlags.CaptureVerified);}
        }
        internal bool OwnsWorld {get{return Active(NativeGameFlags.OwnsWorld);}}

        void Send(Operation operation)
        {
            RequireOwner();
            inside=true;
            try
            {
                if(control(Schema,operation,WorldBinding.Generation,origin)!=1)
                    throw Failure(operation==Operation.Stop?"stop-failed":"unload-failed");
            }
            finally {inside=false;}
            RequireOwner();
        }

        internal void Stop()
        {
            stopping=true;
            if(Has(NativeGameFlags.Stopped))return;
            if(!stopSent)
            {
                Send(Operation.Stop);
                stopSent=true;
                Report("stop-issued");
            }
            if(!Has(NativeGameFlags.Stopped))
            {
                if(!reportedWait){reportedWait=true;Report("stop-wait");}
                throw new InvalidOperationException("Game stop not confirmed");
            }
        }

        internal void RequestUnload()
        {
            if(host || !stopping || requested || !Has(NativeGameFlags.Stopped) || unloaded || !WorldBinding.Matches())
                throw new InvalidOperationException("Invalid game unload");
            requested=true;
            if(Has(NativeGameFlags.UnloadRequested))return;
            if(unloaded)return;
            Send(Operation.RequestUnload);
            Report("unload-issued");
            if(!Has(NativeGameFlags.UnloadRequested) && !unloaded)
                throw Failure("unload-unconfirmed");
        }
    }
}
