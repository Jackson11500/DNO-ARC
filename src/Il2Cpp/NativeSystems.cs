using System;
using System.Collections.Generic;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Inventory only. An inventory is never permission to run a guest world.
    // Use public World collections rather than offsets into SystemState.
    internal sealed class NativeSystems
    {
        const string W = "Unity.Entities.World", U = "Unity.Entities.WorldUnmanaged";
        const string H = "Unity.Entities.SystemHandle", B = "Unity.Entities.ComponentSystemBase";
        const string A = "Unity.Collections.AllocatorManager/AllocatorHandle";
        const string List = W + "/NoAllocReadOnlyCollection`1<" + B + ">";
        const string Handles = "Unity.Collections.NativeArray`1<" + H + ">";
        const int MaxSystems = 16384;
        readonly P list, array, handle, unmanaged, allocator;

        internal NativeSystems()
        {
            P world=N.Class(W);
            unmanaged=N.Class(U);
            handle=N.Class(H);
            list=N.ReturnClass(N.ExactMethod(world,"get_Systems",false,List));
            array=N.ReturnClass(N.ExactMethod(unmanaged,"GetAllSystems",false,Handles,A));
            allocator=N.ParameterClass(N.ExactMethod(unmanaged,"GetAllUnmanagedSystems",false,Handles,A),0);
            foreach(P type in new[]{unmanaged, list, array, handle, allocator}) N.ValueClass(type);
            N.ExactMethod(world,"get_DefaultGameObjectInjectionWorld",true,W);
            N.ExactMethod(world,"get_Unmanaged",false,U);
            N.ExactMethod(world,"get_SequenceNumber",false,"System.UInt64");
            N.ExactMethod(world,"get_Version",false,"System.Int32");
            N.ExactMethod(world,"get_IsCreated",false,"System.Boolean");
            N.ExactMethod(list,"get_Count",false,"System.Int32");
            N.ExactMethod(list,"get_Item",false,B,"System.Int32");
            N.ExactMethod(array,"get_Length",false,"System.Int32");
            N.ExactMethod(array,"get_Item",false,H,"System.Int32");
            N.ExactMethod(array,"Dispose",false,"System.Void");
            N.ExactMethod(unmanaged,"get_IsCreated",false,"System.Boolean");
            N.ExactMethod(unmanaged,"get_SequenceNumber",false,"System.UInt64");
            N.ExactMethod(unmanaged,"get_Version",false,"System.Int32");
            N.ExactMethod(unmanaged,"IsSystemValid",false,"System.Boolean",H);
            N.ExactMethod(unmanaged,"GetTypeOfSystem",false,"System.Type",H);
            N.ExactMethod(N.Class(B),"get_SystemHandle",false,H);
            N.ExactMethod(N.Class(B),"get_World",false,W);
            N.ExactMethod(handle,"ToUlong",false,"System.UInt64");
        }

        static void Require(bool success,string reason)
        {
            if(!success)throw new InvalidOperationException("System inventory: "+reason);
        }

        static int Size(P owner,string method)
        {
            int length=N.Int(N.ValueCall(owner,method));
            Require(length>=0 && length<=MaxSystems,"unexpected count");
            return length;
        }

        static unsafe P Item(P boxed,int index)
        {
            return N.ValueCall(boxed,"get_Item",(P)(&index));
        }

        ulong Identity(P uw,P id)
        {
            N.ExactObject(id,handle);
            Require(N.Bool(N.ValueCall(uw,"IsSystemValid",N.Unbox(id))),"dead system");
            ulong key=N.ReadUInt64(N.ValueCall(id,"ToUlong"));
            Require(key!=0,"empty handle");
            return key;
        }

        void Visit(P uw,P temp,string method,Action<P,ulong> callback)
        {
            P data=N.ExactObject(N.ValueCall(uw,method,N.Unbox(temp)),array);
            N.Ref pin=null;
            try
            {
                pin=new N.Ref(data);
                int count=Size(data,"get_Length");
                for(int i=0;i<count;i++)
                    using(var item=new N.Ref(Item(data,i)))
                        callback(item.Value,Identity(uw,item.Value));
            }
            finally
            {
                try { N.ValueCall(data,"Dispose"); }
                finally { if(pin!=null)pin.Dispose(); }
            }
        }

        internal ReplicaSystem[] Snapshot(P world,ulong sequence,int version)
        {
            Require(sequence!=0,"zero generation outside menu diagnostics");
            return Read(world,sequence,sequence,version,null);
        }

        // The first Unity World may have sequence zero. Borrow its owner's
        // strong reference and stamp every row with the local map generation.
        internal ReplicaSystem[] Snapshot(N.Ref pinnedWorld,ulong nativeSequence,ulong generation,int version)
        {
            Require(generation!=0,"missing local generation");
            Require(pinnedWorld!=null,"missing world reference");
            Require(N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")),"snapshot off main thread");
            return Read(pinnedWorld.Value,nativeSequence,generation,version,pinnedWorld);
        }

        // The caller owns only the boxed handle. It is not a SystemState
        // reference, permission to update or evidence of an installed hook.
        internal N.Ref ResolveUnmanaged(NativeWorldBinding binding,ReplicaSystem expected,int version)
        {
            Require(binding!=null && binding.Matches() && binding.Generation!=0 &&
                expected.World==binding.Generation && expected.Handle!=0 && !expected.Managed,
                "invalid unmanaged request");
            P world=binding.Root.Value;
            N.Ref match=null;
            try
            {
                // Never return early: an alias, missing row or version change
                // later in either collection invalidates the entire result.
                Read(world,binding.RawSequence,binding.Generation,version,binding.Root,(row,id)=>{
                    if(row.Handle!=expected.Handle)return;
                    Require(match==null && row.Same(expected),"unmanaged identity mismatch");
                    match=new N.Ref(id);
                });
                Require(match!=null && binding.Matches(),"missing unmanaged system");
                using(var current=new N.Ref(N.ExactObject(N.Call(world,"get_Unmanaged"),unmanaged)))
                {
                    CheckUnmanaged(current.Value,binding.RawSequence,version,"before resolution");
                    ulong key=Identity(current.Value,match.Value);
                    Require(Describe(current.Value,match.Value,binding.Generation,key,false,P.Zero).Same(expected),
                        "resolved unmanaged identity changed");
                    CheckUnmanaged(current.Value,binding.RawSequence,version,"after resolution");
                }
                Check(world,binding.RawSequence,version,binding.Root,"after resolution");
                N.Ref result=match;
                match=null;
                return result;
            }
            finally { if(match!=null)match.Dispose(); }
        }

        static ReplicaSystem Describe(P uw,P id,ulong generation,ulong key,bool isManaged,P system)
        {
            using(var type=new N.Ref(N.ValueCall(uw,"GetTypeOfSystem",N.Unbox(id))))
            {
                if(isManaged)Require(N.Call(system,"GetType")==type.Value,"wrong managed type");
                string name=N.Text(N.Call(type.Value,"get_FullName"));
                string module=N.Text(N.Call(N.Call(type.Value,"get_Assembly"),"get_FullName"));
                Require(!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(module),"missing system identity");
                return new ReplicaSystem(generation,key,isManaged,module.Split(',')[0],name.Replace('+','/'));
            }
        }

        ReplicaSystem[] Read(P world,ulong nativeSequence,ulong generation,int version,N.Ref pinnedWorld,
            Action<ReplicaSystem,P> onRow=null)
        {
            Check(world,nativeSequence,version,pinnedWorld,"before enumeration");
            var known=new Dictionary<ulong,P>();
            var native=new HashSet<ulong>();
            var result=new List<ReplicaSystem>();
            using(var uw=new N.Ref(N.ExactObject(N.Call(world,"get_Unmanaged"),unmanaged)))
            using(var managed=new N.Ref(N.ExactObject(N.Call(world,"get_Systems"),list)))
            using(var temp=new N.Ref(N.ExactObject(N.StaticField("Unity.Collections.AllocatorManager","Temp"),allocator)))
            {
                CheckUnmanaged(uw.Value,nativeSequence,version,"before enumeration");
                int count=Size(managed.Value,"get_Count");
                for(int i=0;i<count;i++)
                {
                    P system=Item(managed.Value,i);
                    Require(N.Call(system,"get_World")==world,"foreign managed system");
                    using(var id=new N.Ref(N.Call(system,"get_SystemHandle")))
                        known.Add(Identity(uw.Value,id.Value),system);
                }
                Visit(uw.Value,temp.Value,"GetAllUnmanagedSystems",(id,key)=>{
                    Require(!known.ContainsKey(key) && native.Add(key),"ambiguous unmanaged handle");
                });
                Check(world,nativeSequence,version,pinnedWorld,"between passes");
                CheckUnmanaged(uw.Value,nativeSequence,version,"between passes");
                int total=checked(count+native.Count);
                Require(total>0 && total<=MaxSystems,"empty or oversized inventory");
                Visit(uw.Value,temp.Value,"GetAllSystems",(id,key)=>{
                    P system;
                    bool isManaged=known.TryGetValue(key,out system);
                    if(isManaged)known.Remove(key);
                    else Require(native.Remove(key),"unexpected handle");
                    var row=Describe(uw.Value,id,generation,key,isManaged,system);
                    result.Add(row);
                    if(onRow!=null)onRow(row,id);
                });
                Require(known.Count==0 && native.Count==0 && result.Count==total,"incomplete inventory");
            }
            Check(world,nativeSequence,version,pinnedWorld,"after enumeration");
            using(var current=new N.Ref(N.ExactObject(N.Call(world,"get_Unmanaged"),unmanaged)))
                CheckUnmanaged(current.Value,nativeSequence,version,"after enumeration");
            return result.ToArray();
        }

        static void Check(P world,ulong sequence,int version,N.Ref pinnedWorld,string phase)
        {
            Require(N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")),phase+" off main thread");
            Require(world!=P.Zero,phase+" missing world");
            if(pinnedWorld!=null)
                Require(pinnedWorld.Value==world && N.Static(W,"get_DefaultGameObjectInjectionWorld")==world,
                    phase+" default world replaced");
            Require(N.Bool(N.Call(world,"get_IsCreated")),phase+" world disposed");
            ulong current=N.ReadUInt64(N.Call(world,"get_SequenceNumber"));
            Require(current==sequence,phase+" world sequence="+current+" expected="+sequence);
            int revision=N.Int(N.Call(world,"get_Version"));
            Require(revision==version,phase+" world version="+revision+" expected="+version);
        }

        static void CheckUnmanaged(P uw,ulong sequence,int version,string phase)
        {
            Require(N.Bool(N.ValueCall(uw,"get_IsCreated")),phase+" unmanaged world disposed");
            ulong current=N.ReadUInt64(N.ValueCall(uw,"get_SequenceNumber"));
            Require(current==sequence,phase+" unmanaged sequence="+current+" expected="+sequence);
            int revision=N.Int(N.ValueCall(uw,"get_Version"));
            Require(revision==version,phase+" unmanaged version="+revision+" expected="+version);
        }

        internal static void Inspect(Action<string> log)
        {
            string identity="";
            try
            {
                Require(N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")),"inspection off main thread");
                var reader=new NativeSystems();
                P world=N.Static(W,"get_DefaultGameObjectInjectionWorld");
                if(world==P.Zero || !N.Bool(N.Call(world,"get_IsCreated")))
                {
                    log("System inventory contract matched, no menu world ("+
                        (world==P.Zero ? "no default instance" : "not created")+")");
                    return;
                }
                using(var binding=new NativeWorldBinding(world))
                {
                    ulong sequence=binding.RawSequence;
                    int version=N.Int(N.Call(world,"get_Version"));
                    identity=" sequence="+sequence+" version="+version;
                    var rows=reader.Snapshot(binding.Root,sequence,binding.Generation,version);
                    Require(binding.Matches(),"menu world changed after inventory");
                    identity+=" generation="+binding.Generation;
                    int managed=0,eligible=0;
                    foreach(var row in rows)
                    {
                        if(row.Managed)managed++;
                        if(ReplicaGuard.InPolicy(row))eligible++;
                    }
                    log("System inventory (menu): managed="+managed+" unmanaged="+(rows.Length-managed)+
                        " policyMatches="+eligible+identity+"; no updates changed");
                }
            }
            catch(Exception ex)
            {
                log("System inventory unavailable: "+ex.Message+(identity.Length==0?"":" (initial"+identity+")"));
            }
        }
    }
}
