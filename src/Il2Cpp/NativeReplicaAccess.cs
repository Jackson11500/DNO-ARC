using System;
using System.Collections.Generic;
using System.Threading;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static unsafe partial class Native
    {
        // Only accept the typed pointer wrapper produced by a checked ECS
        // resolver. Do not interpret an IntPtr, boxed copy or a guessed offset
        // as a live SystemState. No native address survives the accessor.
        internal sealed class ReplicaState
        {
            const string S="Unity.Entities.SystemState", H="Unity.Entities.SystemHandle",
                U="Unity.Entities.WorldUnmanaged", Wrapper="System.Reflection.Pointer";
            readonly P resolve,world,handle,managed,get,set;

            internal ReplicaState()
            {
                P state=Class(S);
                ValueClass(state);
                resolve=ExactMethod(Class(U),"ResolveSystemStateChecked",false,S+"*",H);
                world=ExactMethod(state,"get_World",false,"Unity.Entities.World");
                handle=ExactMethod(state,"get_SystemHandle",false,H);
                managed=ExactMethod(state,"get_ManagedSystem",false,"Unity.Entities.ComponentSystemBase");
                get=ExactMethod(state,"get_Enabled",false,"System.Boolean");
                set=ExactMethod(state,"set_Enabled",false,"System.Void","System.Boolean");
                if(FieldShape(Wrapper,"_ptr")!="System.Void*" || FieldShape(Wrapper,"_ptrType")!="System.Type")
                    throw new InvalidOperationException("Unverified ECS state pointer");
            }

            static P Run(P method,P owner,P* args)
            {
                P error;
                P result=il2cpp_runtime_invoke(method,owner,args,out error);
                if(error!=P.Zero)throw new InvalidOperationException("Unmanaged ECS access failed");
                return result;
            }

            P Resolve(P uw,P id)
            {
                P argument=Unbox(id);
                using(var box=new Ref(ExactObject(Run(resolve,Unbox(uw),&argument),Class(Wrapper))))
                {
                    P type=Field(box.Value,"_ptrType");
                    if(type==P.Zero || !Bool(Call(type,"get_IsPointer")) ||
                        Call(type,"GetElementType")!=TypeOf(S))
                        throw new InvalidOperationException("Unverified ECS state pointer");
                    P address=StatePointer(box.Value);
                    if(address==P.Zero)throw new InvalidOperationException("Unverified ECS state pointer");
                    return address;
                }
            }

            void Identity(P state,P root,ulong key)
            {
                if(Run(world,state,null)!=root || Run(managed,state,null)!=P.Zero)
                    throw new InvalidOperationException("Unmanaged ECS identity changed");
                using(var current=new Ref(ExactObject(Run(handle,state,null),Class(H))))
                    if(ReadUInt64(ValueCall(current.Value,"ToUlong"))!=key)
                        throw new InvalidOperationException("Unmanaged ECS identity changed");
            }

            internal bool Access(P root,P uw,P id,ulong key,bool? target,Action guard)
            {
                guard();
                P state=Resolve(uw,id);
                Identity(state,root,key);
                guard();
                if(Resolve(uw,id)!=state)throw new InvalidOperationException("Unmanaged ECS identity changed");
                guard();
                if(target.HasValue)
                {
                    byte value=(byte)(target.Value?1:0);
                    P argument=(P)(&value);
                    Run(set,state,&argument);
                    guard();
                    if(Resolve(uw,id)!=state)throw new InvalidOperationException("Unmanaged ECS identity changed");
                    Identity(state,root,key);
                }
                bool result=Bool(ExactObject(Run(get,state,null),Class("System.Boolean")));
                guard();
                if(Resolve(uw,id)!=state)throw new InvalidOperationException("Unmanaged ECS identity changed");
                Identity(state,root,key);
                if(target.HasValue && result!=target.Value)throw new InvalidOperationException("Unmanaged ECS write ignored");
                return result;
            }
        }

        // Invoke the exact non-virtual base methods, even if a game subclass
        // hides a property with a method of the same name and argument count.
        internal sealed class ReplicaComponent
        {
            readonly P type, world, handle, get, set;
            internal ReplicaComponent()
            {
                type = Class("Unity.Entities.ComponentSystemBase");
                world = ExactMethod(type,"get_World",false,"Unity.Entities.World");
                handle = ExactMethod(type,"get_SystemHandle",false,"Unity.Entities.SystemHandle");
                get = ExactMethod(type,"get_Enabled",false,"System.Boolean");
                set = ExactMethod(type,"set_Enabled",false,"System.Void","System.Boolean");
            }
            P Invoke(P obj, P method, P* args)
            {
                if (il2cpp_class_is_assignable_from(type,ObjectClass(obj)) == 0)
                    throw new InvalidOperationException("Not a managed ECS system");
                P error;
                P value = il2cpp_runtime_invoke(method,obj,args,out error);
                if (error != P.Zero) throw new InvalidOperationException("Managed ECS access failed");
                return value;
            }
            internal P World(P obj) { return Invoke(obj,world,null); }
            internal P Handle(P obj) { return Invoke(obj,handle,null); }
            internal bool Read(P obj) { return Bool(Invoke(obj,get,null)); }
            internal void Write(P obj, bool enabled)
            {
                byte value = (byte)(enabled ? 1 : 0);
                P arg = (P)(&value);
                Invoke(obj,set,&arg);
            }
        }
    }

    // One adapter per committed replica. The caller owns the World binding
    // and keeps both hooks installed until ReplicaGuard.Restore completes.
    internal sealed class NativeReplicaAccess : IReplicaWorld
    {
        const string W = "Unity.Entities.World", U = "Unity.Entities.WorldUnmanaged";
        const string M = "Unity.Entities.EntityManager", H = "Unity.Entities.SystemHandle";
        const string Menu = "UI.MainMenuScripts.MainMenu";
        const string List = W + "/NoAllocReadOnlyCollection`1<Unity.Entities.ComponentSystemBase>";
        readonly int owner = Thread.CurrentThread.ManagedThreadId;
        readonly NativeWorldBinding binding;
        readonly IReplicaAccessFence fence;
        readonly IUnmanagedReplicaAccess unmanaged;
        readonly NativeSystems reader;
        readonly N.ReplicaComponent component;
        N.ReplicaState native;
        readonly P listType;
        sealed class Entry
        {
            internal ReplicaSystem System;
            internal int Index = -1;
            internal bool? Original;
            internal bool Suppressed, Previous;
            internal ulong Written;
        }
        Dictionary<ulong,Entry> entries;
        ReplicaSystem[] rows;
        int managed, revision, inventoryVersion;
        ulong boundary, pass;
        bool busy, restoring, prepared, failedWrite;

        static void Require(bool value)
        {
            if (!value) throw new InvalidOperationException("Invalid replica access or isolation boundary");
        }

        internal NativeReplicaAccess(NativeWorldBinding binding, IReplicaAccessFence fence, IUnmanagedReplicaAccess unmanaged)
        {
            Require(binding != null && binding.Matches() && binding.Generation != 0 &&
                fence != null && fence.Binding == binding && unmanaged != null && unmanaged.Binding == binding);
            this.binding = binding;
            this.fence = fence;
            this.unmanaged = unmanaged;
            reader = new NativeSystems();
            component = new N.ReplicaComponent();
            listType = N.ReturnClass(N.ExactMethod(N.Class(W),"get_Systems",false,List));
            N.ExactMethod(N.Class(W),"get_EntityManager",false,M);
            N.ExactMethod(N.Class(M),"get_World",false,W);
            N.ExactMethod(N.Class(M),"CompleteAllTrackedJobs",false,"System.Void");
            N.ExactMethod(N.Class(Menu),"get_Instance",true,Menu);
            N.ExactMethod(N.Class("UnityEngine.Object"),"CurrentThreadIsMainThread",true,"System.Boolean");
            N.ExactMethod(N.Class("UnityEngine.Object"),"op_Implicit",true,"System.Boolean","UnityEngine.Object");
            Require(N.FieldShape(Menu,"inGame") == "System.Boolean" && N.FieldShape(Menu,"inMapEditor") == "System.Boolean");
        }

        public bool IsMainThread { get { return Thread.CurrentThread.ManagedThreadId == owner &&
            N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")); } }
        public bool AtBoundary { get { return IsMainThread && fence.Binding == binding && fence.BoundaryId != 0; } }
        public bool IsReplica { get { return fence.Binding == binding && fence.IsReplica; } }
        public bool IsCreated { get { return binding.Matches(); } }
        public bool ManagedHookReady { get { return fence.Binding == binding && fence.ManagedHookReady; } }
        public bool UnmanagedHookReady { get { return unmanaged.Binding == binding && unmanaged.HookReady; } }
        public bool InputFiltered { get { return fence.Binding == binding && fence.InputFiltered; } }
        public ulong SequenceNumber { get { return binding.Generation; } }
        public int Version { get { Require(IsCreated); return N.Int(N.Call(binding.Root.Value,"get_Version")); } }

        void Check()
        {
            Require(IsMainThread && IsReplica && ManagedHookReady && UnmanagedHookReady && InputFiltered &&
                boundary != 0 && fence.BoundaryId == boundary && fence.Unloaded(SequenceNumber) == restoring &&
                Version == revision);
            if (!restoring) CheckGame();
        }
        void CheckGame()
        {
            P menu = N.Static(Menu,"get_Instance");
            // The original menu may die when its scene is replaced. A
            // living menu or editor always takes precedence over old pins.
            if(N.Alive(menu))
                Require(N.Bool(N.Field(menu,"inGame")) && !N.Bool(N.Field(menu,"inMapEditor")));
            else
                Require(fence.OwnsMappedGame(SequenceNumber));
        }
        void Prepared()
        {
            Require(!busy && prepared);
            Check();
        }
        public int ManagedCount { get { Prepared(); return managed; } }
        public int UnmanagedCount { get { Prepared(); return rows.Length - managed; } }
        public ReplicaSystem[] Snapshot() { Prepared(); return (ReplicaSystem[])rows.Clone(); }

        internal N.Ref ResolveHandle(ReplicaSystem system,int version,ulong callback)
        {
            Require(busy && prepared && callback==boundary && version==revision);
            Check();
            var result=reader.ResolveUnmanaged(binding,system,version);
            try { Check(); return result; }
            catch { result.Dispose(); throw; }
        }

        static unsafe P Item(P list, int index) { return N.ValueCall(list,"get_Item",(P)(&index)); }
        N.Ref Systems() { return new N.Ref(N.ExactObject(N.Call(binding.Root.Value,"get_Systems"),listType)); }

        void Inventory()
        {
            var snapshot = reader.Snapshot(binding.Root,binding.RawSequence,SequenceNumber,revision);
            Check();
            var next = new Dictionary<ulong,Entry>(snapshot.Length);
            int count = 0;
            foreach (var row in snapshot)
            {
                Entry entry;
                if (entries != null && entries.TryGetValue(row.Handle,out entry))
                    Require(entry.System.Same(row));
                else
                {
                    Require(entries == null || revision != inventoryVersion);
                    entry = new Entry { System = row };
                }
                next.Add(row.Handle,entry);
                entry.Index = -1;
                if (row.Managed) ++count;
            }
            Require(entries == null || revision != inventoryVersion || entries.Count == next.Count);
            // The order returned by GetAllSystems is not an index into
            // World.Systems. Store only a checked index, never a live pointer.
            using (var list = Systems())
            {
                Require(N.Int(N.ValueCall(list.Value,"get_Count")) == count);
                for (int i = 0; i < count; ++i)
                {
                    P obj = Item(list.Value,i);
                    Require(component.World(obj) == binding.Root.Value);
                    using (var handle = new N.Ref(N.ExactObject(component.Handle(obj),N.Class(H))))
                    {
                        var entry = next[N.ReadUInt64(N.ValueCall(handle.Value,"ToUlong"))];
                        Require(entry.System.Managed && entry.Index < 0);
                        entry.Index = i;
                    }
                }
            }
            Check();
            entries = next;
            rows = snapshot;
            managed = count;
            inventoryVersion = revision;
        }

        public void CompleteAllTrackedJobs()
        {
            Require(IsMainThread && !busy);
            busy = true;
            prepared = false;
            try
            {
                ulong current = fence.BoundaryId;
                Require(current != 0 && current >= boundary);
                boundary = current;
                revision = Version;
                restoring = fence.Unloaded(SequenceNumber);
                Require(!restoring || rows != null);
                Check();
                P world = binding.Root.Value;
                using (var manager = new N.Ref(N.ExactObject(N.Call(world,"get_EntityManager"),N.Class(M))))
                {
                    Require(N.ValueCall(manager.Value,"get_World") == world);
                    Check();
                    N.ValueCall(manager.Value,"CompleteAllTrackedJobs");
                    Check();
                    Require(N.ValueCall(manager.Value,"get_World") == world);
                }
                Inventory();
                pass = checked(pass + 1);
                failedWrite = false;
                prepared = true;
            }
            finally { busy = false; }
        }

        // Presentation executes between the root's before/after callbacks.
        // It must identify an already inventoried system without opening a
        // mutation boundary, draining jobs or refreshing the inventory.
        void DisplayFence()
        {
            Require(IsMainThread && busy && prepared && entries!=null && !restoring && !failedWrite &&
                fence.BoundaryId==0 && IsReplica && IsCreated && ManagedHookReady && UnmanagedHookReady &&
                InputFiltered && !fence.Unloaded(SequenceNumber) && revision==inventoryVersion && Version==revision);
            CheckGame();
        }

        void VerifyOrigin(bool display)
        {
            if(display)DisplayFence();
            else Check();
        }

        internal ReplicaSystem IdentifyUpdate(P origin,P value,bool managedSystem)
        {
            Require(IsMainThread && !busy && value!=P.Zero && origin==binding.Root.Value);
            busy=true;
            try
            {
                DisplayFence();
                using(var source=new N.Ref(value))
                using(var uw=new N.Ref(N.ExactObject(N.Call(origin,"get_Unmanaged"),N.Class(U))))
                using(var handle=new N.Ref(N.ExactObject(managedSystem?component.Handle(source.Value):source.Value,N.Class(H))))
                {
                    ulong id=N.ReadUInt64(N.ValueCall(handle.Value,"ToUlong"));
                    Entry entry;
                    Require(entries.TryGetValue(id,out entry) && entry.System.World==SequenceNumber &&
                        entry.System.Managed==managedSystem);
                    if(managedSystem)
                    {
                        using(var list=Systems())
                            Require(entry.Index>=0 && entry.Index<managed &&
                                N.Int(N.ValueCall(list.Value,"get_Count"))==managed && Item(list.Value,entry.Index)==source.Value);
                    }
                    Verify(entry.System,uw.Value,handle.Value,managedSystem?source.Value:P.Zero,true);
                    return entry.System;
                }
            }
            finally { busy=false; }
        }

        void Verify(ReplicaSystem system, P uw, P id, P obj,bool display=false)
        {
            VerifyOrigin(display);
            N.ExactObject(id,N.Class(H));
            Require(N.Bool(N.ValueCall(uw,"get_IsCreated")) &&
                N.ReadUInt64(N.ValueCall(uw,"get_SequenceNumber")) == binding.RawSequence &&
                N.Int(N.ValueCall(uw,"get_Version")) == revision &&
                N.Bool(N.ValueCall(uw,"IsSystemValid",N.Unbox(id))) &&
                N.ReadUInt64(N.ValueCall(id,"ToUlong")) == system.Handle);
            using (var type = new N.Ref(N.ValueCall(uw,"GetTypeOfSystem",N.Unbox(id))))
            {
                if (system.Managed)
                {
                    Require(component.World(obj) == binding.Root.Value && N.Call(obj,"GetType") == type.Value);
                    using (var current = new N.Ref(N.ExactObject(component.Handle(obj),N.Class(H))))
                        Require(N.ReadUInt64(N.ValueCall(current.Value,"ToUlong")) == system.Handle);
                }
                string name = N.Text(N.Call(type.Value,"get_FullName"));
                string assembly = N.Text(N.Call(N.Call(type.Value,"get_Assembly"),"get_FullName"));
                Require(name.Replace('+','/') == system.FullName && assembly.Split(',')[0] == system.Assembly);
            }
            VerifyOrigin(display);
        }

        bool UnmanagedState(ReplicaSystem system,P uw,N.Ref handle,bool? target)
        {
            if(native==null)native=new N.ReplicaState();
            return native.Access(binding.Root.Value,uw,handle.Value,system.Handle,target,delegate
            {
                Require(busy && prepared && !system.Managed && system.World==SequenceNumber && binding.Matches());
                unmanaged.VerifyBoundary(system,revision,boundary);
                Verify(system,uw,handle.Value,P.Zero);
            });
        }

        ulong transformHandle,transformBoundary;
        bool updatingTransforms,transformAdmitted,transformFault,updateChecked;

        // SystemHandle.Update receives WorldUnmanaged by value. Dispatch
        // just this existing enabled system. No group or enable-bit changes.
        internal void RefreshTransforms(ReplicaSystem system)
        {
            Require(IsMainThread && !busy && !transformFault && !restoring && !system.Managed &&
                system.Assembly=="Unity.Transforms" && system.FullName=="Unity.Transforms.LocalToWorldSystem" &&
                ReplicaGuard.InPolicy(system) && boundary>transformBoundary);
            Access(system,null,true);
        }

        internal bool AdmitTransform(P world,P handle)
        {
            if(Thread.CurrentThread.ManagedThreadId!=owner || !updatingTransforms || transformFault)return false;
            try
            {
                Require(busy && !transformAdmitted && world==binding.Root.Value &&
                    boundary==transformBoundary && handle!=P.Zero);
                Check();
                N.ExactObject(handle,N.Class(H));
                Require(N.ReadUInt64(N.ValueCall(handle,"ToUlong"))==transformHandle);
                transformAdmitted=true;
                return true;
            }
            catch {transformFault=true;return false;}
        }

        void RunTransforms(ReplicaSystem system,P uw,P handle)
        {
            if(!updateChecked)
            {
                N.ExactMethod(N.Class(H),"Update",false,"System.Void",U);
                updateChecked=true;
            }
            Verify(system,uw,handle,P.Zero);
            transformHandle=system.Handle;
            transformBoundary=boundary;
            transformAdmitted=false;
            updatingTransforms=true;
            try {N.ValueCall(handle,"Update",N.Unbox(uw));}
            finally {updatingTransforms=false;transformHandle=0;}
            Require(transformAdmitted && !transformFault);
            Verify(system,uw,handle,P.Zero);
        }

        P inputInstance;
        ulong inputBoundary;
        int inputStage;
        ulong uiBoundary;
        bool refreshingUi;
        bool inputAdmitted,inputFault,inputChecked;
        internal bool InsideInput
        {
            get {return Thread.CurrentThread.ManagedThreadId==owner && !refreshingUi && busy && inputInstance!=P.Zero &&
                inputAdmitted && !inputFault && boundary==inputBoundary;}
        }

        // The raw input and selection systems also run inside the fenced
        // chain. Only the middle UIInputHandler may transfer an event.
        internal bool OwnsConfirmation(P producer)
        {
            return InsideInput && inputStage==1 && producer==inputInstance;
        }

        internal bool AdmitInput(P origin,P instance)
        {
            if(Thread.CurrentThread.ManagedThreadId!=owner || inputInstance==P.Zero || inputFault)return false;
            try
            {
                Require(busy && !inputAdmitted && boundary==(refreshingUi?uiBoundary:inputBoundary) && instance==inputInstance &&
                    origin==binding.Root.Value && component.World(instance)==origin);
                Check();
                inputAdmitted=true;
                return true;
            }
            catch {inputFault=true;return false;}
        }

        internal bool UpdateInput(ReplicaSystem system)
        {
            int stage=ReplicaGuard.InputStage(system);
            Require(IsMainThread && !busy && !inputFault && !restoring && stage>=0 && boundary>uiBoundary &&
                ReplicaGuard.InPolicy(system) && (boundary>inputBoundary?stage==0:
                    boundary==inputBoundary && stage==inputStage+1));
            inputBoundary=boundary;
            inputStage=stage;
            try {return Access(system,null,false,true);}
            catch {inputFault=true;throw;}
        }

        // The original HUD consumes the completed local state. It must
        // never acquire the input producer's confirmation window.
        internal bool RefreshUi(ReplicaSystem system)
        {
            Require(IsMainThread && !busy && !inputFault && !restoring && !refreshingUi &&
                system.Managed && system.Assembly=="DNO.Main" &&
                system.FullName=="Systems.GameStateSystems.UIUpdateHandler" &&
                ReplicaGuard.InPolicy(system) && boundary>uiBoundary);
            uiBoundary=boundary;
            refreshingUi=true;
            try {return Access(system,null,false,true);}
            catch {inputFault=true;throw;}
            finally {refreshingUi=false;}
        }

        void RunInput(ReplicaSystem system,P uw,P id,P instance)
        {
            if(!inputChecked)
            {
                N.ExactMethod(N.Class("Unity.Entities.SystemBase"),"Update",false,"System.Void");
                inputChecked=true;
            }
            inputAdmitted=false;
            inputInstance=instance;
            try {N.Call(instance,"Update");}
            finally {inputInstance=P.Zero;}
            Require(inputAdmitted && !inputFault);
            Verify(system,uw,id,instance);
        }

        bool Access(ReplicaSystem system, bool? target,bool transforms=false,bool input=false)
        {
            Prepared();
            busy = true;
            bool reading = false;
            try
            {
                Entry entry;
                Require(entries.TryGetValue(system.Handle,out entry) && entry.System.Same(system) &&
                    (!target.HasValue || !ReplicaGuard.InPolicy(system)));
                reading = true;
                using (var uw = new N.Ref(N.ExactObject(N.Call(binding.Root.Value,"get_Unmanaged"),N.Class(U))))
                using (var list = system.Managed ? Systems() : null)
                {
                    if (system.Managed) Require(entry.Index >= 0 && entry.Index < managed &&
                        N.Int(N.ValueCall(list.Value,"get_Count")) == managed);
                    using (var obj = system.Managed ? new N.Ref(Item(list.Value,entry.Index)) : null)
                    using (var handle = system.Managed ? new N.Ref(component.Handle(obj.Value)) :
                        unmanaged.Resolve(system,revision,boundary))
                    {
                        Require(handle != null);
                        P instance = system.Managed ? obj.Value : P.Zero;
                        Verify(system,uw.Value,handle.Value,instance);
                        bool enabled = system.Managed ? component.Read(instance) :
                            UnmanagedState(system,uw.Value,handle,null);
                        Verify(system,uw.Value,handle.Value,instance);
                        if (!restoring && !entry.Original.HasValue) entry.Original = enabled;
                        if(input)
                        {
                            Require(!target.HasValue && !transforms && !restoring && !failedWrite && system.Managed);
                            if(enabled)RunInput(system,uw.Value,handle.Value,instance);
                            return enabled;
                        }
                        if(transforms)
                        {
                            Require(!target.HasValue && !restoring && !failedWrite && enabled && !system.Managed);
                            RunTransforms(system,uw.Value,handle.Value);
                            return true;
                        }
                        if (!target.HasValue || target.Value == enabled) return enabled;
                        reading = false;
                        // Restore only recorded state under a confirmed unload,
                        // or roll back an attempted write in this exact pass.
                        if (failedWrite)
                            Require(entry.Written == pass && entry.Previous == target.Value);
                        else
                        {
                            Require(restoring ? entry.Original == target.Value &&
                                (!target.Value || entry.Suppressed) : !target.Value);
                            entry.Written = pass;
                            entry.Previous = enabled;
                        }
                        try
                        {
                            if (!target.Value) entry.Suppressed = true;
                            if (system.Managed) component.Write(instance,target.Value);
                            else UnmanagedState(system,uw.Value,handle,target.Value);
                            Verify(system,uw.Value,handle.Value,instance);
                            bool applied = system.Managed ? component.Read(instance) :
                                UnmanagedState(system,uw.Value,handle,null);
                            Require(applied == target.Value);
                            Verify(system,uw.Value,handle.Value,instance);
                            if (failedWrite) entry.Written = 0;
                        }
                        catch { failedWrite = true; throw; }
                        return target.Value;
                    }
                }
            }
            // A later read may fail after earlier setters succeeded. The
            // guard can undo only those setters, still under this fence.
            catch { if (reading) failedWrite = true; throw; }
            finally { busy = false; }
        }

        public bool ReadEnabled(ReplicaSystem system) { return Access(system,null); }
        public void WriteEnabled(ReplicaSystem system, bool enabled) { Access(system,enabled); }
    }
}
