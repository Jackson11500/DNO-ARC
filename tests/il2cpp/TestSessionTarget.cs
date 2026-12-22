using System;
using System.Collections.Generic;
using System.Linq;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;
using Node=DnoCoop.Il2Cpp.WorldContract.Node;

namespace DnoCoop.Il2Cpp
{
    // In-memory native field sink. The real reader must populate these
    // records before the writer can regenerate the guest's MessagePack.
    internal static class NativeRecordTarget
    {
        static readonly Dictionary<P,object> heap=new Dictionary<P,object>();
        internal static P Store(object value)
        {
            P key=(P)(20000+heap.Count);
            heap.Add(key,value);
            return key;
        }
        static object Lookup(P key){return key==P.Zero?null:heap[key];}
        internal static N.Ref Record(Node node)
        {
            if(node!=WorldContract.Root)return new N.Ref(Store(new object[node.Count]));
            bool admitted=N.Active.Match==null?N.Active.Validated==1:
                ((NativeMapWorld)N.Active.Match.Launch.Game).CanBuildReplica;
            if(N.Active.Host || !admitted || !N.Active.Replica.IsolatedAtBoundary)
                throw new Exception("unsafe materialization");
            heap.Clear();
            heap.Add((P)3,new object[node.Count]);
            return new N.Ref((P)3);
        }
        internal static void Assign(P owner,Node node,WorldContract.Field field,P value)
        {
            if(node[field.Key]!=field)throw new Exception("foreign field");
            ((object[])heap[owner])[field.Key]=Lookup(value);
        }
        internal static N.Ref Collection(Node owner,WorldContract.Field field,int count)
        {return new N.Ref(Store(new object[count]));}
        internal static N.Ref Grid(Node owner,WorldContract.Field field,Array data)
        {return new N.Ref(Store(data.Cast<object>().ToArray()));}
        internal static void Append(P collection,Node type,int index,P value)
        {((object[])heap[collection])[index]=Lookup(value);}
        internal static byte[] Write(P root)
        {
            if(root!=(P)3 || N.Active.Host || !N.Active.Replica.IsolatedAtBoundary)
                throw new Exception("unprotected rewrite");
            ++N.Active.Readbacks;
            var after=WorldEnvelope.Unpack(TestSessionMap.Frame((object[])heap[root]));
            heap.Clear();
            if(N.Active.DropIsolation)N.Active.World.ManagedHookReady=false;
            if(N.Active.Partial)Array.Resize(ref after,after.Length-1);
            return after;
        }
    }
    internal static partial class Native
    {
        internal static P EmptyBox(P type)
        {
            if(type==(P)SessionCapture.Map)return type;
            if(!Active.Host && (int)type>=30 && (int)type<=35)
            {
                Active.HudTemp=new int[4];
                return (P)((int)type+840);
            }
            if(!Active.Host && type==(P)40)return (P)876;
            if(type==(P)2800 && Active.JobOpen)return (P)2806;
            if(type==(P)2802 && Active.Allocated)return (P)2802;
            if(type==(P)178 && Active.Allocated)return (P)2813;
            if(type==(P)63 && Active.Allocated)return (P)(Active.Processed?2808:Active.HasPoint?2811:2807);
            if(type==(P)87)return (P)187;
            if(type==(P)191 && Active.Host && Active.JobOpen)return (P)193;
            if(type==(P)188)return (P)188;
            if(type==(P)189 && Active.Host){Active.GroupAttached=false;return (P)189;}
            if(type!=(P)96)throw new Exception("unexpected empty value");
            return NativeRecordTarget.Store(new byte[]{0xc4,0});
        }
        internal static P StringValue(string value){return NativeRecordTarget.Store(value);}
    }
    // The session fixture contains only these scalar cases. The atom and
    // record suites separately compile the production enum and boxing code.
    internal static class NativeSaveAtom
    {
        internal static bool ValidInteger(string type,int value)
        {
            if(type=="Utility.EnumsStorage.UnitQueueCommandType")return value>=0 && value<=8;
            if(type=="Utility.EnumsStorage.UnitSkillType")return value==0 || value==2;
            return type=="System.Int32" || value==0 || value==1;
        }
        static N.Ref Box(object value){return new N.Ref(NativeRecordTarget.Store(value));}
        internal static N.Ref BoxInteger(string type,int n){return Box(n);}
        internal static N.Ref BoxBoolean(bool b){return Box(b);}
        internal static N.Ref BoxSingle(float f){return Box(f);}
        internal static N.Ref BoxCustom(int code,object value){return Box(value);}
    }
}
