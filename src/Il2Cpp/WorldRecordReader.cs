using System;
using System.IO;
using Node = DnoCoop.Il2Cpp.WorldContract.Node;
using Kind = DnoCoop.Il2Cpp.WorldContract.Kind;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Two separate entry points. Replica construction requires the locked
    // frame, matching directory, explored grid, live isolation and writeback.
    internal sealed class WorldRecordReader
    {
        const int MaxSample = 65536;
        WorldPackLimits.Scanner input;
        bool build,transfer;
        int nodes,records,collections,items,terrain;
        static readonly System.Collections.Generic.HashSet<string> required=
            new System.Collections.Generic.HashSet<string>(NativeSaveFacts.RequiredArrays,StringComparer.Ordinal);
        Func<bool> isolated;
        internal int Elements { get { return items; } }
        internal int OwnerId = -1, Key = -1, Written, Objects;
        internal string Stage = "initial";

        internal N.Ref RebuildSample(byte[] plain)
        {
            if (Stage!="initial" || plain==null || plain.Length==0 || plain.Length>MaxSample)
                throw new InvalidDataException("Invalid local sample");
            Stage="verify";
            byte[] owned=(byte[])plain.Clone();
            WorldSchemaCheck.VerifyLocalSample(owned);
            return Construct(owned,null);
        }

        // The caller must hold both read locks, and independently validate
        // playability against the local map, settings and game prefabs.
        internal N.Ref RebuildReplica(Stream source,NativeSaveFacts facts,int[] explored,
            Func<bool> fence,Func<P,byte[]> rewrite)
        {
            if(Stage!="initial" || explored==null || fence==null || rewrite==null)
                throw new InvalidDataException("Missing replica contract");
            transfer=true;
            isolated=fence;
            Stage="verify-transfer";
            Guard();
            var owned=WorldTransfer.VerifiedPlain(source,facts,explored);
            Guard();
            return Construct(owned,rewrite);
        }

        void Guard()
        {
            if(transfer && !isolated())throw new InvalidOperationException("Replica fence lost");
        }

        void Measure(byte[] owned)
        {
            Stage="measure";
            input=new WorldPackLimits.Scanner(owned,0,owned.Length);
            using (Read(WorldContract.Root,null,null,1)) input.Finish();
            input=null;
        }

        // Headless pass. Reject over-budget/unsupported values on the host
        // before publishing and again on the receiver before any IL2CPP call.
        internal void CheckCapacity(byte[] verified)
        {
            if(Stage!="initial")throw new InvalidOperationException("World reader already used");
            transfer=true;
            Measure(verified);
        }

        N.Ref Construct(byte[] owned,Func<P,byte[]> rewrite)
        {
            Measure(owned);
            Guard();
            int expected=nodes;
            int expectedRecords=records,expectedItems=items,expectedCollections=collections;
            Stage="construct";
            input=new WorldPackLimits.Scanner(owned,0,owned.Length);
            nodes=records=items=collections=terrain=0;
            build=true;
            var root=Read(WorldContract.Root,null,null,1);
            try
            {
                input.Finish();
                Require(root!=null && nodes==expected && records==expectedRecords &&
                    items==expectedItems && collections==expectedCollections);
                if(transfer)
                {
                    Guard();
                    Stage="rewrite";
                    var after=rewrite(root.Value);
                    Guard();
                    Stage="compare";
                    if(after==null || !owned.AsSpan().SequenceEqual(after))
                        throw new InvalidDataException("Rebuilt map differs from verified world");
                }
                input=null;
                Stage="built";
                return root;
            }
            catch { if(root!=null)root.Dispose();throw; }
        }

        static void Require(bool condition)
        {
            if(!condition) throw new InvalidDataException("Invalid typed world record");
        }

        N.Ref Read(Node node, Node parent, WorldContract.Field field, int depth)
        {
            Require(++nodes<=(transfer?WorldPackLimits.MaxNodes:16384) && depth<=WorldPackLimits.MaxDepth);
            if(transfer && build && (nodes&8191)==0)Guard();
            if ((node.IsClass || node.Kind==Kind.String || node.Kind==Kind.Array ||
                node.Kind==Kind.List || node.Kind==Kind.Nullable) && input.Nil(depth))return null;
            switch(node.Kind)
            {
                case Kind.Record: return Record(node,depth);
                case Kind.Nullable: return Read(node.Element,parent,field,depth);
                case Kind.Array:
                case Kind.List: return Items(node,parent,field,depth);
                case Kind.String:
                    string value=input.String(depth,4096);
                    if(transfer && value.Length!=0)throw new InvalidDataException("Unsupported world text");
                    return build ? new N.Ref(N.StringValue(value)) : null;
                case Kind.Enum:
                case Kind.Scalar:
                    if(node.Name=="System.Single")
                    {
                        float f=input.Single(depth);
                        return build ? NativeSaveAtom.BoxSingle(f) : null;
                    }
                    if(node.Name=="System.Boolean")
                    {
                        bool b=input.Boolean(depth);
                        return build ? NativeSaveAtom.BoxBoolean(b) : null;
                    }
                    int n=input.Integer(depth);
                    Require(NativeSaveAtom.ValidInteger(node.Name,n));
                    return build ? NativeSaveAtom.BoxInteger(node.Name,n) : null;
                case Kind.Opaque:
                    if(node.Formatter==8)
                    {
                        if(transfer)input.BinaryLength(depth,0);
                        else input.EmptyFixedSample(depth);
                        return build ? new N.Ref(N.EmptyBox(N.Class(node.Name))) : null;
                    }
                    object token=Tuple(node.Formatter,depth);
                    return build ? NativeSaveAtom.BoxCustom(node.Formatter,token) : null;
                default: throw new InvalidDataException("Unrecognized local record kind");
            }
        }

        N.Ref Record(Node node,int depth)
        {
            Require(++records<=1000000);
            Require(input.ArrayLength(depth,node.Count)==node.Count);
            OwnerId=node.Id;Key=-1;
            N.Ref record=null;
            try
            {
                if(build)
                {
                    record=NativeRecordTarget.Record(node);
                    ++Objects;
                }
                for(int i=0;i<node.Count;i++)
                {
                    var field=node[i];
                    Require(field.Key==i);
                    OwnerId=node.Id;Key=i;
                    if(transfer && node==WorldContract.Root && required.Contains(field.Name) && input.PeekTag()==0xc0)
                        throw new InvalidDataException("Missing native loader array");
                    // Network input cannot replace local content or inject
                    // a profile, sandbox configuration or mission script.
                    if(transfer && node==WorldContract.Root &&
                        (i==58 || i==74 || i==75 || i==76 || i==77 || i==79) && input.PeekTag()!=0xc0)
                        throw new InvalidDataException("Unsupported world override");
                    using(var item=Read(field.Type,node,field,depth+1))
                    {
                        if(!build)continue;
                        OwnerId=node.Id;Key=i;
                        NativeRecordTarget.Assign(record.Value,node,field,item==null?P.Zero:item.Value);
                        ++Written;
                    }
                }
                return record;
            }
            catch { if(record!=null)record.Dispose();throw; }
        }

        N.Ref Items(Node node,Node parent,WorldContract.Field field,int depth)
        {
            Require(parent!=null && field!=null && field.Type==node);
            int limit=CollectionLimit(parent,field,transfer);
            int count=input.ArrayLength(depth,limit);
            if(transfer && parent==WorldContract.Root && field.Key>=5 && field.Key<=7)
            {
                if(field.Key==5)terrain=count;
                if(terrain==0 || count!=terrain)throw new InvalidDataException("Inconsistent map grid dimensions");
            }
            Require(++collections<=500000 && count<=12582912-items);
            items+=count;
            N.Ref collection=null;
            try
            {
                if(transfer && count>1024 && node.Kind==Kind.Array &&
                    (node.Element.Name=="System.Int32" || node.Element.Name=="System.Single"))
                {
                    bool ints=node.Element.Name=="System.Int32";
                    Require(count<=WorldPackLimits.MaxNodes-nodes);
                    nodes+=count;
                    if(!build)
                    {
                        for(int i=0;i<count;i++)
                            if(ints)input.Integer(depth+1);else input.Single(depth+1);
                        return null;
                    }
                    Guard();
                    if(ints)
                    {
                        var values=new int[count];
                        for(int i=0;i<count;i++)values[i]=input.Integer(depth+1);
                        return NativeRecordTarget.Grid(parent,field,values);
                    }
                    var heights=new float[count];
                    for(int i=0;i<count;i++)heights[i]=input.Single(depth+1);
                    return NativeRecordTarget.Grid(parent,field,heights);
                }
                if(build)collection=NativeRecordTarget.Collection(parent,field,count);
                for(int i=0;i<count;i++)
                {
                    using(var item=Read(node.Element,null,null,depth+1))
                    {
                        if(!build)continue;
                        OwnerId=parent.Id;Key=field.Key;
                        NativeRecordTarget.Append(collection.Value,node,i,item==null?P.Zero:item.Value);
                    }
                }
                return collection;
            }
            catch { if(collection!=null)collection.Dispose();throw; }
        }

        internal static int CollectionLimit(Node owner,WorldContract.Field field,bool world)
        {
            if(!world || owner!=WorldContract.Root)return 4096;
            switch(field.Key)
            {
                case 5:case 6:case 7:case 9:return WorldPackLimits.MaxArrayItems;
                case 41:return 100000;
                case 80:return 128;
                default:return 500000;
            }
        }

        object Tuple(int id,int depth)
        {
            if(id==0)return input.Integer(depth);
            int width;
            switch(id)
            {
                case 1: case 5: width=2;break;
                case 3: case 7: case 10: width=3;break;
                case 2: case 4: case 6: width=4;break;
                case 9: width=1;break;
                default: throw new InvalidDataException("Unsupported custom record");
            }
            Require(input.ArrayLength(depth,width)==width);
            var row=new object[width];
            for(int i=0;i<width;i++)
            {
                switch(id)
                {
                    case 2:row[i]=input.Boolean(depth+1);break;
                    case 5:case 6:case 10:row[i]=input.Integer(depth+1);break;
                    case 7:row[i]=Tuple(1,depth+1);break;
                    case 9:row[i]=Tuple(4,depth+1);break;
                    default:row[i]=input.Single(depth+1);break;
                }
            }
            return row;
        }
    }
}
