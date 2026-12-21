using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;

// Static data only, never load the game DLL. Match the v112 x64 type table
// against every metadata TypeDef. Never report native addresses or call sites.
internal sealed class NativeTypes112
{
    readonly byte[] image;
    readonly ulong basis;
    readonly Metadata112 metadata;
    readonly Dictionary<int,string> cache = new Dictionary<int,string>();
    struct Section { public uint Rva; public int Length, Raw; }
    readonly List<Section> sections = new List<Section>();
    readonly int count, start;
    static void Require(bool ok,string label)
    {
        if (!ok) throw new InvalidDataException("v112 native types: " + label);
    }
    int I(int pos) { return BitConverter.ToInt32(image,pos); }
    int U(int pos) { return BitConverter.ToUInt16(image,pos); }
    int At(int pos,int size)
    {
        ulong va = BitConverter.ToUInt64(image,pos);
        if (va >= basis)
        {
            ulong rva = va - basis;
            foreach(var s in sections)
                if (s.Length >= size && rva >= s.Rva && rva-s.Rva <= (ulong)(s.Length-size))
                    return s.Raw + (int)(rva-s.Rva);
        }
        throw new InvalidDataException("v112 native types: invalid data reference");
    }
    int Entry(int index)
    {
        Require(index>=0 && index<count,"index");
        return At(start+8*index,12);
    }
    internal NativeTypes112(Metadata112 m, byte[] data, byte[] native)
    {
        metadata=m; image=native;
        Require(image.Length>=256 && U(0)==0x5a4d,"DOS");
        int pe=I(60);
        Require(pe>=64 && pe<=image.Length-136 && I(pe)==0x4550 && U(pe+4)==0x8664 &&
            U(pe+24)==0x20b && U(pe+20)>=112,"AMD64 PE32+ required");
        basis=BitConverter.ToUInt64(image,pe+48);
        int section=pe+24+U(pe+20), n=U(pe+6);
        Require(n>0 && n<=96 && section<=image.Length-40*n,"section table");
        for(int i=0;i<n;++i)
        {
            int s=section+i*40;
            if ((I(s+36)&0x20000000)!=0) continue;
            int raw=I(s+20), length=I(s+16);
            Require(raw>=0 && length>=0 && raw<=image.Length-length,"section");
            var part=new Section{Rva=BitConverter.ToUInt32(image,s+12),Raw=raw,Length=length};
            if(length>0) sections.Add(part);
        }
        int defs=m.Definitions.Length, table=-1;
        foreach(var s in sections)
            for(int pos=s.Raw+16;pos<=s.Raw+s.Length-32;pos+=8)
            {
                if (I(pos)!=defs || I(pos+16)!=defs || I(pos+4)!=0 || I(pos+20)!=0 ||
                    I(pos-16)<defs || I(pos-16)>2000000 || I(pos-12)!=0) continue;
                Require(table<0,"ambiguous registration");
                table=pos;
            }
        Require(table>=0,"no matching registration");
        count=I(table-16);
        start=At(table-8,8*count);
        At(table+8,8*defs);
        At(table+24,8*defs);
        int types=BitConverter.ToInt32(data,8+20*12);
        for(int i=0;i<defs;i++)
        {
            int id=BitConverter.ToInt32(data,types+68*i+8);
            int p=Entry(id);
            Require(I(p)==i && I(p+4)==0 && (image[p+11]&32)==0,"TypeDef identity "+i);
        }
    }

    string Describe(int p,int depth)
    {
        Require(depth<32,"recursive type");
        string text;
        byte kind=image[p+10];
        switch(kind)
        {
            case 0x0f: case 0x1d:
                text=Describe(At(p,12),depth+1);
                if(text==null) return null;
                text+=kind==0x1d ? "[]" : "*";
                break;
            case 0x15:
                int generic=At(p,16), args=At(generic+8,16);
                text=Describe(At(generic,12),depth+1);
                int length=I(args);
                Require(length>0 && length<=128,"generic arity");
                int vector=At(args+8,8*length);
                var names=new string[length];
                for(int i=0;i<length;i++) names[i]=Describe(At(vector+8*i,12),depth+1);
                if(text==null || names.Any(x=>x==null))return null;
                text+="<"+String.Join(",",names)+">";
                break;
            case 0x13: case 0x1e: case 0x14: case 0x1b: return null;
            default:
                if(!((kind>=1 && kind<=14)||kind==17||kind==18||kind==22||kind==24||kind==25||kind==28))return null;
                int id=I(p);
                Require(id>=0 && id<metadata.Definitions.Length && I(p+4)==0,"definition");
                text=metadata.Definitions[id].FullName;
                break;
        }
        return (image[p+11]&32)!=0 ? text+"&" : text;
    }
    internal string Resolve(int index)
    {
        string value;
        if(!cache.TryGetValue(index,out value))cache.Add(index,value=Describe(Entry(index),0));
        return value;
    }
    static void Reject(Action action)
    {
        try { action(); }
        catch(InvalidDataException) {return;}
        throw new Exception("Invalid data accepted");
    }

    public static void Main(string[] args)
    {
        if(args.Length<3) throw new ArgumentException("metadata gameAssembly output");
        var data=File.ReadAllBytes(args[0]); var file=File.ReadAllBytes(args[1]);
        var m=new Metadata112(data); var reader=new NativeTypes112(m,data,file);
        m.AdditionalTypeHint=reader.Resolve;
        int types=BitConverter.ToInt32(data,8+20*12);
        using(var writer=new StreamWriter(Path.ChangeExtension(args[2],"parents.tsv"),false,new UTF8Encoding(false)))
            foreach(var t in m.Definitions)
            {
                int parent=BitConverter.ToInt32(data,types+68*t.Id+16);
                writer.WriteLine(t.Key+"\t"+(parent<0 ? "" : reader.Resolve(parent) ?? "#"+parent));
            }
        int lines=0;
        using(var w=new StreamWriter(args[2],false,new UTF8Encoding(false)))
            foreach(var type in m.Definitions)
                foreach(var row in m.Members(type))
                {
                    w.WriteLine(String.Join("\t",row)); ++lines;
                }
        if(args.Length>3 && args[3]=="-Test")
        {
            Reject(()=>reader.Resolve(-1));
            Reject(()=>reader.Resolve(reader.count));
            Reject(()=>new NativeTypes112(m,data,new byte[128]));
            int first=reader.Entry(BitConverter.ToInt32(data,types+8));
            file[first]^=1;
            Reject(()=>new NativeTypes112(m,data,file));
            file[first]^=1;
            byte[] prior=new byte[8];
            Buffer.BlockCopy(file,reader.start,prior,0,8);
            Array.Clear(file,reader.start,8);
            Reject(()=>reader.Entry(0));
            Buffer.BlockCopy(prior,0,file,reader.start,8);
            Console.WriteLine("PASS bounds, truncation, mismatched definition and invalid type table pointer");
        }
        Console.WriteLine("Definitions {0}, runtime types {1}, members {2}, extra type hints {3}, unknown {4}",
            m.Definitions.Length,reader.count,lines,reader.cache.Values.Count(s=>s!=null),reader.cache.Values.Count(s=>s==null));
    }
}
