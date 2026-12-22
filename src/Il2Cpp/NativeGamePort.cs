using System;
using System.Runtime.InteropServices;
using System.Threading;
using DnoCoop.Core;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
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

    // Trusted, per-match observations from the installed game. In particular
    // neither the decoder nor capture can be inferred from metadata. No
    // receiver is published until the match and its concrete owner agree.
    internal interface INativeLocalGame : INativeGameplay
    {
        bool IsHost {get;}
        NativeLocalHooks Receiver {get;}
        void Connect(NativeLocalHooks receiver);
        bool Release(NativeLocalHooks receiver);
        bool InspectInstalled(out NativeSites sites);
        bool DecoderVerified {get;}
        bool CaptureContractVerified {get;}
        bool OwnsWorld {get;}
        bool Unloaded {get;}
        bool ConfirmedUnload(ulong generation);
        bool RecoveryInitialization {get;}
        bool NoPendingPlayerLoopWrites {get;}
        bool UnloadRequested {get;}
        bool IsStopped {get;}
        void Stop();
        void RequestUnload();
    }

    // The game does not build ABI packets, choose a role, or echo a requested
    // generation as proof. Derive the identity from the actual installed
    // recipient and sample its independent evidence on either side of a read.
    internal sealed class NativeLocalGame
    {
        readonly INativeLocalGame game;
        readonly NativeWorldBinding binding;
        readonly NativeLocalHooks hooks;
        readonly bool host;
        readonly P origin;
        readonly NativeSites expected;
        bool releaseAccepted;

        internal NativeLocalGame(bool host,NativeWorldBinding binding,INativeLocalGame game)
        {
            if(game==null || game.Receiver!=null || game.WorldBinding!=binding || game.IsHost!=host ||
                binding==null || !binding.Matches())throw new InvalidOperationException("Foreign local game");
            this.game=game;
            this.binding=binding;
            this.host=host;
            origin=binding.Root.Value;
            expected=NativeSites.Resolve(host);
            hooks=new NativeLocalHooks(host,binding,Installed,Release);
        }

        internal NativeGamePort Port()
        {
            return new NativeGamePort(host,binding,game,new NativeProducers(hooks),Inspect,Control);
        }

        bool Owner {get{return game.Receiver==hooks && game.WorldBinding==binding &&
            binding.Root.Value==origin && game.IsHost==host;}}

        bool Installed(out NativeSites sites)
        {
            sites=default(NativeSites);
            if(!Owner)return false;
            return game.InspectInstalled(out sites) && expected.Same(sites) && Owner;
        }

        bool Release()
        {
            if(!releaseAccepted)
            {
                if(!Owner || !game.IsStopped || !game.Release(hooks))return false;
                releaseAccepted=true;
            }
            if(game.WorldBinding!=binding || game.IsHost!=host ||
                game.Receiver!=null && game.Receiver!=hooks)
                throw new InvalidOperationException("Local game replaced during detach");
            return game.Receiver==null;
        }

        int Inspect(int schema,int bytes,out NativeGameState result)
        {
            result=default(NativeGameState);
            if(schema!=NativeGamePort.Schema || bytes!=NativeGamePort.StateBytes || !Owner)return -1;
            bool stopped=game.IsStopped,unloaded=game.Unloaded;
            NativeGameFlags flags=0;
            if(stopped)flags|=NativeGameFlags.Stopped;
            if(unloaded)flags|=NativeGameFlags.Unloaded;
            if(!stopped && !unloaded && binding.Matches())
            {
                NativeSites sites;
                if(Installed(out sites))
                {
                    flags|=NativeGameFlags.Available;
                    if(game.DecoderVerified)flags|=NativeGameFlags.DecoderVerified;
                    if(host && game.CaptureContractVerified)flags|=NativeGameFlags.CaptureVerified;
                    if(hooks.Active && game.OwnsWorld)flags|=NativeGameFlags.OwnsWorld;
                }
            }
            if(!host)
            {
                if(unloaded && game.ConfirmedUnload(binding.Generation))flags|=NativeGameFlags.ConfirmedUnload;
                if(game.UnloadRequested)flags|=NativeGameFlags.UnloadRequested;
                if(game.RecoveryInitialization)flags|=NativeGameFlags.RecoveryInitialization;
                if(game.NoPendingPlayerLoopWrites)flags|=NativeGameFlags.NoPendingLoopWrites;
            }
            if(!Owner || game.IsStopped!=stopped || game.Unloaded!=unloaded ||
                ((flags&NativeGameFlags.Available)!=0 && !binding.Matches()))return -1;
            result=new NativeGameState{Schema=schema,Host=host?1:0,Generation=binding.Generation,
                World=origin,RawSequence=binding.RawSequence,Flags=flags};
            return 1;
        }

        int Control(int schema,NativeGamePort.Operation operation,ulong generation,P world)
        {
            if(schema!=NativeGamePort.Schema || generation!=binding.Generation || world!=origin || !Owner)return -1;
            if(operation==NativeGamePort.Operation.Stop)
            {
                if(!game.IsStopped)game.Stop();
            }
            else if(operation==NativeGamePort.Operation.RequestUnload && !host && game.IsStopped &&
                !game.Unloaded && !game.UnloadRequested && binding.Matches())game.RequestUnload();
            else return -1;
            return Owner?1:-1;
        }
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
        internal readonly INativeGameplay Battlefield;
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

        internal void ConnectLocal()
        {
            RequireOwner();
            if(Producers.Local==null)return;
            var local=Battlefield as INativeLocalGame;
            if(!bound || local==null || local.Receiver!=null)throw Failure("foreign-local-game");
            local.Connect(Producers.Local);
            if(local.Receiver!=Producers.Local || local.WorldBinding!=WorldBinding || local.IsHost!=host)
                throw Failure("foreign-local-game");
            Report("local-game-bound");
        }

        internal bool HasReceiver
        {
            get
            {
                var local=Battlefield as INativeLocalGame;
                return Producers.Local==null || local!=null && local.Receiver==Producers.Local;
            }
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

        internal NativeGamePort(bool host,NativeWorldBinding binding,INativeGameplay battlefield,
            NativeProducers producers,Inspect inspect,Control control)
        {
            if(binding==null || battlefield==null || battlefield.WorldBinding!=binding || !binding.Matches() ||
                producers==null || producers.Local!=null && !producers.Local.For(host,binding) ||
                inspect==null || control==null || Marshal.SizeOf(typeof(NativeGameState))!=StateBytes)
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

        // No launch owns these endpoints if the player leaves the menu
        // or setup fails before the first callback can be installed.
        internal bool StopUnclaimed()
        {
            if(!stopped)Stop();
            return Producers.Local==null || Producers.Local.Disconnect(WorldBinding.Generation,origin);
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
