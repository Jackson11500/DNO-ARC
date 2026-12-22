using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using DnoCoop.Il2Cpp;
using Kind=DnoCoop.Il2Cpp.WorldContract.Kind;
using Node=DnoCoop.Il2Cpp.WorldContract.Node;

// Synthetic data only. An actual v112 envelope with a literal LZ4 block,
// large enough for multiple reliable datagrams. No session code knows the
// fixture's specific field values or compression layout.
static class TestSessionMap
{
    internal static readonly int[] Explored={1,0,1,0};
    internal static NativeSaveFacts Facts(bool building=false,bool farm=false,bool walls=false,bool crew=false)
    {
        var list=new List<NativeSaveFacts.Entity>{new NativeSaveFacts.Entity(42,"units",17,false,1)};
        if(building)list.Add(new NativeSaveFacts.Entity(57,"buildings",walls?332:330,null,0));
        if(crew)list.Add(new NativeSaveFacts.Entity(31,"citizens",21,isGhostCitizen:true,rootUnitId:42));
        if(walls)list.Add(new NativeSaveFacts.Entity(58,"buildings",332,null,0));
        if(farm)for(int i=0;i<5;i++)list.Add(new NativeSaveFacts.Entity(801+i,"farms",335,
            field:new NativeSaveFacts.FarmPose(57,17+i,25)));
        return new NativeSaveFacts(14,-119,5,381,4,false,new int[0],new int[0],list);
    }

    static object Tuple(int id)
    {
        if(id==0)return 0;
        if(id==8)return new byte[]{0xc4,0};
        var a=new object[new[]{0,2,4,3,4,2,4,3,0,1,3}[id]];
        for(int i=0;i<a.Length;i++)
        {
            if(id==2)a[i]=false;
            else if(id==5 || id==6 || id==10)a[i]=0;
            else if(id==7 || id==9)a[i]=Tuple(id==7?1:4);
            else a[i]=0f;
        }
        return a;
    }
    static object Blank(Node type)
    {
        if(type.IsClass)return null;
        switch(type.Kind)
        {
            case Kind.Record:return Row(type);
            case Kind.Opaque:return Tuple(type.Formatter);
            case Kind.Enum:return type.Name=="Components.EnemyTriggerSpawnerType"?1:0;
            case Kind.Scalar:
                if(type.Name=="System.Single")return 0f;
                if(type.Name=="System.Boolean")return false;
                return 0;
            default:return null;
        }
    }
    static object[] Row(Node node)
    {
        return Enumerable.Range(0,node.Count).Select(i=>Blank(node[i].Type)).ToArray();
    }
    internal static object[] Entity(int rootKey)
    {
        return Row(WorldContract.Root[rootKey].Type.Element);
    }
    internal static object[] Root(int terrain=6144,bool building=false,bool farm=false)
    {
        var root=Row(WorldContract.Root);
        root[0]=14;root[1]=381;root[2]=-119;root[3]=5;
        foreach(int i in new[]{8,10,13,16,17,31,32,33,34,36,39,47,50,55})root[i]=new object[0];
        root[5]=Enumerable.Repeat((object)0,terrain).ToArray();
        root[6]=Enumerable.Repeat((object)1,terrain).ToArray();
        root[7]=Enumerable.Repeat((object)0f,terrain).ToArray();
        root[9]=Explored.Cast<object>().ToArray();
        var unit=Entity(15);
        unit[0]=17;unit[1]=42;unit[2]=false;unit[17]=1;
        unit[3]=new object[]{3f,1f,4f};unit[8]=100f;
        root[15]=new object[]{unit};
        if(building)
        {
            var b=Entity(13);
            b[0]=330;b[1]=57;b[6]=new object[]{17f,22f};b[7]=1;b[8]=250f;
            root[13]=new object[]{b};
        }
        if(farm)
        {
            var rows=new object[5];
            for(int i=0;i<rows.Length;i++)
            {
                var f=Entity(17);
                f[0]=335;f[1]=801+i;f[2]=new object[]{17f+i,25f};
                f[3]=new object[]{0f,0f,0f,1f};f[4]=57;
                rows[i]=f;
            }
            root[17]=rows;
        }
        root[41]=new object[0];
        root[59]=new object[]{false};
        return root;
    }
    internal static void AddCrew(object[] root,bool missing)
    {
        var passenger=Entity(16);
        passenger[0]=21;passenger[1]=31;passenger[29]=true;passenger[30]=42;
        root[16]=new object[]{passenger};
        var link=Entity(52);link[1]=42;link[2]=31;
        if(!missing)root[52]=new object[]{link};
    }

    internal static void AddWall(object[] root,bool extra)
    {
        var a=(object[])((object[])root[13])[0];a[0]=332;
        var b=(object[])a.Clone();b[1]=58;b[6]=new object[]{18f,22f};
        root[13]=new object[]{a,b};
        var wall=Entity(35);
        wall[0]=new object[]{17.5f,22f};wall[1]=new object[]{0f,0f,0f,1f};
        wall[4]=57;wall[5]=58;wall[6]=1;
        if(extra)
        {
            wall[2]=new object[]{0f,0f};
            wall[3]=new object[]{0f,0f,0f,1f};
        }
        root[35]=new object[]{wall};
    }

    internal static object[] Orders(int target)
    {
        var queue=Entity(50);
        queue[0]=42;
        queue[1]=new object[]{
            new object[]{11,new object[]{7f,-3f},-1,3,0,new object[]{.6f,-.8f}},
            new object[]{12,new object[]{17f,22f},target,0,2,new object[]{0f,0f}}
        };
        return queue;
    }

    static void Word(List<byte> dst,int n,int width)
    {
        for(int i=width-1;i>=0;i--)dst.Add((byte)((n>>(8*i))&255));
    }
    static void Write(List<byte> dst,object item)
    {
        if(item==null){dst.Add(0xc0);return;}
        if(item is byte[]){dst.AddRange((byte[])item);return;}
        if(item is bool){dst.Add((bool)item?(byte)0xc3:(byte)0xc2);return;}
        if(item is float){dst.Add(0xca);Word(dst,BitConverter.SingleToInt32Bits((float)item),4);return;}
        if(item is int)
        {
            int n=(int)item;
            if(n>=-32 && n<=127)dst.Add((byte)(n&255));
            else {dst.Add(0xd2);Word(dst,n,4);}
            return;
        }
        var a=(object[])item;
        if(a.Length<16)dst.Add((byte)(0x90+a.Length));
        else if(a.Length<65536){dst.Add(0xdc);Word(dst,a.Length,2);}
        else {dst.Add(0xdd);Word(dst,a.Length,4);}
        foreach(var value in a)Write(dst,value);
    }
    internal static byte[] Frame(object[] root)
    {
        var plain=new List<byte>();
        Write(plain,root);
        int n=plain.Count;
        if(n<256)throw new Exception("Unexpected synthetic record length");
        var bytes=new List<byte>{68,78,79,83,65,86,69,0,1,1,0x92,0xc7};
        int width=n<=65535?2:4;
        bytes.Add((byte)(width+1));bytes.Add(98);bytes.Add(width==2?(byte)0xcd:(byte)0xce);
        Word(bytes,n,width);
        bytes.Add(0xc6);
        Word(bytes,n+2+(n-15)/255,4);
        bytes.Add(0xf0);
        for(int left=n-15;left>=255;left-=255)bytes.Add(255);
        bytes.Add((byte)((n-15)%255));
        bytes.AddRange(plain);
        return bytes.ToArray();
    }
}
