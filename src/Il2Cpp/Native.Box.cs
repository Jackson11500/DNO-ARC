using System;
using System.Reflection;
using System.Runtime.InteropServices;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Inspect closed runtime types rather than constructing a generic method
    // or guessing the layout of ECS structs. No unmanaged buffers or offsets.
    internal static unsafe partial class Native
    {
        [DllImport(Lib)] static extern uint il2cpp_method_get_flags(P method, out uint implementationFlags);

        // Match the offline metadata notation. FullName alone includes assembly
        // versions for closed types, and is null for open type parameters.
        static string Shape(P type, int depth)
        {
            Need(type, "runtime type");
            if (depth > 8 || Bool(Call(type, "get_ContainsGenericParameters")))
                throw new InvalidOperationException("Open or recursive IL2CPP signature");
            if (Bool(Call(type, "get_IsByRef")))
                return Shape(Call(type, "GetElementType"), depth + 1) + "&";
            if (!Bool(Call(type, "get_IsGenericType")))
                return Text(Call(type, "get_FullName")).Replace('+', '/');
            P definition = Call(type, "GetGenericTypeDefinition");
            string name = Text(Call(definition, "get_FullName")).Replace('+', '/');
            P arguments = Call(type, "GetGenericArguments");
            int count = Int(Call(arguments, "get_Length"));
            if (count < 1 || count > 16) throw new InvalidOperationException("Unexpected generic arity");
            var names = new string[count];
            for (int i = 0; i < count; ++i)
                names[i] = Shape(Call(arguments, "GetValueImpl", (P)(&i)), depth + 1);
            return name + "<" + string.Join(",", names) + ">";
        }

        static string ShapeOf(P type)
        {
            return Shape(il2cpp_type_get_object(Need(type, "type descriptor")), 0);
        }

        internal static string FieldShape(string type, string field)
        {
            P f = Need(il2cpp_class_get_field_from_name(Class(type), field), field);
            return ShapeOf(il2cpp_field_get_type(f));
        }

        // Copy an IL2CPP-owned Int32[] through its runtime's exact Marshal
        // overload. The source stays rooted by the caller for this call.
        internal static int[] CopyFog(P array,int cells)
        {
            P method=ExactMethod(Class("System.Runtime.InteropServices.Marshal"),"Copy",true,"System.Void",
                "System.Int32[]","System.Int32","System.IntPtr","System.Int32");
            ExactObject(array,ParameterClass(method,0));
            if(cells<1 || cells>4194304 || Int(Call(array,"get_Length"))!=cells)
                throw new InvalidOperationException("Invalid native fog grid");
            var result=new int[cells];
            CopyFogInto(method,array,result);
            return result;
        }

        static void CopyFogInto(P method,P array,int[] result)
        {
            int cells=result.Length;
            fixed(int* target=result)
            {
                P error,destination=(P)target;
                int start=0;
                P* args=stackalloc P[4];
                args[0]=array;
                args[1]=(P)(&start);
                args[2]=(P)(&destination);
                args[3]=(P)(&cells);
                il2cpp_runtime_invoke(method,P.Zero,args,out error);
                if(error!=P.Zero)throw new InvalidOperationException("Native fog copy failed");
            }
        }

        // Reuse one IL2CPP Int32[] for every equal sized page of both
        // layers. The caller supplies its own per-layer CoreCLR page.
        internal sealed class FogPage : IDisposable
        {
            readonly P mapType,read,copy;
            readonly Ref array;
            readonly int length;

            internal FogPage(P slice,int cells)
            {
                if(cells<1 || cells>131072)throw new InvalidOperationException("Invalid native fog grid");
                length=cells;
                mapType=ObjectClass(slice);
                read=ExactMethod(mapType,"CopyTo",false,"System.Void","System.Int32[]");
                copy=ExactMethod(Class("System.Runtime.InteropServices.Marshal"),"Copy",true,"System.Void",
                    "System.Int32[]","System.Int32","System.IntPtr","System.Int32");
                if(ParameterClass(read,0)!=ParameterClass(copy,0))
                    throw new InvalidOperationException("Invalid native fog grid");
                array=new Ref(Need(il2cpp_array_new(Class("System.Int32"),(UIntPtr)(uint)length),"fog page"));
            }

            internal void Read(P slice,int[] destination)
            {
                P value=ExactObject(array.Value,ParameterClass(read,0)),error;
                ExactObject(slice,mapType);
                if(destination.Length!=length || Int(Call(value,"get_Length"))!=length ||
                    !Bool(ValueCall(slice,"get_IsCreated")) || Int(ValueCall(slice,"get_Length"))!=length)
                    throw new InvalidOperationException("Invalid native fog grid");
                il2cpp_runtime_invoke(read,Unbox(slice),&value,out error);
                if(error!=P.Zero)throw new InvalidOperationException("Native fog copy failed");
                CopyFogInto(copy,value,destination);
            }

            public void Dispose(){array.Dispose();}
        }

        // The caller owns only the managed transfer array and the boxed
        // NativeArray view. Never free or resize the game's backing storage.
        internal static Ref FogValues(int[] data)
        {
            if(data==null || data.Length==0 || data.Length>4194304)
                throw new InvalidOperationException("Invalid native fog grid");
            P method=ExactMethod(Class("System.Runtime.InteropServices.Marshal"),"Copy",true,"System.Void",
                "System.IntPtr","System.Int32[]","System.Int32","System.Int32");
            int length=data.Length;
            var result=new Ref(Need(il2cpp_array_new(Class("System.Int32"),(UIntPtr)(uint)length),"fog values"));
            try
            {
                P array=ExactObject(result.Value,ParameterClass(method,1));
                if(Int(Call(array,"get_Length"))!=length)throw new InvalidOperationException("Invalid native fog grid");
                fixed(int* source=data)
                {
                    P error,address=(P)source;
                    int start=0;
                    P* args=stackalloc P[4];
                    args[0]=(P)(&address);
                    args[1]=array;
                    args[2]=(P)(&start);
                    args[3]=(P)(&length);
                    il2cpp_runtime_invoke(method,P.Zero,args,out error);
                    if(error!=P.Zero)throw new InvalidOperationException("Native fog copy failed");
                }
                return result;
            }
            catch {result.Dispose();throw;}
        }

        internal static void WriteFog(P view,P buffer,P data,int offset,int count)
        {
            P copy=ExactMethod(ObjectClass(view),"CopyFrom",false,"System.Void","System.Int32[]");
            P upload=ExactMethod(Class("UnityEngine.ComputeBuffer"),"SetData",false,"System.Void",
                "System.Array","System.Int32","System.Int32","System.Int32");
            ExactObject(buffer,Class("UnityEngine.ComputeBuffer"));
            ExactObject(data,ParameterClass(copy,0));
            if(offset<0 || count<1 || count>4194304 || offset>4194304-count ||
                !Bool(ValueCall(view,"get_IsCreated")) || Int(ValueCall(view,"get_Length"))!=count ||
                Int(Call(data,"get_Length"))!=count || !Bool(Call(buffer,"IsValid")) ||
                Int(Call(buffer,"get_stride"))!=4 || Int(Call(buffer,"get_count"))<offset+count)
                throw new InvalidOperationException("Invalid native fog buffer");
            P error;
            il2cpp_runtime_invoke(copy,Unbox(view),&data,out error);
            if(error!=P.Zero)throw new InvalidOperationException("Native fog copy failed");
            int start=0;
            P* args=stackalloc P[4];
            args[0]=data;
            args[1]=(P)(&start);
            args[2]=(P)(&offset);
            args[3]=(P)(&count);
            il2cpp_runtime_invoke(upload,buffer,args,out error);
            if(error!=P.Zero)throw new InvalidOperationException("Native fog upload failed");
        }

        // An exact overload lookup is also needed for ReadOnly(System.Type)
        // and CreateEntityQuery(ComponentType[]) on the current ECS runtime.
        internal static P ExactMethod(P klass, string name, bool isStatic, string result, params string[] args)
        {
            for (P k = Need(klass, "method class"); k != P.Zero; k = il2cpp_class_get_parent(k))
            {
                P iter = P.Zero, m, match = P.Zero;
                while ((m = il2cpp_class_get_methods(k, ref iter)) != P.Zero)
                {
                    uint flags;
                    if (il2cpp_method_get_param_count(m) != args.Length || il2cpp_method_is_generic(m) != 0 ||
                        Marshal.PtrToStringAnsi(il2cpp_method_get_name(m)) != name ||
                        ((il2cpp_method_get_flags(m, out flags) & 16) != 0) != isStatic) continue;
                    int i = 0;
                    while (i < args.Length && ShapeOf(il2cpp_method_get_param(m, (uint)i)) == args[i]) ++i;
                    if (i != args.Length || ShapeOf(il2cpp_method_get_return_type(m)) != result) continue;
                    if (match != P.Zero) throw new AmbiguousMatchException(Name(k) + "." + name);
                    match = m;
                }
                if (match != P.Zero) return match;
            }
            throw new MissingMethodException(Name(klass), name + "(" + string.Join(",", args) + ") -> " + result);
        }

        // NativeReference.Equals can compare the pointed-to values. Check
        // storage identity via the declared pointer field instead. Do not
        // dereference or publish the pointer, including in diagnostics.
        static P FormationStorage(P reference,string element)
        {
            if(BoxShape(reference)!="Unity.Collections.NativeReference`1<"+element+">")
                throw new InvalidOperationException("Unexpected formation storage");
            P field=Need(il2cpp_class_get_field_from_name(ObjectClass(reference),"m_Data"),"formation storage");
            if((il2cpp_field_get_flags(field)&16)!=0 || ShapeOf(il2cpp_field_get_type(field))!="System.Void*")
                throw new InvalidOperationException("Unexpected formation reference");
            P value;
            il2cpp_field_get_value(reference,field,out value);
            return Need(value,"formation data");
        }

        internal static bool SameFormationReference(P left,P right,string element)
        {
            return FormationStorage(left,element)==FormationStorage(right,element);
        }

        static P FormationTarget(P utility)
        {
            const string type="Utility.NativeContainers.NativeFormationUtility";
            ExactObject(utility,Class(type));
            using(var target=new Ref(Field(utility,"_targetData")))
                return FormationStorage(target.Value,type+"/TargetData");
        }

        internal static bool SameFormationTarget(P left,P right)
        {
            return FormationTarget(left)==FormationTarget(right);
        }

        [DllImport(Lib)] static extern int il2cpp_class_value_size(P klass,out uint alignment);

        internal static int LocalArgumentSize(P klass)
        {
            ValueClass(klass);
            uint alignment;
            int bytes=il2cpp_class_value_size(klass,out alignment);
            if(bytes<=0 || bytes>4096)throw new InvalidOperationException("Unexpected local value size");
            return bytes;
        }

        // For synchronous native producers only. The caller owns a readable
        // value for this call. Never use the copy for incoming network bytes.
        internal static Ref BoxLocalArgument(P klass,P source,int size)
        {
            if(source==P.Zero || LocalArgumentSize(klass)!=size)
                throw new InvalidOperationException("Unexpected local argument size");
            return new Ref(ExactObject(Need(il2cpp_value_box(klass,source),"local argument"),klass));
        }

        internal static P ParameterClass(P method, uint index)
        {
            if (index >= il2cpp_method_get_param_count(Need(method, "method"))) throw new ArgumentOutOfRangeException("index");
            return Need(il2cpp_class_from_type(Need(il2cpp_method_get_param(method, index), "parameter")), "parameter class");
        }

        internal static P ReturnClass(P method)
        {
            return Need(il2cpp_class_from_type(Need(il2cpp_method_get_return_type(Need(method, "method")), "return type")),
                "return class");
        }

        internal static void ValueClass(P klass)
        {
            if (il2cpp_class_is_valuetype(Need(klass, "value class")) == 0)
                throw new InvalidOperationException("Not a value type: " + Name(klass));
        }

        internal static int EnumInt(string type,string member)
        {
            using(var field=new Ref(ExactObject(StaticField(type,member),Class(type))))
                return Int(ExactObject(Field(field.Value,"value__"),Class("System.Int32")));
        }

        internal static int EnumByte(string type,string member)
        {
            using(var field=new Ref(ExactObject(StaticField(type,member),Class(type))))
            {
                P raw=ExactObject(Field(field.Value,"value__"),Class("System.Byte"));
                return Marshal.ReadByte(Unbox(raw));
            }
        }

        internal static P ExactObject(P value, P klass)
        {
            if (ObjectClass(value) != Need(klass, "expected class"))
                throw new InvalidOperationException("Expected " + Name(klass) + ", got " + Name(ObjectClass(value)));
            return value;
        }

        internal static P EmptyBox(P klass)
        {
            ValueClass(klass);
            // Only allocate storage. The caller invokes the checked native
            // value-type constructor and must dispose the resulting value.
            return ExactObject(Need(il2cpp_object_new(klass), "boxed value"), klass);
        }

        internal static ulong ReadUInt64(P obj)
        {
            return *(ulong*)Unbox(ExactObject(obj, Class("System.UInt64")));
        }

        // The two five-argument Create overloads differ in the fourth
        // argument. Never select one by arity or manufacture an Entity.
        // The native movement overload ends in two float2 values. Attack
        // has the same arity but takes an Entity before its destination.
        internal static Ref CreateMovement(int group,string operation,float x,float z,float dx,float dz)
        {
            if(operation!="ForceMove" && operation!="AttackInMove" && operation!="Patrol")
                throw new InvalidOperationException("Invalid native movement");
            const string queue="Components.RawComponents.FightComponents.UnitQueueCommand",
                kind="Utility.EnumsStorage.UnitQueueCommandType",skill="Utility.EnumsStorage.UnitSkillType",
                vector="Unity.Mathematics.float2";
            P type=Class(queue);
            P method=ExactMethod(type,"Create",true,queue,"System.Int32",kind,skill,vector,vector);
            using(var action=new Ref(ExactObject(StaticField(kind,operation),Class(kind))))
            using(var none=new Ref(ExactObject(StaticField(skill,"None"),Class(skill))))
            using(var point=new Ref(EmptyBox(Class(vector))))
            using(var direction=new Ref(EmptyBox(Class(vector))))
            {
                PutFloat(point.Value,"x",x);
                PutFloat(point.Value,"y",z);
                PutFloat(direction.Value,"x",dx);
                PutFloat(direction.Value,"y",dz);
                P* values=stackalloc P[5];
                values[0]=(P)(&group);
                values[1]=Unbox(action.Value);
                values[2]=Unbox(none.Value);
                values[3]=Unbox(point.Value);
                values[4]=Unbox(direction.Value);
                P exception;
                P result=il2cpp_runtime_invoke(method,P.Zero,values,out exception);
                if(exception!=P.Zero)throw new InvalidOperationException("Native movement construction failed");
                return new Ref(ExactObject(result,type));
            }
        }

        // EnqueueCommand carries the player's replace/append intent separately
        // from the per-unit queue record. Only the target overload takes Entity.
        internal static Ref CreateEnqueue(bool append,string operation,P target)
        {
            const string command="Systems.FightSystems.UnitCommandSystem/EnqueueCommand",
                skill="Utility.EnumsStorage.UnitSkillType",kind="Utility.EnumsStorage.UnitQueueCommandType",
                entity="Unity.Entities.Entity",flag="System.Boolean";
            if((operation=="Attack")!=(target!=P.Zero) || (operation!="Attack" &&
                operation!="ForceMove" && operation!="AttackInMove" && operation!="Patrol"))
                throw new InvalidOperationException("Invalid native enqueue intent");
            P type=Class(command);
            ValueClass(type);
            P create=target==P.Zero ? ExactMethod(type,"Create",true,command,flag,skill,kind) :
                ExactMethod(type,"Create",true,command,flag,entity,skill,kind);
            using(var action=new Ref(ExactObject(StaticField(kind,operation),Class(kind))))
            using(var none=new Ref(ExactObject(StaticField(skill,"None"),Class(skill))))
            {
                byte add=(byte)(append?1:0);
                P* args=stackalloc P[4];
                int i=0;
                args[i++]=(P)(&add);
                if(target!=P.Zero)args[i++]=Unbox(ExactObject(target,Class(entity)));
                args[i++]=Unbox(none.Value);
                args[i]=Unbox(action.Value);
                P error;
                P result=il2cpp_runtime_invoke(create,P.Zero,args,out error);
                if(error!=P.Zero)throw new InvalidOperationException("Native enqueue construction failed");
                return new Ref(ExactObject(result,type));
            }
        }

        internal static P CreateAttack(int group,P entity,P point)
        {
            const string queue="Components.RawComponents.FightComponents.UnitQueueCommand",
                kind="Utility.EnumsStorage.UnitQueueCommandType", skill="Utility.EnumsStorage.UnitSkillType",
                actor="Unity.Entities.Entity", vector="Unity.Mathematics.float2";
            P type=Class(queue);
            P method=ExactMethod(type,"Create",true,queue,"System.Int32",kind,skill,actor,vector);
            using(var attack=new Ref(ExactObject(StaticField(kind,"Attack"),Class(kind))))
            using(var none=new Ref(ExactObject(StaticField(skill,"None"),Class(skill))))
            {
                P* values=stackalloc P[5];
                values[0]=(P)(&group);
                values[1]=Unbox(attack.Value);
                values[2]=Unbox(none.Value);
                values[3]=Unbox(ExactObject(entity,Class(actor)));
                values[4]=Unbox(ExactObject(point,Class(vector)));
                P exception;
                P result=il2cpp_runtime_invoke(method,P.Zero,values,out exception);
                if(exception!=P.Zero) throw new InvalidOperationException("Native attack construction failed");
                return ExactObject(result,type);
            }
        }

        // Heal is an entity cast. Read back the exact enum, entity generation
        // and group from the native copy before lending it to the queue.
        internal static Ref CreateHeal(int group,P entity,ulong token)
        {
            const string queue="Components.RawComponents.FightComponents.UnitQueueCommand",
                kind="Utility.EnumsStorage.UnitQueueCommandType",skill="Utility.EnumsStorage.UnitSkillType",
                actor="Unity.Entities.Entity";
            P type=Class(queue);
            P method=ExactMethod(type,"Create",true,queue,"System.Int32",kind,skill,actor);
            using(var cast=new Ref(ExactObject(StaticField(kind,"Cast"),Class(kind))))
            using(var heal=new Ref(ExactObject(StaticField(skill,"Heal"),Class(skill))))
            {
                P* values=stackalloc P[4];
                values[0]=(P)(&group);
                values[1]=Unbox(cast.Value);
                values[2]=Unbox(heal.Value);
                values[3]=Unbox(ExactObject(entity,Class(actor)));
                P exception;
                P result=il2cpp_runtime_invoke(method,P.Zero,values,out exception);
                if(exception!=P.Zero)throw new InvalidOperationException("Native heal construction failed");
                var copy=new Ref(ExactObject(result,type));
                try
                {
                    using(var target=new Ref(ExactObject(Field(copy.Value,"entity"),Class(actor))))
                    using(var actualKind=new Ref(ExactObject(Field(copy.Value,"commandType"),Class(kind))))
                    using(var actualSkill=new Ref(ExactObject(Field(copy.Value,"sourceSkill"),Class(skill))))
                    {
                        P integer=Class("System.Int32");
                        if(ReadUInt64(Field(target.Value,"m_RawData"))!=token ||
                            Int(ExactObject(Field(copy.Value,"groupId"),integer))!=group ||
                            Int(ExactObject(Field(actualKind.Value,"value__"),integer))!=EnumInt(kind,"Cast") ||
                            Int(ExactObject(Field(actualSkill.Value,"value__"),integer))!=EnumInt(skill,"Heal"))
                            throw new InvalidOperationException("Native heal readback mismatch");
                    }
                    return copy;
                }
                catch { copy.Dispose();throw; }
            }
        }

        // Construct only a closed value copy. The caller reads the target back
        // and rechecks the current actor generations before any ECS mutation.
        internal static Ref CreateGroundAttack(float x,float z)
        {
            const string vector="Unity.Mathematics.float2",component="Components.RawComponents.InAttackPoint";
            P pair=ExactMethod(Class(vector),".ctor",false,"System.Void","System.Single","System.Single");
            P attack=ExactMethod(Class(component),".ctor",false,"System.Void",vector);
            using(var point=new Ref(EmptyBox(Class(vector))))
            {
                P* args=stackalloc P[2];
                args[0]=(P)(&x);args[1]=(P)(&z);
                P exception;
                il2cpp_runtime_invoke(pair,Unbox(point.Value),args,out exception);
                if(exception!=P.Zero)throw new InvalidOperationException("Native point construction failed");
                var box=new Ref(EmptyBox(Class(component)));
                try
                {
                    args[0]=Unbox(point.Value);
                    il2cpp_runtime_invoke(attack,Unbox(box.Value),args,out exception);
                    if(exception!=P.Zero)throw new InvalidOperationException("Native point construction failed");
                    return box;
                }
                catch { box.Dispose();throw; }
            }
        }

        internal static string BoxShape(P boxed)
        {
            return ShapeOf(il2cpp_class_get_type(ObjectClass(boxed)));
        }

        internal static P ReadOnlyComponent(string name)
        {
            var method=ExactMethod(Class("Unity.Entities.ComponentType"),"ReadOnly",true,
                "Unity.Entities.ComponentType","System.Type");
            return InvokeQueryMethod(method,P.Zero,TypeOf(name));
        }

        // The two arguments are existing boxed value types. The caller
        // resolves the complete signature, including the receiver type.
        internal static P ComponentCall(P method,P receiver,P entity,P component)
        {
            P error;
            P* args=stackalloc P[2];
            args[0]=Unbox(entity);
            args[1]=Unbox(component);
            P result=il2cpp_runtime_invoke(method,Unbox(receiver),args,out error);
            if(error!=P.Zero)throw new InvalidOperationException("ECS component invocation failed");
            return Need(result,"component result");
        }

        // Only the game's existing, enableable Selected tag can be changed
        // for a command. Never add or remove an ECS component here.
        internal sealed class SelectionFlag : IDisposable
        {
            const string Component="Unity.Entities.ComponentType",Manager="Unity.Entities.EntityManager",
                Entity="Unity.Entities.Entity",Flag="System.Boolean";
            readonly Ref type;
            readonly P has,read,write;

            internal SelectionFlag()
            {
                P component=Class(Component),manager=Class(Manager);
                P method=ExactMethod(component,"ReadWrite",true,Component,"System.Type");
                ExactMethod(component,"get_IsEnableable",false,Flag);
                ExactMethod(component,"get_IsZeroSized",false,Flag);
                has=ExactMethod(manager,"HasComponent",false,Flag,Entity,Component);
                read=ExactMethod(manager,"IsComponentEnabled",false,Flag,Entity,Component);
                write=ExactMethod(manager,"SetComponentEnabled",false,"System.Void",Entity,Component,Flag);
                type=new Ref(ExactObject(InvokeQueryMethod(method,P.Zero,TypeOf("Components.RawComponents.Selected")),component));
                try
                {
                    if(!Bool(ValueCall(type.Value,"get_IsEnableable")) || !Bool(ValueCall(type.Value,"get_IsZeroSized")))
                        throw new InvalidOperationException("Selected must be an enableable tag");
                }
                catch {Dispose();throw;}
            }

            internal bool Read(P manager,P entity)
            {
                if(!Bool(ComponentCall(has,manager,entity,type.Value)))
                    throw new InvalidOperationException("Missing Selected tag");
                return Bool(ExactObject(ComponentCall(read,manager,entity,type.Value),Class(Flag)));
            }

            internal void Set(P manager,P entity,bool enabled)
            {
                byte value=(byte)(enabled?1:0);
                P* args=stackalloc P[3];
                args[0]=Unbox(entity);
                args[1]=Unbox(type.Value);
                args[2]=(P)(&value);
                P error;
                il2cpp_runtime_invoke(write,Unbox(manager),args,out error);
                if(error!=P.Zero)throw new InvalidOperationException("Selected write failed");
            }
            public void Dispose(){type.Dispose();}
        }

        internal static byte ComponentByte(P value)
        {
            return Marshal.ReadByte(Unbox(ExactObject(value,Class("System.Byte"))));
        }

        static P InvokeQueryMethod(P method, P self, P parameter)
        {
            P exception;
            P result = il2cpp_runtime_invoke(method, self, &parameter, out exception);
            if (exception != P.Zero)
                throw new InvalidOperationException("ECS query threw " + Name(ObjectClass(exception)));
            return Need(result, "query result");
        }

        // Keep the exact overloads local to the contract. No mutation of
        // Native.Method's name/arity cache for the other overloads.
        internal sealed class SingletonReader
        {
            readonly P readOnly, create, component, query, manager;
            internal SingletonReader()
            {
                component = Class("Unity.Entities.ComponentType");
                manager = Class("Unity.Entities.EntityManager");
                query = Class("Unity.Entities.EntityQuery");
                ValueClass(component);
                ValueClass(manager);
                ValueClass(query);
                readOnly = ExactMethod(component, "ReadOnly", true, "Unity.Entities.ComponentType", "System.Type");
                create = ExactMethod(manager, "CreateEntityQuery", false, "Unity.Entities.EntityQuery", "Unity.Entities.ComponentType[]");
                ExactMethod(query, "CalculateEntityCount", false, "System.Int32");
                ExactMethod(query, "Dispose", false, "System.Void");
            }

            internal P Open(P managerValue, string marker)
            {
                ExactObject(managerValue, manager);
                P read = ExactObject(InvokeQueryMethod(readOnly, P.Zero, TypeOf(marker)), component);
                P array = Need(il2cpp_array_new(component, (UIntPtr)1u), "component array");
                int i = 0;
                Call(array, "SetValueImpl", read, (P)(&i));
                return ExactObject(InvokeQueryMethod(create, Unbox(managerValue), array), query);
            }

            internal int Count(P managerValue, string marker)
            {
                P value = Open(managerValue,marker);
                try { return Int(ValueCall(value, "CalculateEntityCount")); }
                finally { ValueCall(value, "Dispose"); }
            }
        }
    }
}
