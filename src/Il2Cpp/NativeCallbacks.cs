using System;
using System.Runtime.InteropServices;
using System.Threading;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Local adapter ABI, never a network structure. The installer must use
    // the exact IL2CPP overloads and box value arguments on the Unity thread
    // while they are valid. These are NOT replacement IL2CPP method pointers.
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeCallbackTable
    {
        internal ulong Generation;
        internal P Confirm,Managed,Unmanaged,Pickables,Mapped,Prepared,Finished,RunGame;
        internal bool Same(NativeCallbackTable other)
        {
            return Generation==other.Generation && Confirm==other.Confirm && Managed==other.Managed &&
                Unmanaged==other.Unmanaged && Pickables==other.Pickables && Mapped==other.Mapped &&
                Prepared==other.Prepared && Finished==other.Finished && RunGame==other.RunGame;
        }
    }

    // No exception may cross the reverse call. For dispatch and RunGame,
    // only 1 allows the original call. For lifecycle observations, 0 means
    // abort this loader. Both confirmation outcomes suppress local play.
    internal sealed class NativeCallbacks
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int Dispatch(ulong generation,P world,P instance);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int Mapping(ulong generation,P world,P loader,P boxedMap);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int Command(ulong generation,P world,P producer,ulong serial,ulong revision,P boxedEntity);

        readonly NativeLaunch launch;
        readonly int owner=Thread.CurrentThread.ManagedThreadId;
        readonly P origin;
        readonly ulong generation;
        readonly bool host;
        readonly Command confirm;
        readonly Dispatch managed,unmanaged,pickables,prepared,finished,run;
        readonly Mapping mapped;
        readonly NativeCallbackTable table;
        bool retired;
        internal NativeCallbackTable Table {get{return table;}}

        internal NativeCallbacks(NativeLaunch launch,bool host)
        {
            this.launch=launch;
            this.host=host;
            origin=launch.WorldBinding.Root.Value;
            generation=launch.WorldSequence;
            if(origin==P.Zero || generation==0)throw new InvalidOperationException("Missing callback owner");
            confirm=Confirm;
            table.Generation=generation;
            table.Confirm=Marshal.GetFunctionPointerForDelegate(confirm);
            if(host)return;
            managed=Managed;
            unmanaged=Unmanaged;
            pickables=Pickables;
            mapped=Mapped;
            prepared=Prepared;
            finished=Finished;
            run=Run;
            table.Managed=Marshal.GetFunctionPointerForDelegate(managed);
            table.Unmanaged=Marshal.GetFunctionPointerForDelegate(unmanaged);
            table.Pickables=Marshal.GetFunctionPointerForDelegate(pickables);
            table.Mapped=Marshal.GetFunctionPointerForDelegate(mapped);
            table.Prepared=Marshal.GetFunctionPointerForDelegate(prepared);
            table.Finished=Marshal.GetFunctionPointerForDelegate(finished);
            table.RunGame=Marshal.GetFunctionPointerForDelegate(run);
        }

        internal void Retire(){retired=true;}

        bool Current(ulong id,P world)
        {
            return owner==Thread.CurrentThread.ManagedThreadId && !retired && id==generation && origin==world;
        }

        int Fail(string phase,Exception ex)
        {
            try {launch.CallbackFailed(phase,ex);}catch { }
            return 0;
        }

        int Managed(ulong id,P world,P system)
        {
            if(!Current(id,world))return 0;
            try {return launch.BeforeReplicaManaged(world,system)?1:0;}
            catch(Exception ex){return Fail("managed",ex);}
        }
        int Unmanaged(ulong id,P world,P handle)
        {
            if(!Current(id,world))return 0;
            try {return launch.BeforeReplicaUnmanaged(world,handle)?1:0;}
            catch(Exception ex){return Fail("unmanaged",ex);}
        }
        int Run(ulong id,P world,P loader)
        {
            if(!Current(id,world))return 0;
            try {return launch.BeforeReplicaRunGame(world,loader)?1:0;}
            catch(Exception ex){return Fail("run",ex);}
        }

        int Pickables(ulong id,P world,P loader)
        {
            if(!Current(id,world) || !launch.InLoaderWindow)return 0;
            try {launch.Loader.BeforeLoadPickableResources(loader);return 1;}
            catch(Exception ex){return Fail("pickables",ex);}
        }
        int Mapped(ulong id,P world,P loader,P map)
        {
            if(!Current(id,world) || !launch.InLoaderWindow)return 0;
            try {launch.Loader.AfterLoadNavigations(loader,map);return 1;}
            catch(Exception ex){return Fail("mapping",ex);}
        }
        int Prepared(ulong id,P world,P loader)
        {
            if(!Current(id,world) || !launch.InLoaderWindow)return 0;
            try {launch.Loader.AfterPrepareSystems(loader);return 1;}
            catch(Exception ex){return Fail("prepare",ex);}
        }
        int Finished(ulong id,P world,P loader)
        {
            if(!Current(id,world) || !launch.InLoaderWindow)return 0;
            try {launch.Loader.AfterWorldLoadingFinished(loader);return 1;}
            catch(Exception ex){return Fail("finished",ex);}
        }

        // Only final, exclusively owned, job-free events whose data is on
        // the command and selection. Never infer a missing placement preview
        // or formation. Those still use the typed managed confirmation path.
        int Confirm(ulong id,P world,P producer,ulong serial,ulong revision,P entity)
        {
            if(!Current(id,world) || entity==P.Zero || serial==0)return 0;
            try
            {
                if(host ? producer==P.Zero : producer!=P.Zero || !launch.InsideGuestInput)return 0;
                return launch.ConsumeConfirmed(world,serial,revision,entity,null,null,false,true,producer)==
                    NativeLaunch.Confirmation.Queued?1:0;
            }
            catch(Exception ex){return Fail("confirmation",ex);}
        }
    }
}
