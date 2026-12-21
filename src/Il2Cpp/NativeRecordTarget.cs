using System;
using System.IO;
using Node = DnoCoop.Il2Cpp.WorldContract.Node;
using Kind = DnoCoop.Il2Cpp.WorldContract.Kind;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // All field names and types come from the pinned table. Resolve List<T>
    // from its exact closed field, never construct an arbitrary generic type.
    internal static unsafe partial class Native
    {
        internal static Ref NewRecordList(P owner,string name,string element,int capacity)
        {
            var field=Need(il2cpp_class_get_field_from_name(owner,name),name);
            var type=Need(il2cpp_class_from_type(il2cpp_field_get_type(field)),name);
            if(il2cpp_class_is_valuetype(type)!=0)throw new InvalidOperationException("Invalid list type");
            P ctor=ExactMethod(type,".ctor",false,"System.Void","System.Int32");
            ExactMethod(type,"Add",false,"System.Void",element);
            var value=new Ref(Need(il2cpp_object_new(type),"record list"));
            try
            {
                P error,arg=(P)(&capacity);
                il2cpp_runtime_invoke(ctor,value.Value,&arg,out error);
                if(error!=P.Zero)throw new InvalidOperationException("List construction failed");
                return value;
            }
            catch { value.Dispose(); throw; }
        }
    }

    internal static unsafe class NativeRecordTarget
    {
        static void Require(bool ok)
        {
            if(!ok)throw new InvalidDataException("Unexpected native field declaration");
        }

        internal static N.Ref Record(Node node)
        {
            Require(node.Kind==Kind.Record);
            P klass=N.Class(node.Name);
            if(node.IsClass)N.ExactMethod(klass,".ctor",false,"System.Void");
            return new N.Ref(N.ExactObject(node.IsClass ? N.New(node.Name) : N.EmptyBox(klass),klass));
        }

        static bool Reference(Node node)
        {
            return node.IsClass || node.Kind==Kind.String || node.Kind==Kind.List || node.Kind==Kind.Array;
        }

        internal static void Assign(P parent,Node owner,WorldContract.Field field,P value)
        {
            N.ExactObject(parent,N.Class(owner.Name));
            Node type=field.Type;
            Require(N.FieldShape(owner.Name,field.Name)==type.Name);
            if(type.Kind==Kind.Nullable)
            {
                if(value!=P.Zero || N.Field(parent,field.Name)!=P.Zero)
                {
                    if(value!=P.Zero)N.ExactObject(value,N.Class(type.Element.Name));
                    using(var name=new N.Ref(N.StringValue(field.Name)))
                    using(var info=new N.Ref(N.Call(N.TypeOf(owner.Name),"GetField",name.Value)))
                        N.Call(info.Value,"SetValue",parent,value);
                    P check=N.Field(parent,field.Name);
                    if(value==P.Zero)Require(check==P.Zero);
                    else N.ExactObject(check,N.Class(type.Element.Name));
                }
            }
            else if(Reference(type))
            {
                // A fresh object may already have a default empty array.
                if(value!=P.Zero || N.Field(parent,field.Name)!=P.Zero)
                    N.PutReference(parent,field.Name,value);
                Require(N.Field(parent,field.Name)==value);
            }
            else
            {
                N.ExactObject(value,N.Class(type.Name));
                N.PutValue(parent,field.Name,value);
            }
        }

        internal static N.Ref Collection(Node owner,WorldContract.Field field,int count)
        {
            Node container=field.Type;
            Require(count>=0 && count<=WorldRecordReader.CollectionLimit(owner,field,true) &&
                N.FieldShape(owner.Name,field.Name)==container.Name);
            string element=container.Element.Name;
            if(container.Kind==Kind.Array)return N.NewRecordArray(N.Class(element),count);
            Require(container.Kind==Kind.List && element=="Components.EnemySpawnerElement");
            return N.NewRecordList(N.Class(owner.Name),field.Name,element,count);
        }

        internal static N.Ref Grid(Node owner,WorldContract.Field field,Array data)
        {
            Require(data!=null && (data is int[] || data is float[]) && field.Type.Kind==Kind.Array &&
                field.Type.Name==(data is int[]?"System.Int32[]":"System.Single[]") &&
                N.FieldShape(owner.Name,field.Name)==field.Type.Name &&
                data.Length<=WorldRecordReader.CollectionLimit(owner,field,true));
            return N.CopyRecordGrid(data);
        }

        internal static void Append(P collection, Node container, int index,P value)
        {
            var element=container.Element;
            if(value==P.Zero)Require(Reference(element));
            else N.ExactObject(value,N.Class(element.Name));
            if(container.Kind==Kind.List)
            {
                Require(!Reference(element) && N.Int(N.Call(collection,"get_Count"))==index);
                N.Call(collection,"Add",N.Unbox(value));
                Require(N.Int(N.Call(collection,"get_Count"))==index+1);
            }
            else
            {
                Require(container.Kind==Kind.Array && index>=0 && index<N.Int(N.Call(collection,"get_Length")));
                N.Call(collection,"SetValueImpl",value,(P)(&index));
            }
        }
    }

    internal static partial class NativeSaveCodec
    {
        // Synthetic values exercise nonzero scalars and arrays. This data
        // exists only for a private writer -> reader -> writer comparison.
        internal static unsafe void SeedLocalSample(P root)
        {
            N.ExactObject(root,N.Class(Save));
            N.PutInt(root,"missionIndex",-119);
            N.PutInt(root,"mapSeed",381);
            N.PutInt(root,"difficultyIndex",5);
            using(var perks=new N.Ref(N.NewInts(new[]{7,13})))
                N.PutReference(root,"activePerks",perks.Value);
            int first=0;
            Field(Save,"units","Utility.UnitSaveData[]");
            Field("Utility.UnitSaveData","position","Unity.Mathematics.float3");
            using(var units=new N.Ref(N.Field(root,"units")))
            using(var unit=new N.Ref(N.ExactObject(N.Call(units.Value,"GetValueImpl",(P)(&first)),N.Class("Utility.UnitSaveData"))))
            using(var pos=NativeSaveAtom.BoxCustom(3,new object[]{13.5f,-0.25f,18.75f}))
            {
                N.PutValue(unit.Value,"position",pos.Value);
                N.Call(units.Value,"SetValueImpl",unit.Value,(P)(&first));
            }
            CheckLocalPosition(root);
        }

        static unsafe void CheckLocalPosition(P root)
        {
            int first=0;
            using(var units=new N.Ref(N.Field(root,"units")))
            using(var unit=new N.Ref(N.ExactObject(N.Call(units.Value,"GetValueImpl",(P)(&first)),N.Class("Utility.UnitSaveData"))))
            using(var pos=new N.Ref(N.ExactObject(N.Field(unit.Value,"position"),N.Class("Unity.Mathematics.float3"))))
                Require(N.Float(N.Field(pos.Value,"x"))==13.5f && N.Float(N.Field(pos.Value,"y"))==-0.25f &&
                    N.Float(N.Field(pos.Value,"z"))==18.75f,"test position changed");
        }

        internal static void CheckRebuild(byte[] plain,Action<string> log)
        {
            var reader=new WorldRecordReader();
            int binary=-1;
            try
            {
                Require(N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")),"wrong thread");
                binary=WorldSchemaCheck.Inspect(plain).FirstBinaryLength;
                using(var value=reader.RebuildSample(plain))
                {
                    reader.Stage="values";
                    P root=N.ExactObject(value.Value,N.Class(Save));
                    Require(N.Int(N.Field(root,"missionIndex"))==-119 && N.Int(N.Field(root,"mapSeed"))==381 &&
                        N.Int(N.Field(root,"difficultyIndex"))==5,"sample values changed");
                    CheckLocalPosition(root);
                    reader.Stage="rewrite";
                    int capacity=Math.Min(65536,N.Int(N.StaticField(Codec,"MaximumFileBytes")));
                    using(var buffer=new N.SaveBuffer(capacity))
                    {
                        int length=WithStream(buffer.Value,capacity,true,
                            stream=>N.Static(Codec,"WriteGame",stream,value.Value));
                        reader.Stage="compare";
                        var after=WorldEnvelope.Unpack(buffer.Copy(length));
                        Require(after.Length==plain.Length,"sample length changed");
                        for(int i=0;i<plain.Length;i++)Require(plain[i]==after[i],"record changed");
                    }
                }
                log("Native rebuild sample (synthetic): records="+reader.Objects+" fields="+reader.Written+
                    " binaryBytes="+binary+" plainBytes="+plain.Length+" equal=True");
            }
            catch(Exception ex)
            {
                log("Native rebuild unavailable: stage="+reader.Stage+" type="+reader.OwnerId+
                    " key="+reader.Key+" binaryBytes="+binary+" error="+ex.GetType().Name);
            }
        }
    }
}
