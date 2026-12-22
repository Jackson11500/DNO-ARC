using System;
using System.Runtime.InteropServices;
using System.Threading;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Metadata handles identify exact IL2CPP overloads. They are neither
    // executable addresses nor substitutes for verified interception.
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeSites
    {
        internal int EntityBytes,MapBytes,HandleBytes;
        internal P Input,Managed,Unmanaged,Pickables,Mapped,Prepared,Finished,RunGame;

        internal static NativeSites Resolve(bool host)
        {
            var sites=new NativeSites();
            sites.Input=Native.ExactMethod(Native.Class("Systems.GameStateSystems.UIInputHandler"),
                "OnUpdateSimulation",false,"System.Void");
            if(sites.Input==P.Zero)throw new MissingMethodException("Input producer");
            sites.EntityBytes=Native.LocalArgumentSize(Native.Class("Unity.Entities.Entity"));
            if(host)return sites;
            sites.Managed=Native.ExactMethod(Native.Class("Unity.Entities.SystemBase"),"Update",false,"System.Void");
            sites.Unmanaged=Native.ExactMethod(Native.Class("Unity.Entities.WorldUnmanagedImpl"),
                "UpdateSystem",false,"System.Void","Unity.Entities.SystemHandle");
            NativeLoader.ResolveSites(ref sites);
            var set=new System.Collections.Generic.HashSet<P>{sites.Input,sites.Managed,sites.Unmanaged,
                sites.Pickables,sites.Mapped,sites.Prepared,sites.Finished,sites.RunGame};
            if(set.Contains(P.Zero) || set.Count!=8)throw new InvalidOperationException("Ambiguous native sites");
            sites.MapBytes=Native.LocalArgumentSize(Native.ParameterClass(sites.Mapped,0));
            sites.HandleBytes=Native.LocalArgumentSize(Native.ParameterClass(sites.Unmanaged,0));
            return sites;
        }

        internal bool Same(NativeSites other)
        {
            return EntityBytes==other.EntityBytes && HandleBytes==other.HandleBytes && MapBytes==other.MapBytes &&
                Input==other.Input && Managed==other.Managed && Unmanaged==other.Unmanaged &&
                Pickables==other.Pickables && Mapped==other.Mapped && Prepared==other.Prepared &&
                Finished==other.Finished && RunGame==other.RunGame;
        }
    }

    // Local adapter ABI only. Preserve the actual source MethodInfo and
    // lend a pointer and byte count for each by-value argument on the Unity
    // thread. These callbacks are NOT replacement IL2CPP method pointers.
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeCallbackTable
    {
        internal NativeSites Sites;
        internal ulong Generation;
        internal P Confirm,Managed,Unmanaged,Pickables,Mapped,Prepared,Finished,RunGame;
        internal bool Same(NativeCallbackTable other)
        {
            return Sites.Same(other.Sites) && Generation==other.Generation && Confirm==other.Confirm && Managed==other.Managed &&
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
        internal delegate int Dispatch(ulong generation,P world,P method,P instance);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int Mapping(ulong generation,P world,P method,P loader,P map,int size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int Update(ulong generation,P world,P method,P handle,int size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int Command(ulong generation,P world,P method,P producer,ulong serial,ulong revision,P entity,int size);

        readonly NativeLaunch launch;
        readonly int owner=Thread.CurrentThread.ManagedThreadId;
        readonly P origin;
        readonly ulong generation;
        readonly Command confirm;
        readonly Dispatch managed,pickables,prepared,finished,run;
        readonly Update unmanaged;
        readonly P entityClass,handleClass,mapClass;
        readonly Mapping mapped;
        readonly NativeCallbackTable table;
        bool retired,reportedConfirmation;
        internal NativeCallbackTable Table {get{return table;}}

        internal NativeCallbacks(NativeLaunch launch,bool host)
        {
            this.launch=launch;
            origin=launch.WorldBinding.Root.Value;
            generation=launch.WorldSequence;
            if(origin==P.Zero || generation==0)throw new InvalidOperationException("Missing callback owner");
            table.Sites=NativeSites.Resolve(host);
            entityClass=Native.Class("Unity.Entities.Entity");
            Native.ValueClass(entityClass);
            confirm=Confirm;
            table.Generation=generation;
            table.Confirm=Marshal.GetFunctionPointerForDelegate(confirm);
            if(host)return;
            handleClass=Native.ParameterClass(table.Sites.Unmanaged,0);
            mapClass=Native.ParameterClass(table.Sites.Mapped,0);
            Native.ValueClass(handleClass);
            Native.ValueClass(mapClass);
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

        // Bind only the already rooted delegate for this launch. A producer
        // cannot supply a function pointer or select a different signature.
        internal Delegate Handler(NativeHookPoint point)
        {
            if(retired || owner!=Thread.CurrentThread.ManagedThreadId)
                throw new InvalidOperationException("Expired callback binding");
            switch(point)
            {
                case NativeHookPoint.BeforeRunGame:return run;
                case NativeHookPoint.BeforeManaged:return managed;
                case NativeHookPoint.BeforeUnmanaged:return unmanaged;
                case NativeHookPoint.BeforePickables:return pickables;
                case NativeHookPoint.AfterNavigations:return mapped;
                case NativeHookPoint.AfterPrepare:return prepared;
                case NativeHookPoint.AfterWorldLoaded:return finished;
                case NativeHookPoint.Confirm:return confirm;
                default:throw new InvalidOperationException("Unknown native callback");
            }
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

        int Managed(ulong id,P world,P method,P system)
        {
            if(!Current(id,world) || method!=table.Sites.Managed)return 0;
            try {return launch.BeforeReplicaManaged(world,system)?1:0;}
            catch(Exception ex){return Fail("managed",ex);}
        }
        int Unmanaged(ulong id,P world,P method,P handle,int size)
        {
            if(!Current(id,world) || method!=table.Sites.Unmanaged)return 0;
            try
            {
                using(var box=Native.BoxLocalArgument(handleClass,handle,size))
                    return launch.BeforeReplicaUnmanaged(world,box.Value)?1:0;
            }
            catch(Exception ex){return Fail("unmanaged",ex);}
        }
        int Run(ulong id,P world,P method,P loader)
        {
            if(!Current(id,world) || method!=table.Sites.RunGame)return 0;
            try {return launch.BeforeReplicaRunGame(world,loader)?1:0;}
            catch(Exception ex){return Fail("run",ex);}
        }

        int Pickables(ulong id,P world,P method,P loader)
        {
            if(!Current(id,world) || method!=table.Sites.Pickables || !launch.InLoaderWindow)return 0;
            try {launch.Loader.BeforeLoadPickableResources(loader);return 1;}
            catch(Exception ex){return Fail("pickables",ex);}
        }
        int Mapped(ulong id,P world,P method,P loader,P map,int size)
        {
            if(!Current(id,world) || method!=table.Sites.Mapped || !launch.InLoaderWindow)return 0;
            try
            {
                using(var box=Native.BoxLocalArgument(mapClass,map,size))
                    launch.Loader.AfterLoadNavigations(loader,box.Value);
                return 1;
            }
            catch(Exception ex){return Fail("mapping",ex);}
        }
        int Prepared(ulong id,P world,P method,P loader)
        {
            if(!Current(id,world) || method!=table.Sites.Prepared || !launch.InLoaderWindow)return 0;
            try {launch.Loader.AfterPrepareSystems(loader);return 1;}
            catch(Exception ex){return Fail("prepare",ex);}
        }
        int Finished(ulong id,P world,P method,P loader)
        {
            if(!Current(id,world) || method!=table.Sites.Finished || !launch.InLoaderWindow)return 0;
            try {launch.Loader.AfterWorldLoadingFinished(loader);return 1;}
            catch(Exception ex){return Fail("finished",ex);}
        }

        // Only final, exclusively owned, job-free events whose data is on
        // the command, selection, formation or the current single preview.
        // Do not infer a farm layout or section route from one ground click.
        int Confirm(ulong id,P world,P method,P producer,ulong serial,ulong revision,P entity,int size)
        {
            if(!Current(id,world) || method!=table.Sites.Input || entity==P.Zero || serial==0)return 0;
            try
            {
                // Reject the wrong producer before reading its borrowed Entity.
                if(!launch.AcceptsOriginalInput(producer))return 0;
                using(var box=Native.BoxLocalArgument(entityClass,entity,size))
                {
                    if(launch.ConsumeConfirmed(world,serial,revision,box.Value,null,null,false,true,producer)!=
                        NativeLaunch.Confirmation.Queued)return 0;
                    if(!reportedConfirmation)
                    {
                        reportedConfirmation=true;
                        launch.Report("original-input-queued");
                    }
                    return 1;
                }
            }
            catch(Exception ex){return Fail("confirmation",ex);}
        }
    }
}
