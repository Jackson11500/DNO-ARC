using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// Offline evidence only. Does not assume field row order is wire order.
// Only the observed v112 DNO.Main attribute records are recognized here.
static class WorldKeys
{
    static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidDataException(detail);
    }

    static int Ctor(Metadata112 metadata, string assembly, string type, string args)
    {
        var t = metadata.Definitions.Single(x=>x.Assembly==assembly && x.FullName==type);
        var methods = metadata.Members(t).Skip(t.FieldCount).ToArray();
        var indexes = Enumerable.Range(0,methods.Length).Where(i=>methods[i][2]=="method" &&
            methods[i][3]==".ctor" && methods[i][5]=="System.Void" && methods[i][6]==args).ToArray();
        Check(indexes.Length==1,"ctor "+type+" "+string.Join(",",methods.Where(x=>x[3]==".ctor").Select(x=>x[6])));
        int index=indexes[0];
        return 0x40000001 | ((t.Methods+index)<<1);
    }

    static int ReadKey(byte[] record, int key, int optional, int nullable)
    {
        Check(record.Length>=10,"truncated attribute");
        int count=record[0];
        Check(count>=1 && count<=3 && record.Length>=10+(count-1)*7,"unexpected attribute count");
        Check(BitConverter.ToInt32(record,1)==key,"not an integer key");
        if(count>=2)Check(BitConverter.ToInt32(record,5)==optional,"not optional");
        if(count>=3)Check(BitConverter.ToInt32(record,9)==nullable,"not nullable");
        int offset=1+4*count;
        Check(BitConverter.ToInt32(record,offset)==0x08000001,"key is not one Int32");
        offset+=4;
        int value=record[offset++];
        if(value>=128)
        {
            Check(value<192 && offset<record.Length,"unsupported key width");
            value=((value&63)<<8)|record[offset++];
            Check(value>=128,"overlong key");
        }
        Check((value&1)==0,"negative key");
        Check(record.Length-offset==3*(count-1) && record.Skip(offset).All(b=>b==0),"extra attribute data");
        return value>>1;
    }

    static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch(Exception ex) { Console.Error.WriteLine(ex.GetType().Name+" "+ex.Message); return 1; }
    }

    static void Run(string[] args)
    {
        byte[] data=File.ReadAllBytes(args[0]);
        var metadata=new Metadata112(data);
        Func<int,int> number=p=>BitConverter.ToInt32(data,p);
        int image=number(8+12*23);
        int attrs=number(8+12*27), bytes=number(12+12*27);
        int table=number(8+12*28), rows=number(16+12*28);
        int count=number(image+32);
        Check(metadata.Definitions[0].Assembly=="DNO.Main" && number(image+28)==0 &&
            rows>1 && rows*8L==number(12+12*28) && count>0 && count<rows,"attribute bounds");
        int key=Ctor(metadata,"MessagePack.Annotations","MessagePack.KeyAttribute","System.Int32 x");
        int optional=Ctor(metadata,"mscorlib","System.Runtime.Serialization.OptionalFieldAttribute","");
        int nullable=Ctor(metadata,"UnityEngine.CoreModule","JetBrains.Annotations.CanBeNullAttribute","");
        var ranges=new Dictionary<int,int>();
        for(int i=0;i<count;++i)
        {
            int row=table+8*i, token=number(row), start=number(row+4), end=number(row+12);
            Check(start>=0 && end>=start && end<=bytes && !ranges.ContainsKey(token),"invalid attribute range");
            if((token&0xff000000)==0x04000000)ranges.Add(token,row);
        }
        var lines=new List<string>();
        byte[] sample=null;
        var seen=new HashSet<int>();
        var t=metadata.Definitions.Single(x=>x.Assembly=="DNO.Main" && x.FullName=="Utility.SaveContainer");
        var fields=metadata.Members(t).Take(t.FieldCount).ToArray();
        for(int i=0;i<t.FieldCount;i++)
        {
            int row;
            Check(ranges.TryGetValue(0x04000001+t.Fields+i,out row),"missing field token");
            int start=number(row+4), size=number(row+12)-start;
            Check(size>=10 && size<=25,"unexpected attribute size");
            byte[] record=new byte[size];
            Buffer.BlockCopy(data,attrs+start,record,0,size);
            int index=ReadKey(record,key,optional,nullable);
            Check(index<t.FieldCount && seen.Add(index),"duplicate or out of range key");
            lines.Add(index+"\t"+fields[i][3]);
            if(size==10 && sample==null) sample=record;
        }
        Check(sample!=null && seen.Count==83,"expected 83 complete keys");
        int rejected=0;
        for(int i=0;i<=sample.Length;++i)
        {
            byte[] bad=(byte[])sample.Clone();
            if(i==sample.Length) Array.Resize(ref bad,bad.Length-1);
            else bad[i]^=1;
            try {ReadKey(bad,key,optional,nullable);}
            catch(InvalidDataException){rejected++;}
        }
        Check(rejected==11,"accepted malformed attribute");
        File.WriteAllLines(args[1],lines.OrderBy(s=>int.Parse(s.Split('\t')[0])),new UTF8Encoding(false));
        Console.WriteLine("PASS Utility.SaveContainer: {0} integer KeyAttribute fields, {1} malformed records rejected. No payload decoded.",seen.Count,rejected);
    }
}
