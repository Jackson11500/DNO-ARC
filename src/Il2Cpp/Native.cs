using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Access Unity's published IL2CPP API in the current game process. Resolve
    // classes and overloads by name; never assume managed object/field offsets.
    internal static unsafe partial class Native
    {
        const string Lib = "GameAssembly.dll";
        [DllImport(Lib)] static extern P il2cpp_domain_get();
        [DllImport(Lib)] static extern P il2cpp_domain_assembly_open(P domain, string name);
        [DllImport(Lib)] static extern P il2cpp_assembly_get_image(P assembly);
        [DllImport(Lib)] static extern P il2cpp_class_from_name(P image, string ns, string name);
        [DllImport(Lib)] static extern P il2cpp_class_get_type(P klass);
        [DllImport(Lib)] static extern P il2cpp_type_get_object(P type);
        [DllImport(Lib)] static extern P il2cpp_class_get_parent(P klass);
        [DllImport(Lib)] static extern P il2cpp_class_get_name(P klass);
        [DllImport(Lib)] static extern P il2cpp_class_get_methods(P klass, ref P iter);
        [DllImport(Lib)] static extern P il2cpp_class_get_nested_types(P klass, ref P iter);
        [DllImport(Lib)] static extern P il2cpp_method_get_name(P method);
        [DllImport(Lib)] static extern uint il2cpp_method_get_param_count(P method);
        [DllImport(Lib)] static extern byte il2cpp_method_is_generic(P method);
        [DllImport(Lib)] static extern P il2cpp_method_get_param(P method, uint n);
        [DllImport(Lib)] static extern P il2cpp_class_from_type(P type);
        [DllImport(Lib)] static extern P il2cpp_object_get_class(P obj);
        [DllImport(Lib)] static extern P il2cpp_object_new(P klass);
        [DllImport(Lib)] static extern byte il2cpp_class_is_valuetype(P klass);
        [DllImport(Lib)] static extern byte il2cpp_class_is_assignable_from(P target,P actual);
        [DllImport(Lib)] static extern uint il2cpp_field_get_flags(P field);
        [DllImport(Lib)] static extern void il2cpp_field_set_value_object(P obj,P field,P value);
        [DllImport(Lib)] static extern P il2cpp_value_box(P klass,P data);
        [DllImport(Lib)] static extern P il2cpp_array_new(P klass,UIntPtr length);
        [DllImport(Lib)] static extern P il2cpp_object_unbox(P obj);
        // IL2CPP metadata names are UTF-8. The first character of the native
        // settings field is Cyrillic U+0441, not the ASCII letter c.
        [DllImport(Lib)] static extern P il2cpp_class_get_field_from_name(P klass, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        [DllImport(Lib)] static extern P il2cpp_field_get_type(P field);
        [DllImport(Lib)] static extern P il2cpp_method_get_return_type(P method);
        [DllImport(Lib)] static extern void il2cpp_field_get_value(P obj,P field,out P value);
        [DllImport(Lib)] static extern P il2cpp_field_get_value_object(P field, P obj);
        [DllImport(Lib)] static extern P il2cpp_runtime_invoke(P method, P obj, P* argv, out P error);
        [DllImport(Lib)] static extern P il2cpp_string_new_utf16([MarshalAs(UnmanagedType.LPWStr)] string value, int length);
        [DllImport(Lib)] static extern int il2cpp_string_length(P value);
        [DllImport(Lib)] static extern P il2cpp_string_chars(P value);
        [DllImport(Lib)] static extern P il2cpp_gchandle_new(P obj, byte pinned);
        [DllImport(Lib)] static extern P il2cpp_gchandle_get_target(P handle);
        [DllImport(Lib)] static extern void il2cpp_gchandle_free(P handle);

        static readonly Dictionary<string,P> classes = new Dictionary<string,P>();
        static readonly Dictionary<Tuple<P,string,int>,P> methods = new Dictionary<Tuple<P,string,int>,P>();
        internal static P Need(P p, string what)
        {
            if (p==P.Zero) throw new InvalidOperationException("Missing IL2CPP " + what);
            return p;
        }
        internal static P Class(string fullName)
        {
            P result;
            if (classes.TryGetValue(fullName,out result)) return result;
            int nested = fullName.LastIndexOf('/');
            if (nested >= 0)
            {
                string klass = fullName.Substring(0,nested);
                P parent = Class(klass), iter = P.Zero, child;
                string wanted = fullName.Substring(nested+1);
                result = P.Zero;
                while ((child=il2cpp_class_get_nested_types(parent,ref iter))!=P.Zero)
                {
                    if (Name(child)!=wanted) continue;
                    if (result!=P.Zero) throw new AmbiguousMatchException(fullName);
                    result=child;
                }
                return classes[fullName]=Need(result,fullName);
            }
            string assembly = fullName=="Door407.DOTS.Core.Runtime.Components.ObjectId" ||
                fullName=="Door407.DOTS.Core.Runtime.Components.PrefabsMapSingleton" ?
                "Door407.DOTS.Core.Runtime.Components" :
                fullName.StartsWith("TMPro.",StringComparison.Ordinal) ? "Unity.TextMeshPro" :
                fullName.StartsWith("System.",StringComparison.Ordinal) ? "mscorlib" :
                fullName=="Unity.Jobs.JobHandle" || fullName.StartsWith("Unity.Collections.",StringComparison.Ordinal) ? "UnityEngine.ManagedKernelModule" :
                fullName.StartsWith("Unity.Entities.",StringComparison.Ordinal) ? "Unity.Entities" :
                fullName.StartsWith("Unity.Transforms.",StringComparison.Ordinal) ? "Unity.Transforms" :
                fullName.StartsWith("Unity.Mathematics.",StringComparison.Ordinal) ? "UnityEngine.MathematicsModule" :
                fullName.StartsWith("DNO.Input.",StringComparison.Ordinal) ? "DNO.Input" :
                fullName.StartsWith("UnityEngine.EventSystems.",StringComparison.Ordinal) ? "UnityEngine.UI" :
                fullName=="UnityEngine.GUIUtility" ? "UnityEngine.IMGUIModule" :
                fullName=="UnityEngine.Canvas" ? "UnityEngine.UIModule" :
                fullName.StartsWith("UnityEngine.UI.",StringComparison.Ordinal) ? "UnityEngine.UI" :
                fullName.StartsWith("UnityEngine.",StringComparison.Ordinal) ? "UnityEngine.CoreModule" : "DNO.Main";
            P domain = Need(il2cpp_domain_get(),"domain");
            P module = Need(il2cpp_domain_assembly_open(domain,assembly+".dll"),assembly);
            var image = Need(il2cpp_assembly_get_image(module),assembly+" image");
            int split = fullName.LastIndexOf('.');
            result = Need(il2cpp_class_from_name(image,fullName.Substring(0,split),fullName.Substring(split+1)),fullName);
            return classes[fullName] = result;
        }
        internal static P TypeOf(string name)
        {
            return Need(il2cpp_type_get_object(Need(il2cpp_class_get_type(Class(name)),name)),name+" System.Type");
        }
        internal static P ObjectClass(P obj) { return Need(il2cpp_object_get_class(Need(obj,"receiver")),"class"); }
        static string Name(P klass) { return Marshal.PtrToStringAnsi(il2cpp_class_get_name(klass)); }
        static P Method(P klass, string name, int argc)
        {
            var key = Tuple.Create(klass,name,argc);
            P hit;
            if(methods.TryGetValue(key,out hit)) return hit;
            for(P k=klass; k!=P.Zero; k=il2cpp_class_get_parent(k))
            {
                P iter=P.Zero, m, match=P.Zero;
                while ((m=il2cpp_class_get_methods(k,ref iter))!=P.Zero)
                {
                    if(il2cpp_method_get_param_count(m)!=argc || il2cpp_method_is_generic(m)!=0 ||
                        Marshal.PtrToStringAnsi(il2cpp_method_get_name(m))!=name) continue;
                    if((name=="GetComponent"||name=="AddComponent"||name=="GetExistingSystemManaged"||name=="CreateInstance") && argc==1 &&
                        Name(Need(il2cpp_class_from_type(il2cpp_method_get_param(m,0)),"argument"))!="Type") continue;
                    if(match!=P.Zero) throw new AmbiguousMatchException(Name(k)+"."+name);
                    match=m;
                }
                if(match!=P.Zero) return methods[key]=match;
            }
            throw new MissingMethodException(Name(klass),name+"/"+argc);
        }
        static P Invoke(P klass, P obj, string name, P[] args)
        {
            var method=Method(klass,name,args.Length);
            P exception,result;
            fixed(P* pointers=args) result=il2cpp_runtime_invoke(method,obj,pointers,out exception);
            if(exception!=P.Zero)
                throw new InvalidOperationException(Name(klass)+"."+name+" threw "+Name(ObjectClass(exception)));
            return result;
        }
        internal static P Call(P obj,string name,params P[] args) { return Invoke(ObjectClass(obj),obj,name,args); }
        internal static P Static(string klass,string name,params P[] args) { return Invoke(Class(klass),P.Zero,name,args); }
        internal static P Unbox(P obj)
        {
            if(il2cpp_class_is_valuetype(ObjectClass(obj))==0) throw new InvalidOperationException("Expected boxed value");
            return Bytes(obj);
        }
        internal static P ValueCall(P boxed,string name,params P[] args)
        {
            return Invoke(ObjectClass(boxed),Unbox(boxed),name,args);
        }
        internal static P New(string klass)
        {
            P k=Class(klass);
            if(il2cpp_class_is_valuetype(k)!=0 || il2cpp_class_is_assignable_from(Class("UnityEngine.Object"),k)!=0)
                throw new InvalidOperationException("Expected plain reference type");
            P value=Need(il2cpp_object_new(k),klass);
            Call(value,".ctor");
            return value;
        }
        internal static P NewInts(int[] values)
        {
            if(values==null || values.Length>65536)throw new ArgumentException("Invalid integer array");
            P k=Class("System.Int32");
            P array=Need(il2cpp_array_new(k,(UIntPtr)(uint)values.Length),"Int32[]");
            for(int i=0;i<values.Length;i++)
            {
                int value=values[i],index=i;
                P boxed=Need(il2cpp_value_box(k,(P)(&value)),"Int32");
                Call(array,"SetValueImpl",boxed,(P)(&index));
            }
            return array;
        }
        static P StatePointer(P box)
        {
            P klass=Class("System.Reflection.Pointer");
            if(ObjectClass(box)!=klass)throw new InvalidOperationException("Unverified ECS state pointer");
            P field=Need(il2cpp_class_get_field_from_name(klass,"_ptr"),"pointer member");
            if((il2cpp_field_get_flags(field)&16)!=0)throw new InvalidOperationException("Unverified ECS state pointer");
            P value;
            il2cpp_field_get_value(box,field,out value);
            return value;
        }

        internal static P StaticField(string klass,string member)
        {
            P f=Need(il2cpp_class_get_field_from_name(Class(klass),member),member);
            if((il2cpp_field_get_flags(f)&16)==0)throw new InvalidOperationException("Expected static field");
            return il2cpp_field_get_value_object(f,P.Zero);
        }
        [DllImport(Lib)] static extern void il2cpp_field_static_set_value(P field,P value);

        // Only the guest HUD's value-type mirror. Never write a resource
        // component, ResourceUtility directory or a game simulation tracker.
        internal static void PutResourceDisplay(P snapshot)
        {
            P field=Need(il2cpp_class_get_field_from_name(Class("Systems.GameStateSystems.GameState"),"ResourceState"),"ResourceState");
            P target=Class("Systems.GameStateSystems.ResourceState");
            if((il2cpp_field_get_flags(field)&0x70)!=16 || il2cpp_class_is_valuetype(target)==0 ||
                il2cpp_class_from_type(il2cpp_field_get_type(field))!=target || ObjectClass(snapshot)!=target)
                throw new InvalidOperationException("Invalid resource display");
            il2cpp_field_static_set_value(field,Unbox(snapshot));
        }

        // Compare the entire value before replacing the three HUD counters.
        // Preserve selection, current spell, camera and all other local fields.
        internal static P PopulationDisplay()
        {
            return StaticField("Systems.GameStateSystems.GameState","CommonState");
        }

        internal static void PutPopulationDisplay(P snapshot)
        {
            P field=Need(il2cpp_class_get_field_from_name(Class("Systems.GameStateSystems.GameState"),"CommonState"),"CommonState");
            P target=Class("Systems.GameStateSystems.CommonState");
            if((il2cpp_field_get_flags(field)&0x70)!=16 || il2cpp_class_is_valuetype(target)==0 ||
                il2cpp_class_from_type(il2cpp_field_get_type(field))!=target || ObjectClass(snapshot)!=target)
                throw new InvalidOperationException("Invalid population display");
            il2cpp_field_static_set_value(field,Unbox(snapshot));
        }

        static void WriteField(P obj,string member,P value,bool isValue)
        {
            P f=Need(il2cpp_class_get_field_from_name(ObjectClass(obj),member),member);
            P target=Need(il2cpp_class_from_type(il2cpp_field_get_type(f)),member);
            if((il2cpp_field_get_flags(f)&0x70)!=0 || (il2cpp_class_is_valuetype(target)!=0)!=isValue ||
                (value==P.Zero ? isValue : isValue ? ObjectClass(value)!=target :
                il2cpp_class_is_assignable_from(target,ObjectClass(value))==0))
                throw new InvalidOperationException("Invalid writable field " + member);
            il2cpp_field_set_value_object(obj,f,value);
        }
        internal static void PutReference(P obj,string member,P value) { WriteField(obj,member,value,false); }
        internal static void PutValue(P obj,string member,P boxed) { WriteField(obj,member,boxed,true); }
        internal static void PutInt(P obj,string member,int value)
        {
            PutValue(obj,member,il2cpp_value_box(Class("System.Int32"),(P)(&value)));
        }
        internal static void PutFloat(P obj,string member,float value)
        {
            if(float.IsNaN(value) || float.IsInfinity(value)) throw new ArgumentOutOfRangeException(member);
            PutValue(obj,member,il2cpp_value_box(Class("System.Single"),(P)(&value)));
        }
        internal static void PutBool(P obj,string member,bool value)
        {
            byte raw=(byte)(value ? 1 : 0);
            PutValue(obj,member,il2cpp_value_box(Class("System.Boolean"),(P)(&raw)));
        }
        internal static P NewObject(string name)
        {
            P obj=Need(il2cpp_object_new(Class("UnityEngine.GameObject")),"GameObject");
            Call(obj,".ctor",StringValue(name));
            return obj;
        }
        internal static P Field(P obj,string name)
        {
            P f=Need(il2cpp_class_get_field_from_name(ObjectClass(obj),name),name);
            return il2cpp_field_get_value_object(f,obj);
        }
        // Resolve the actual generic instantiations and ref parameters that
        // only have type indices in the static metadata. Never read offsets.
        static string TypeName(P type)
        {
            P runtimeType=Need(il2cpp_type_get_object(Need(type,"type")),"runtime type");
            return Text(Call(runtimeType,"get_FullName"));
        }
        internal static string FieldType(string klass,string name)
        {
            return TypeName(il2cpp_field_get_type(Need(il2cpp_class_get_field_from_name(Class(klass),name),name)));
        }
        internal static string Signature(string klass,string name,int arity)
        {
            P method=Method(Class(klass),name,arity);
            string[] parameters=new string[arity];
            for(uint i=0;i<arity;i++) parameters[i]=TypeName(il2cpp_method_get_param(method,i));
            return TypeName(il2cpp_method_get_return_type(method))+" ("+string.Join(", ",parameters)+")";
        }
        internal static P StringValue(string value)
        {
            return Need(il2cpp_string_new_utf16(value,value.Length),"string");
        }
        internal static string Text(P value)
        {
            if(value==P.Zero) return "";
            int n=il2cpp_string_length(value);
            if(n<0||n>4096) throw new InvalidOperationException("Invalid text length");
            return Marshal.PtrToStringUni(il2cpp_string_chars(value),n);
        }
        static P Bytes(P obj) { return Need(il2cpp_object_unbox(Need(obj,"boxed value")),"value"); }
        internal static bool Bool(P obj) { return Marshal.ReadByte(Bytes(obj))!=0; }
        internal static int Int(P obj) { return Marshal.ReadInt32(Bytes(obj)); }
        internal static float Float(P obj) { return *(float*)Bytes(obj); }
        internal static bool Alive(P obj) { return obj!=P.Zero && Bool(Static("UnityEngine.Object","op_Implicit",obj)); }
        internal static void SetInt(P obj,string name,int value) { Call(obj,name,(P)(&value)); }
        internal static void SetFloat(P obj,string name,float value) { Call(obj,name,(P)(&value)); }
        internal static void Pair(P obj,string name,float x,float y)
        {
            float* v=stackalloc float[2]; v[0]=x;v[1]=y; Call(obj,name,(P)v);
        }
        internal static void Color(P obj,float r,float g,float b,float a)
        {
            float* v=stackalloc float[4];v[0]=r;v[1]=g;v[2]=b;v[3]=a;Call(obj,"set_color",(P)v);
        }
        internal static void Parent(P child,P parent)
        {
            byte no=0;
            Call(child,"SetParent",parent,(P)(&no));
        }
        internal static P ChildComponent(P component,string name)
        {
            byte yes=1;
            return Call(component,"GetComponentInChildren",TypeOf(name),(P)(&yes));
        }
        internal sealed class Ref : IDisposable
        {
            P handle;
            internal Ref(P obj) { handle=Need(il2cpp_gchandle_new(Need(obj,"reference"),0),"GC handle"); }
            internal P Value { get { return handle==P.Zero ? P.Zero : il2cpp_gchandle_get_target(handle); } }
            public void Dispose() { if(handle!=P.Zero) { il2cpp_gchandle_free(handle); handle=P.Zero; } }
        }
    }
}
