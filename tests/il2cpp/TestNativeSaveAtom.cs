using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // All pointers except the checked local scalar arguments are opaque
    // fixture tokens. No game assembly, user file or native call is involved.
    internal static unsafe partial class Native
    {
        const string Id="Door407.DOTS.Core.Runtime.Components.ObjectId", Math="Unity.Mathematics.";
        internal static readonly Dictionary<string,string> Enums=new Dictionary<string,string> {
            {"Components.EnemyTriggerSpawnerType","System.Byte"},
            {"ScriptableObjectDefinitions.TwitchPollType","System.Int16"},
            {"Utility.EnumsStorage.GlobalMapCellFlags","System.Int32"}
        };
        static readonly Dictionary<string,P> classes=new Dictionary<string,P>();
        static readonly Dictionary<P,string> names=new Dictionary<P,string>();
        static readonly Dictionary<P,P> types=new Dictionary<P,P>();
        static readonly Dictionary<P,object> payload=new Dictionary<P,object>();
        internal static readonly Dictionary<string,string> Writes=new Dictionary<string,string>();
        static int serial;
        internal static int Handles, Calls;
        internal static string Fault;

        internal sealed class Ref:IDisposable
        {
            internal P Value;
            internal Ref(P value) { if(value==P.Zero)throw new Exception("Null box"); Value=value; Handles++; }
            public void Dispose() { if(Value==P.Zero)throw new Exception("Double release"); Value=P.Zero; Handles--; }
        }

        static P Fresh() { return new P(++serial); }
        internal static P Class(string type)
        {
            Calls++;
            P c;
            if(!classes.TryGetValue(type,out c)) { c=Fresh(); classes.Add(type,c); names.Add(c,type); }
            return c;
        }
        internal static string NameOf(P obj) { return names[types[obj]]; }
        internal static object Read(P obj) { return payload[obj]; }
        static P New(P k,object value) { var p=Fresh(); types.Add(p,k); payload.Add(p,value); return p; }
        static P il2cpp_class_get_parent(P k)
        {
            return Fault=="parent" || !Enums.ContainsKey(names[k]) ? P.Zero : Class("System.Enum");
        }
        internal static string FieldShape(string type,string member)
        {
            if(Fault=="width")return "System.UInt64";
            if(member=="value__")return Enums[type];
            if(type==Id && member=="value")return "System.Int32";
            throw new Exception("Unexpected field query");
        }
        internal static void ValueClass(P k) { if(!names.ContainsKey(k))throw new Exception("Bad class"); }
        internal static P ExactObject(P obj,P k)
        {
            if(types[obj]!=k)throw new InvalidOperationException("Wrong box");
            return obj;
        }
        static P il2cpp_value_box(P k,P data)
        {
            string type=names[k];
            if(Enums.ContainsKey(type))type=Enums[type];
            object value;
            switch(type)
            {
                case "System.Boolean": value=*(byte*)data!=0; break;
                case "System.Int32": value=*(int*)data; break;
                case "System.Single": value=*(float*)data; break;
                case "System.Int16": value=*(short*)data; break;
                case "System.UInt16": value=*(ushort*)data; break;
                case "System.Byte": value=*(byte*)data; break;
                default: throw new Exception("No scalar boxing for "+type);
            }
            return New(Fault=="class" ? Class("Wrong") : k,value);
        }
        internal static P EmptyBox(P k) { return New(k,new Dictionary<string,object>()); }
        static Dictionary<string,object> Members(P obj) { return (Dictionary<string,object>)Read(obj); }
        static void Write(P obj,string name,string type,object value)
        {
            if(Fault==name)throw new InvalidOperationException("Injected setter failure");
            string key=NameOf(obj)+"."+name;
            if(Writes.ContainsKey(key) && Writes[key]!=type)throw new Exception("Write type drift");
            Writes[key]=type;
            Members(obj).Add(name,value);
        }
        internal static void PutValue(P atom,string name,P child) { Write(atom,name,NameOf(child),Read(child)); }
        internal static void PutInt(P atom,string name,int v) { Write(atom,name,"System.Int32",v); }
        internal static void PutFloat(P atom,string name,float v) { Write(atom,name,"System.Single",v); }
        internal static void PutBool(P atom,string name,bool v) { Write(atom,name,"System.Boolean",v); }
        internal static P ExactMethod(P k,string name,bool stat,string result,params string[] args)
        {
            if(names[k]!=Id || name!=".ctor" || stat || result!="System.Void" ||
                args.Length!=1 || args[0]!="System.Int32")throw new Exception("Unexpected constructor");
            return k;
        }
        internal static P ParameterClass(P ctor,uint index)
        {
            if(names[ctor]!=Id || index!=0)throw new Exception("Wrong parameter");
            return Class(Fault=="parameter"?"System.Byte":"System.Int32");
        }
        internal static P Unbox(P obj) { return obj; }
        static P il2cpp_runtime_invoke(P ctor,P obj,P* args,out P error)
        {
            ExactObject(obj,ctor);
            error=Fault=="ctor"?new P(1):P.Zero;
            Write(obj,"value","System.Int32",Fault=="readback"?0:*(int*)args[0]);
            return P.Zero;
        }
        internal static P Field(P obj,string member) { return New(Class("System.Int32"),Members(obj)[member]); }
        internal static int Int(P obj) { return (int)Read(obj); }
    }

    static class TestNativeSaveAtom
    {
        const string E="Utility.EnumsStorage.", S="ScriptableObjectDefinitions.", M="Unity.Mathematics.";
        static int count;
        static void Check(bool ok,string label)
        {
            if(!ok)throw new Exception(label);
            Console.WriteLine("PASS "+label);
            ++count;
        }
        static bool Rejected(Func<Native.Ref> box,string fault="")
        {
            Native.Fault=fault;
            int before=Native.Calls;
            try { using(box())return false; }
            catch(Exception e)
            {
                if(!(e is InvalidDataException || e is InvalidOperationException))throw;
                return Native.Handles==0 && (fault!="" || before==Native.Calls);
            }
            finally { Native.Fault=""; }
        }
        static bool Scalar(string type,int value)
        {
            using(var atom=NativeSaveAtom.BoxInteger(type,value))
                return Native.NameOf(atom.Value)==type && Convert.ToInt32(Native.Read(atom.Value))==value;
        }
        static bool Contents(object obj,object wanted,string[] keys)
        {
            var fields=(Dictionary<string,object>)obj;
            var parts=wanted as object[] ?? new object[]{wanted};
            if(fields.Count!=parts.Length)return false;
            for(int i=0;i<parts.Length;i++)
            {
                object actual=fields[keys[i]];
                if(parts[i] is object[])
                {
                    if(!Contents(actual,parts[i],new[]{"x","y","z","w"}))return false;
                }
                else if(!parts[i].Equals(actual))return false;
            }
            return true;
        }
        static void Custom(int id,string name,object v)
        {
            string[] fields=id==0 || id==9 ? new[]{"value"} :
                id==7 ? new[]{"c0","c1","c2"} : new[]{"x","y","z","w"};
            using(var atom=NativeSaveAtom.BoxCustom(id,v))
                Check(Native.Handles==1 && Native.NameOf(atom.Value)==name && Contents(Native.Read(atom.Value),v,fields),
                    "formatter "+id+" "+name);
        }
        static void Cases()
        {
            Check(Scalar("System.Int32",int.MinValue) && Scalar("System.Int32",int.MaxValue) &&
                Scalar("System.Byte",255) && Scalar("System.Int16",-32768) && Scalar("System.UInt16",65535),
                "exact scalar backing widths");
            Check(Rejected(()=>NativeSaveAtom.BoxInteger("System.Byte",-1)) &&
                Rejected(()=>NativeSaveAtom.BoxInteger("System.Byte",256)) &&
                Rejected(()=>NativeSaveAtom.BoxInteger("System.Int16",32768)) &&
                Rejected(()=>NativeSaveAtom.BoxInteger("System.UInt16",65536)) &&
                Rejected(()=>NativeSaveAtom.BoxInteger("System.Object",0)) &&
                Rejected(()=>NativeSaveAtom.BoxInteger(null,0)),"no narrowing or arbitrary type resolution");
            using(var yes=NativeSaveAtom.BoxBoolean(true))
            using(var no=NativeSaveAtom.BoxBoolean(false))
            using(var f=NativeSaveAtom.BoxSingle(-1.25f))
                Check((bool)Native.Read(yes.Value) && !(bool)Native.Read(no.Value) && (float)Native.Read(f.Value)==-1.25f,
                    "Boolean and finite Single");
            Check(Rejected(()=>NativeSaveAtom.BoxSingle(float.NaN)) &&
                Rejected(()=>NativeSaveAtom.BoxSingle(float.NegativeInfinity)),"no non-finite scalar");
            Check(Scalar(E+"GlobalMapCellFlags",0xfffff) && Scalar(S+"TwitchPollType",4097) &&
                Scalar("Components.EnemyTriggerSpawnerType",4),"native enums preserve their declared class");
            Check(Rejected(()=>NativeSaveAtom.BoxInteger(E+"GlobalMapCellFlags",0x100000)) &&
                Rejected(()=>NativeSaveAtom.BoxInteger("Components.EnemyTriggerSpawnerType",3)) &&
                Rejected(()=>NativeSaveAtom.BoxInteger(E+"UnitSkillType",1)) &&
                Rejected(()=>NativeSaveAtom.BoxInteger(S+"WaveSide",1)),"sparse, reserved or unknown bits rejected");
            foreach(string fault in new[]{"width","parent","class"})
                Check(Rejected(()=>NativeSaveAtom.BoxInteger(E+"GlobalMapCellFlags",2),fault),"enum mismatch "+fault);
            var pair=new object[]{-1.5f,3.25f};
            var matrix=new object[]{pair,new object[]{4f,5f},new object[]{6f,7f}};
            var vector=new object[]{4f,-5f,6f,7f};
            Custom(0,"Door407.DOTS.Core.Runtime.Components.ObjectId",-5);
            Custom(1,M+"float2",pair);
            Custom(2,M+"bool4",new object[]{true,false,true,false});
            Custom(3,M+"float3",new object[]{1f,2f,3f});
            Custom(4,M+"float4",vector);
            Custom(5,M+"int2",new object[]{1,-2});
            Custom(6,M+"int4",new object[]{-1,2,3,4});
            Custom(7,M+"float2x3",matrix);
            Custom(9,M+"quaternion",new object[]{vector});
            Custom(10,M+"int3",new object[]{1,2,3});
            foreach(string fault in new[]{"width","parameter","ctor","readback"})
                Check(Rejected(()=>NativeSaveAtom.BoxCustom(0,123),fault),"ObjectId mismatch "+fault);
            foreach(string fault in new[]{"y","c1"})
                Check(Rejected(()=>NativeSaveAtom.BoxCustom(7,matrix),fault),"release nested handles on failure "+fault);
            Check(Rejected(()=>NativeSaveAtom.BoxCustom(8,new byte[]{1})) &&
                Rejected(()=>NativeSaveAtom.BoxCustom(8,"text")) &&
                Rejected(()=>NativeSaveAtom.BoxCustom(-1,0)) && Rejected(()=>NativeSaveAtom.BoxCustom(11,pair)),
                "no guessed binary, unknown tag or unchecked string constructor");
            Check(Rejected(()=>NativeSaveAtom.BoxCustom(0,1L)) && Rejected(()=>NativeSaveAtom.BoxCustom(9,vector)) &&
                Rejected(()=>NativeSaveAtom.BoxCustom(1,new object[]{1f,2})) &&
                Rejected(()=>NativeSaveAtom.BoxCustom(2,new object[]{true,false,true,1})) &&
                Rejected(()=>NativeSaveAtom.BoxCustom(3,new object[]{1f,2f,float.PositiveInfinity})) &&
                Rejected(()=>NativeSaveAtom.BoxCustom(7,new object[]{pair,pair,null})),
                "wrong widths, scalar types, nonfinite data and nested shapes rejected before native allocation");
            Check(Native.Handles==0,"all references released");
        }

        // Pinned metadata 112 only, never a player save. Reuse the audit
        // tool's checked type/field ownership and constructor indexes.
        static byte[] bytes;
        static int Int(int p) { return BitConverter.ToInt32(bytes,p); }
        static int Table(int id) { return Int(8+12*id); }
        static int Rows(int id) { return Int(16+12*id); }
        static int Literal(string width,int p)
        {
            if(width=="System.Byte")return bytes[p];
            if(width=="System.Int16")return BitConverter.ToInt16(bytes,p);
            if(width!="System.Int32")throw new Exception("Unexpected enum backing");
            // The signed Int32 defaults use compressed integer records.
            int a=bytes[p], n;
            if(a<128)n=a;
            else if(a<192)n=((a&63)<<8)|bytes[p+1];
            else if(a<224)n=((a&31)<<24)|(bytes[p+1]<<16)|(bytes[p+2]<<8)|bytes[p+3];
            else if(a==240)n=Int(p+1);
            else throw new Exception("Unexpected compressed default");
            if(n<0 || (n&1)!=0)throw new Exception("Negative v112 constant");
            return n>>1;
        }

        static void Audit(string path,string types,string members)
        {
            bytes=File.ReadAllBytes(path);
            var metadata=new Metadata112(bytes);
            var enums=File.ReadLines(types).Select(line=>line.Split('\t')).Where(cols=>cols[2]=="enum")
                .ToDictionary(cols=>cols[0],cols=>cols[6]);
            var fields=File.ReadLines(members).Select(line=>line.Split('\t')).Where(cols=>
                cols[2]=="field" && (cols[1].StartsWith(M,StringComparison.Ordinal) ||
                cols[1]==NativeSaveAtom.Id || cols[1]=="Unity.Collections.FixedString64Bytes" ||
                enums.ContainsKey(cols[1]))).ToDictionary(cols=>cols[1]+"."+cols[3],cols=>cols[5]);
            Check(Native.Writes.All(p=>fields[p.Key]==p.Value),"written leaf field names and types match the pinned member table");
            Check(fields["Unity.Collections.FixedString64Bytes.utf8LengthInBytes"]=="System.UInt16" &&
                fields["Unity.Collections.FixedString64Bytes.bytes"]=="Unity.Collections.FixedBytes62" &&
                File.ReadLines(members).Any(line=>line=="UnityEngine.ManagedKernelModule\tUnity.Collections.FixedString64Bytes\tmethod\t.ctor\t1\tSystem.Void\tSystem.String source") &&
                File.ReadLines(members).Any(line=>line=="Door407.DOTS.Core.Runtime.Components\t"+NativeSaveAtom.Id+"\tmethod\t.ctor\t1\tSystem.Void\tSystem.Int32 value"),
                "FixedString backing and exact ObjectId constructor");
            var defaults=new Dictionary<int,int>();
            for(int i=0;i<Rows(8);i++)
            {
                int p=Table(8)+12*i;
                defaults.Add(Int(p),p);
            }
            var attributes=new Dictionary<int,int>();
            int image=Table(23);
            if(Int(image+28)!=0 || Int(image+32)>=Rows(28))throw new Exception("Attribute table");
            for(int i=0;i<Int(image+32);i++)
            {
                int p=Table(28)+8*i;
                if((Int(p)>>24)==2)attributes.Add(Int(p),p);
            }
            var ctor=metadata.Definitions.Single(t=>t.Assembly=="mscorlib" && t.FullName=="System.FlagsAttribute");
            if(ctor.MethodCount!=1 || metadata.Members(ctor).Last()[3]!=".ctor")throw new Exception("Flags constructor");
            int flagsToken=0x40000001|(ctor.Methods<<1);
            int constants=0,flagsCount=0;
            foreach(var pair in enums)
            {
                string name=pair.Key, width=pair.Value;
                var type=metadata.Definitions.Single(t=>t.Assembly=="DNO.Main" && t.FullName==name);
                if(fields[name+".value__"]!=width)throw new Exception("enum backing drift");
                Native.Enums[name]=width;
                int row;
                bool flags=attributes.TryGetValue(0x02000001+type.Id,out row);
                if(flags)
                {
                    int p=Table(27)+Int(row+4);
                    if(Int(row+12)-Int(row+4)!=8 || bytes[p]!=1 || Int(p+1)!=flagsToken ||
                        bytes[p+5]!=0 || bytes[p+6]!=0 || bytes[p+7]!=0)
                        throw new Exception("Unknown attribute on "+name);
                    ++flagsCount;
                }
                int mask=0;
                var declared=new HashSet<int>();
                var candidates=new HashSet<int>(Enumerable.Range(0,256)){-1,int.MaxValue};
                int ordinal=0;
                foreach(var member in metadata.Members(type).Take(type.FieldCount))
                {
                    int index=type.Fields+ordinal++;
                    if(member[3]=="value__")continue;
                    int p=defaults[index],typeId=Int(p+4);
                    if(typeId!=(width=="System.Int32"?46160:width=="System.Int16"?46141:37812) ||
                        fields[name+"."+member[3]]!=name)throw new Exception("Default type drift");
                    int value=Literal(width,Table(9)+Int(p+8));
                    ++constants;
                    if(!Scalar(name,value) || !declared.Add(value))throw new Exception("Invalid constant "+name);
                    if(flags && (value&(value-1))!=0)throw new Exception("Expected singleton bits");
                    mask|=value;
                    candidates.Add(value);
                    candidates.Add(value-1);
                    candidates.Add(value+1);
                }
                candidates.Add(mask);
                candidates.Add(mask+1);
                for(int j=0;j<31;j++)candidates.Add(1<<j);
                Check(candidates.All(v=>NativeSaveAtom.ValidInteger(name,v)==
                    (flags ? (v & ~mask)==0 : declared.Contains(v))),name+" constants="+declared.Count+
                    (flags?" mask="+mask.ToString("x"):""));
            }
            Check(enums.Count==26 && constants==209 && flagsCount==7 && Native.Handles==0,
                "v112 metadata 26 declared enums, 209 constants, 7 proven Flags attributes");
        }

        public static void Main(string[] args)
        {
            Console.WriteLine("Runtime "+Environment.Version);
            Cases();
            if(args.Length==3)Audit(args[0],args[1],args[2]);
            else if(args.Length!=0)throw new Exception("Unexpected audit arguments");
            Console.WriteLine("Checks passed "+count);
        }
    }
}
