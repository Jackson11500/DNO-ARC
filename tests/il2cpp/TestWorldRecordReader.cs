using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;
using Node = DnoCoop.Il2Cpp.WorldContract.Node;
using Kind = DnoCoop.Il2Cpp.WorldContract.Kind;
using Fields = System.Collections.Generic.Dictionary<string,object>;

namespace DnoCoop.Il2Cpp
{
    // NativeSaveAtom is compiled unchanged. Only its IL2CPP calls and the
    // storage used for field assignment are virtual. Object IDs below are
    // local dictionary indices, never IL2CPP handles or memory addresses.
    internal static unsafe partial class Native
    {
        internal sealed class Box
        {
            internal Node Type;
            internal object Data;
            internal int Capacity;
        }

        internal sealed class Injected : Exception {}
        static readonly Dictionary<P,Box> heap = new Dictionary<P,Box>();
        static readonly HashSet<P> pins = new HashSet<P>();
        internal static int Allocations, Calls;
        internal static string Fault;
        internal static Action OnFirstRecord;
        internal static int Live { get { return pins.Count; } }

        internal static void Reset(string fault = null)
        {
            if (Live != 0) throw new Exception("Pin leak before reset");
            Allocations = Calls = 0;
            heap.Clear();
            Fault = fault;
            OnFirstRecord = null;
        }

        internal static void Touch(string site)
        {
            ++Calls;
            if (Fault == site) throw new Injected();
        }

        internal sealed class Ref : IDisposable
        {
            internal P Value { get; private set; }
            internal Ref(P id)
            {
                if (!heap.ContainsKey(id) || !pins.Add(id)) throw new Exception("Invalid pin");
                Value = id;
            }
            public void Dispose()
            {
                if (!pins.Remove(Value)) throw new Exception("Pin released twice");
                Value = P.Zero;
            }
        }

        internal static Box Get(P id)
        {
            if (!pins.Contains(id)) throw new Exception("Access without pin");
            return heap[id];
        }

        internal static P Store(Node node, object value, int capacity = 0)
        {
            Touch("allocate");
            P id = (P)(++Allocations);
            heap.Add(id,new Box { Type=node, Data=value, Capacity=capacity });
            return id;
        }

        internal static P Class(string name)
        {
            Touch("class");
            return name == "System.Enum" ? (P)int.MinValue : (P)(-1 - WorldContract.Get(name).Id);
        }
        static Node Meta(P type) { return WorldContract.Get(-1 - (int)type); }
        static void ValueClass(P type)
        {
            if (Meta(type).IsClass) throw new Exception("Unexpected reference type");
        }
        static P il2cpp_class_get_parent(P type)
        {
            return Meta(type).Kind == Kind.Enum ? Class("System.Enum") : P.Zero;
        }
        static string FieldShape(string type,string name)
        {
            if (type == NativeSaveAtom.Id && name == "value") return "System.Int32";
            if (name != "value__") throw new Exception("Unknown native field");
            return WorldContract.Get(type).Element.Name;
        }
        static P ExactObject(P id,P type)
        {
            if (heap[id].Type != Meta(type)) throw new Exception("Incorrect native box");
            return id;
        }
        internal static P EmptyBox(P type) { return Store(Meta(type),new Fields()); }
        internal static P StringValue(string value) { return Store(WorldContract.Get("System.String"),value); }

        static P il2cpp_value_box(P type,P value)
        {
            Node n = Meta(type);
            string backing = n.Kind == Kind.Enum ? n.Element.Name : n.Name;
            object result;
            switch (backing)
            {
                case "System.Int32": result=*(int*)value; break;
                case "System.Byte": result=(int)*(byte*)value; break;
                case "System.Int16": result=(int)*(short*)value; break;
                case "System.UInt16": result=(int)*(ushort*)value; break;
                case "System.Single": result=*(float*)value; break;
                case "System.Boolean": result=*(byte*)value != 0; break;
                default: throw new Exception("Unrecognized storage");
            }
            return Store(n,result);
        }

        static P ExactMethod(P type,string name,bool isStatic,string result,string parameter)
        {
            if (Meta(type).Name != NativeSaveAtom.Id || name != ".ctor" || isStatic ||
                result != "System.Void" || parameter != "System.Int32") throw new Exception("Unexpected method");
            return type;
        }
        static P ParameterClass(P method,int index) { return Class("System.Int32"); }
        static P Unbox(P id) { Get(id); return id; }
        static P il2cpp_runtime_invoke(P method,P id,P* args,out P error)
        {
            Touch("object-id");
            Get(id).Data = *(int*)args[0];
            error = P.Zero;
            return P.Zero;
        }
        static P Field(P id,string name)
        {
            if (name != "value" || Get(id).Type.Name != NativeSaveAtom.Id) throw new Exception("Unexpected getter");
            return Store(WorldContract.Get("System.Int32"),Get(id).Data);
        }
        static int Int(P id) { return (int)heap[id].Data; }
        static void Put(P parent,string key,object item)
        {
            ((Fields)Get(parent).Data).Add(key,item);
            Touch("put-" + key);
        }
        internal static void PutInt(P parent,string key,int value) { Put(parent,key,value); }
        internal static void PutBool(P parent,string key,bool value) { Put(parent,key,value); }
        internal static void PutFloat(P parent,string key,float value) { Put(parent,key,value); }
        internal static void PutValue(P parent,string key,P value) { Put(parent,key,Get(value).Data); }
    }

    internal static class NativeRecordTarget
    {
        internal static N.Ref Record(Node node)
        {
            N.Touch("record");
            if (node == WorldContract.Root && N.OnFirstRecord != null) N.OnFirstRecord();
            return new N.Ref(N.Store(node,new Fields()));
        }

        static object Value(Node type,P value)
        {
            if (value == P.Zero)
            {
                if (type.IsClass || type.Kind == Kind.String || type.Kind == Kind.Array ||
                    type.Kind == Kind.List || type.Kind == Kind.Nullable) return null;
                throw new Exception("Missing nonnullable value");
            }
            var boxed = N.Get(value);
            if (type.Kind == Kind.Nullable) type = type.Element;
            if (boxed.Type != type) throw new Exception("Wrong field type");
            if (boxed.Data is List<object> && ((List<object>)boxed.Data).Count != boxed.Capacity)
                throw new Exception("Incomplete collection");
            return boxed.Data;
        }

        internal static void Assign(P parent,Node owner,WorldContract.Field field,P value)
        {
            var box = N.Get(parent);
            var fields = (Fields)box.Data;
            if (box.Type != owner || owner[fields.Count] != field) throw new Exception("Out-of-order record");
            fields.Add(field.Name,Value(field.Type,value));
            N.Touch("assign-" + field.Name);
        }

        internal static N.Ref Collection(Node owner,WorldContract.Field field,int count)
        {
            if (owner[field.Key] != field || count < 0 || count > WorldRecordReader.CollectionLimit(owner,field,true))
                throw new Exception("Malformed capacity");
            N.Touch("collection");
            return new N.Ref(N.Store(field.Type,new List<object>(),count));
        }

        internal static N.Ref Grid(Node owner,WorldContract.Field field,Array data)
        {
            N.Touch("grid");
            if(field.Type.Name!=data.GetType().FullName || data.Length<=1024)throw new Exception("Invalid grid");
            return new N.Ref(N.Store(field.Type,data.Cast<object>().ToList(),data.Length));
        }

        internal static void Append(P collection,Node type,int index,P value)
        {
            var target = N.Get(collection);
            var items = (List<object>)target.Data;
            if (target.Type != type || index != items.Count || index >= target.Capacity)
                throw new Exception("Wrong item position");
            items.Add(Value(type.Element,value));
            N.Touch("append-" + type.Kind);
        }
    }

    // Expected values and their MessagePack representation are produced
    // together. No reader, runtime field writer or enum validator is used.
    sealed class Sample
    {
        internal readonly HashSet<Node> Types = new HashSet<Node>();
        internal int Records, Written, LastEnum;
        internal int ArraySize = 3, TextSize, FlagsSize = 1;
        internal bool Sparse;
        internal object Expected;
        readonly List<byte> bytes = new List<byte>();
        int serial;

        internal byte[] Generate()
        {
            Expected = Write(WorldContract.Root);
            return bytes.ToArray();
        }

        void Pair(int number)
        {
            bytes.Add((byte)(number >> 8));
            bytes.Add((byte)(number & 255));
        }
        void Header(int count)
        {
            if (count < 16) bytes.Add((byte)(0x90 + count));
            else { bytes.Add(0xdc); Pair(count); }
        }
        int Integer(int n)
        {
            if (n >= 0 && n <= 127) bytes.Add((byte)n);
            else
            {
                bytes.Add(0xd2);
                Pair((n >> 16) & 65535);
                Pair(n & 65535);
            }
            return n;
        }
        bool Boolean()
        {
            bool b = (++serial & 1) == 1;
            bytes.Add(b ? (byte)0xc3 : (byte)0xc2);
            return b;
        }
        float Single()
        {
            float n = -0.75f * ++serial;
            bytes.Add(0xca);
            byte[] value = BitConverter.GetBytes(n);
            if (BitConverter.IsLittleEndian) Array.Reverse(value);
            bytes.AddRange(value);
            return n;
        }

        object Tuple(int id)
        {
            if (id == 0) return Integer(-500 - ++serial);
            var fields = new Fields();
            if (id == 8) { bytes.Add(0xc4); bytes.Add(0); return fields; }
            int count = new[] {0,2,4,3,4,2,4,3,0,1,3}[id];
            Header(count);
            for (int i = 0; i < count; ++i)
            {
                string field = "xyzw"[i].ToString();
                switch (id)
                {
                    case 2: fields.Add(field,Boolean()); break;
                    case 5: case 6: case 10: fields.Add(field,Integer(-100 - ++serial)); break;
                    case 7: fields.Add("c" + i,Tuple(1)); break;
                    case 9: fields.Add("value",Tuple(4)); break;
                    default: fields.Add(field,Single()); break;
                }
            }
            return fields;
        }

        object Write(Node type)
        {
            Types.Add(type);
            if (Sparse && type != WorldContract.Root && (type.IsClass || type.Kind == Kind.String ||
                type.Kind == Kind.Nullable || type.Kind == Kind.List || type.Kind == Kind.Array))
            {
                bytes.Add(0xc0);
                return null;
            }
            switch (type.Kind)
            {
                case Kind.Record:
                    Header(type.Count);
                    ++Records;
                    var record = new Fields();
                    for (int i = 0; i < type.Count; ++i)
                    {
                        var field = type[i];
                        if (type.Name == "Utility.FairySaveData" && field.Key == 4) LastEnum = bytes.Count;
                        record.Add(field.Name,Write(field.Type));
                        ++Written;
                    }
                    return record;
                case Kind.Array: case Kind.List:
                    bool integers = type.Element.Name == "System.Int32";
                    bool flags = type.Element.Name == "Utility.EnumsStorage.GlobalMapCellFlags";
                    int count = integers ? ArraySize : flags ? FlagsSize : type.Element.IsClass ? 2 : 1;
                    var items = new List<object>();
                    Header(count);
                    for (int i = 0; i < count; ++i)
                    {
                        if (i > 0 && type.Element.IsClass) { bytes.Add(0xc0); items.Add(null); }
                        else if (integers && count > 3) items.Add(Integer(1));
                        else items.Add(Write(type.Element));
                    }
                    return items;
                case Kind.Nullable: return Write(type.Element);
                case Kind.Opaque: return Tuple(type.Formatter);
                case Kind.String:
                    string text = TextSize > 0 ? new string('a',TextSize) : "\u4e2d\u6587\u00e9";
                    byte[] utf8 = Encoding.UTF8.GetBytes(text);
                    bytes.Add(0xda);
                    Pair(utf8.Length);
                    bytes.AddRange(utf8);
                    return text;
                case Kind.Enum:
                    if (type.Name == "Utility.EnumsStorage.UnitSkillType" ||
                        type.Name == "ScriptableObjectDefinitions.WaveSide") return Integer(2);
                    if (type.Name == "ScriptableObjectDefinitions.TwitchPollType") return Integer(1025);
                    return Integer(1);
                case Kind.Scalar:
                    if (type.Name == "System.Boolean") return Boolean();
                    if (type.Name == "System.Single") return Single();
                    if (type.Name == "System.Byte") return Integer(255);
                    if (type.Name == "System.Int32") return Integer(-1000 - ++serial);
                    break;
            }
            throw new Exception("Unhandled test type " + type.Name);
        }
    }

    static class TestWorldRecordReader
    {
        static int checks, values;
        static void Check(bool ok,string label)
        {
            if (!ok) throw new Exception(label);
            ++checks;
        }

        static void Equal(object expected,object actual)
        {
            ++values;
            if (expected is Fields)
            {
                var left = (Fields)expected;
                var right = (Fields)actual;
                if (right == null || left.Count != right.Count) throw new Exception("Field count changed");
                foreach (var pair in left) Equal(pair.Value,right[pair.Key]);
            }
            else if (expected is List<object>)
            {
                var left = (List<object>)expected;
                var right = (List<object>)actual;
                if (right == null || left.Count != right.Count) throw new Exception("Item count changed");
                for (int i = 0; i < left.Count; ++i) Equal(left[i],right[i]);
            }
            else if (!object.Equals(expected,actual)) throw new Exception("Value changed");
        }

        static void Success(Sample sample,bool mutate)
        {
            byte[] input = sample.Generate();
            byte[] initial = (byte[])input.Clone();
            N.Reset();
            if (mutate) N.OnFirstRecord = () => Array.Clear(input,0,input.Length);
            var reader = new WorldRecordReader();
            using (var root = reader.RebuildSample(input))
            {
                Check(reader.Stage == "built" && N.Live == 1 && N.Get(root.Value).Type == WorldContract.Root,
                    "only the completed root is pinned");
                Check(reader.Written == sample.Written && reader.Objects == sample.Records,"record accounting");
                Check(mutate ? input.All(b => b == 0) : initial.SequenceEqual(input),"input ownership");
                Equal(sample.Expected,N.Get(root.Value).Data);
            }
            Check(N.Live == 0,"root release");
            int calls = N.Calls;
            try { using (reader.RebuildSample(initial)) {} throw new Exception("Reused single-shot reader"); }
            catch (InvalidDataException) { Check(N.Live == 0 && N.Calls == calls,"single use"); }
        }

        static void Reject(byte[] input,string stage)
        {
            N.Reset();
            var reader = new WorldRecordReader();
            try { using (reader.RebuildSample(input)) {} throw new Exception("Accepted invalid sample"); }
            catch (InvalidDataException)
            {
                Check(reader.Stage == stage && reader.Written == 0 && reader.Objects == 0 &&
                    N.Calls == 0 && N.Allocations == 0 && N.Live == 0,"preflight failed at " + reader.Stage);
            }
        }

        static void Failure(byte[] bytes,string site)
        {
            N.Reset(site);
            var reader = new WorldRecordReader();
            try { using (reader.RebuildSample(bytes)) {} throw new Exception("Missed fault " + site); }
            catch (N.Injected)
            {
                Check(N.Live == 0 && reader.Stage == "construct","unreleased references after " + site);
                if (site == "assign-fairySaveData")
                    Check(reader.OwnerId == WorldContract.Root.Id && reader.Key == 82,"last assignment context");
            }
        }

        // Independently write the assigned fields back into key order.
        static object Encode(Node type,object value)
        {
            if(value==null)return null;
            switch(type.Kind)
            {
                case Kind.Nullable:return Encode(type.Element,value);
                case Kind.Record:
                    var fields=(Fields)value;
                    return Enumerable.Range(0,type.Count).Select(i=>Encode(type[i].Type,fields[type[i].Name])).ToArray();
                case Kind.List:case Kind.Array:
                    return ((List<object>)value).Select(item=>Encode(type.Element,item)).ToArray();
                case Kind.Opaque:
                    if(type.Formatter==8)return new byte[]{0xc4,0};
                    return Tuple(value);
                default:return value;
            }
        }
        static object Tuple(object data)
        {
            var nested=data as Fields;
            return nested==null?data:nested.Values.Select(Tuple).ToArray();
        }
        static byte[] Rewrite(P root)
        {
            var image=(object[])Encode(WorldContract.Root,N.Get(root).Data);
            return WorldEnvelope.Unpack(TestSessionMap.Frame(image));
        }
        static void Replica()
        {
            var row=TestSessionMap.Root(20000);
            int[] fog=Enumerable.Range(0,5000).Select(i=>i%2).ToArray();
            row[9]=fog.Cast<object>().ToArray();
            ((object[])row[7])[19999]=7.125f;
            var bytes=TestSessionMap.Frame(row);
            var facts=WorldDirectory.Read(bytes);
            var plain=WorldEnvelope.Unpack(bytes);
            Reject(plain,"initial");
            new WorldRecordReader().CheckCapacity(plain);
            Check(N.Calls==0,"capacity check without native calls");
            var reader=new WorldRecordReader();
            using(var stream=new MemoryStream(bytes,false))
            using(var root=reader.RebuildReplica(stream,facts,fog,()=>true,Rewrite))
            {
                Check(reader.Stage=="built" && N.Live==1 && stream.Position==stream.Length,"complete replica");
                Check(reader.Elements>=65001 && reader.Written>83,"bulk grid accounting");
                var data=(Fields)N.Get(root.Value).Data;
                var unit=(Fields)((List<object>)data["units"])[0];
                Check((float)((Fields)unit["position"])["z"]==4f,"unit position");
                Check((float)((List<object>)data[WorldContract.Root[7].Name])[19999]==7.125f,"terrain tail");
            }
            Check(N.Live==0,"release full-size map");
            foreach(string site in new[]{"grid","fence","lost","rewrite-fence","null","short","wrong","extra","writer"})
            {
                N.Reset(site);
                bool isolated=site!="fence";
                if(site=="lost")N.OnFirstRecord=()=>isolated=false;
                reader=new WorldRecordReader();
                Func<P,byte[]> rewrite=p=>{
                    N.Touch("writer");
                    if(site=="rewrite-fence")isolated=false;
                    if(site=="null")return null;
                    if(site=="short")return plain.Take(plain.Length-1).ToArray();
                    if(site=="extra")return plain.Concat(new byte[]{0}).ToArray();
                    var result=Rewrite(p);
                    if(site=="wrong")result[result.Length-1]^=1;
                    return result;
                };
                try
                {
                    using(var input=new MemoryStream(bytes,false))
                    using(reader.RebuildReplica(input,facts,fog,()=>isolated,rewrite)){}
                    throw new Exception("Accepted failed replica "+site);
                }
                catch(N.Injected) { Check(site=="grid" || site=="writer","target error"); }
                catch(InvalidOperationException e) { Check(!isolated && e.Message=="Replica fence lost","fence context"); }
                catch(InvalidDataException e) { Check(reader.Stage=="compare" &&
                    e.Message=="Rebuilt map differs from verified world","writeback context"); }
                Check(N.Live==0 && (site!="fence" || N.Calls==0),"release on "+site);
            }
            foreach(string bad in new[]{"fog","identity","override","enum","fixed","text","terrain","empty","shore","missing"})
            {
                N.Reset();
                var example=TestSessionMap.Root();
                if(bad=="identity")example[1]=382;
                if(bad=="override")example[76]=new byte[]{0xa1,65};
                if(bad=="enum")((object[])example[5])[0]=1<<22;
                if(bad=="terrain")example[6]=new object[]{0};
                if(bad=="empty")example[5]=new object[0];
                if(bad=="shore")example[7]=new object[]{0f};
                if(bad=="missing")example[55]=null;
                var unit=(object[])((object[])example[15])[0];
                if(bad=="fixed")unit[87]=new byte[]{0xc4,64}.Concat(new byte[64]).ToArray();
                if(bad=="text")example[76]=new byte[]{0xa0};
                reader=new WorldRecordReader();
                try
                {
                    using(var input=new MemoryStream(TestSessionMap.Frame(example),false))
                    using(reader.RebuildReplica(input,TestSessionMap.Facts(),bad=="fog"?new int[4]:TestSessionMap.Explored,
                        ()=>true,Rewrite)){}
                    throw new Exception("Accepted invalid "+bad);
                }
                catch(InvalidDataException)
                {
                    Check(N.Calls==0 && N.Live==0 && reader.Objects==0,"preflight rejected "+bad);
                    if(bad=="terrain" || bad=="empty" || bad=="shore" || bad=="missing")
                        Check(reader.Stage=="measure" && reader.OwnerId==WorldContract.Root.Id &&
                            reader.Key==(bad=="terrain"?6:bad=="empty"?5:bad=="shore"?7:55),
                            "loader failure key "+bad);
                }
            }
        }

        static void Main()
        {
            Console.WriteLine("Runtime " + Environment.Version);
            Check(WorldContract.Root.Count == 83,"v112 root width");
            var full = new Sample();
            Success(full,false);
            var records = full.Types.Where(n => n.Kind == Kind.Record).ToArray();
            Check(records.Length == 137 && records.Sum(n => n.Count) == 811,"all record types and keys");
            Check(full.Types.Count(n => n.Kind == Kind.Opaque) == 11 &&
                full.Types.Count(n => n.Kind == Kind.Enum) == 26 && full.Types.Any(n => n.Kind == Kind.List),
                "formatter, enum and list coverage");
            Console.WriteLine("Verified 83 root keys, 137 record types, 811 distinct fields, 11 custom types, 26 enums");
            Success(new Sample(),true);
            Success(new Sample { Sparse=true },false);
            Success(new Sample { ArraySize=0,TextSize=4096 },false);

            var bad = new Sample();
            byte[] valid = bad.Generate();
            Reject(null,"initial");
            Reject(new byte[0],"initial");
            Reject(new byte[65537],"initial");
            Reject(valid.Concat(new byte[]{0}).ToArray(),"verify");
            Reject(valid.Take(valid.Length-1).ToArray(),"verify");
            byte[] last = (byte[])valid.Clone();
            last[last.Length-5] = 0xcb; // final float2 contains an incomplete Double
            Reject(last,"verify");
            byte[] wrongEnum = (byte[])valid.Clone();
            Check(bad.LastEnum > valid.Length * 9 / 10 && wrongEnum[bad.LastEnum] == 1,"late enum fixture");
            wrongEnum[bad.LastEnum] = 127;
            WorldSchemaCheck.Verify(wrongEnum); // valid Byte, invalid PathRequestStatus
            Reject(wrongEnum,"measure");
            Reject(new Sample { TextSize=4097 }.Generate(),"measure");
            Reject(new Sample { ArraySize=4097 }.Generate(),"measure");
            Reject(new Sample { ArraySize=4096,FlagsSize=4096 }.Generate(),"measure");
            foreach (string site in new[] {"record","allocate","class","object-id","collection",
                "append-Array","append-List","put-x","put-c2","put-value","assign-twitchUserName",
                "assign-serializedMissionConfig","assign-fairySaveData"}) Failure(valid,site);
            Success(new Sample(),false);
            Replica();
            Console.WriteLine("Compared reconstructed values " + values);
            Console.WriteLine("Checks passed " + checks);
        }
    }
}
