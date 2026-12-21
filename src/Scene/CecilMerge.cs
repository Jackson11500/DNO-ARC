using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static ModuleDefinition target;
    static readonly Dictionary<string, TypeDefinition> types = new Dictionary<string, TypeDefinition>();
    static readonly Dictionary<string, MethodDefinition> methods = new Dictionary<string, MethodDefinition>();
    static readonly Dictionary<string, FieldDefinition> fields = new Dictionary<string, FieldDefinition>();
    static readonly Dictionary<GenericParameter, GenericParameter> genericParameters = new Dictionary<GenericParameter, GenericParameter>();
    static TypeReference TypeRef(TypeReference t)
    {
        if (t is GenericParameter) { GenericParameter mapped; return genericParameters.TryGetValue((GenericParameter)t, out mapped) ? mapped : t; }
        TypeDefinition own;
        if (types.TryGetValue(t.FullName, out own)) return own;
        var g = t as GenericInstanceType;
        if (g != null) { var n = new GenericInstanceType(TypeRef(g.ElementType)); foreach (var a in g.GenericArguments) n.GenericArguments.Add(TypeRef(a)); return n; }
        var aType = t as ArrayType; if (aType != null) return new ArrayType(TypeRef(aType.ElementType), aType.Rank);
        var r = t as ByReferenceType; if (r != null) return new ByReferenceType(TypeRef(r.ElementType));
        var existing = target.GetType(t.FullName); if (existing != null && t.Scope.Name == target.Assembly.Name.Name) return existing; return target.ImportReference(t);
    }
    static MethodReference MethodRef(MethodReference m)
    {
        MethodDefinition own; if (methods.TryGetValue(m.FullName, out own)) return own;
        var g = m as GenericInstanceMethod;
        if (g != null) { var n = new GenericInstanceMethod(MethodRef(g.ElementMethod)); foreach (var a in g.GenericArguments) n.GenericArguments.Add(TypeRef(a)); return n; }
        var copy = target.ImportReference(m);
        copy.DeclaringType = TypeRef(m.DeclaringType);
        copy.ReturnType = TypeRef(m.ReturnType);
        for (int i = 0; i < m.Parameters.Count; i++) copy.Parameters[i].ParameterType = TypeRef(m.Parameters[i].ParameterType);
        return copy;
    }
    static FieldReference FieldRef(FieldReference f)
    {
        FieldDefinition own; if (fields.TryGetValue(f.FullName, out own)) return own;
        return new FieldReference(f.Name, TypeRef(f.FieldType), TypeRef(f.DeclaringType));
    }
    static IEnumerable<TypeDefinition> AllTypes(TypeDefinition t)
    { yield return t; foreach (var n in t.NestedTypes) foreach (var x in AllTypes(n)) yield return x; }
    static void MakeType(TypeDefinition old, TypeDefinition parent)
    {
        var n = new TypeDefinition(old.Namespace, old.Name, old.Attributes, target.ImportReference(old.BaseType));
        if (parent == null) target.Types.Add(n); else parent.NestedTypes.Add(n);
        types.Add(old.FullName, n);
        foreach (var child in old.NestedTypes) MakeType(child, n);
    }
    static void CopyBody(MethodDefinition src, MethodDefinition dest, IEnumerable<Instruction> subset)
    {
        var body = new MethodBody(dest); dest.Body = body; body.InitLocals = true; body.MaxStackSize = Math.Max(src.Body.MaxStackSize, 8);
        foreach (var v in src.Body.Variables) body.Variables.Add(new VariableDefinition(TypeRef(v.VariableType)));
        var map = new Dictionary<Instruction, Instruction>();
        var selected = subset.ToArray();
        foreach (var ins in selected) { var n = Instruction.Create(OpCodes.Nop); n.OpCode = ins.OpCode; body.Instructions.Add(n); map.Add(ins, n); }
        foreach (var ins in selected)
        {
            object o = ins.Operand;
            if (o is Instruction) o = map[(Instruction)o];
            else if (o is Instruction[]) o = ((Instruction[])o).Select(x => map[x]).ToArray();
            else if (o is VariableDefinition) o = body.Variables[((VariableDefinition)o).Index];
            else if (o is ParameterDefinition) o = dest.Parameters[((ParameterDefinition)o).Index];
            else if (o is MethodReference) o = MethodRef((MethodReference)o);
            else if (o is FieldReference) o = FieldRef((FieldReference)o);
            else if (o is TypeReference) o = TypeRef((TypeReference)o);
            map[ins].Operand = o;
        }
        foreach (var e in src.Body.ExceptionHandlers)
        {
            if (!map.ContainsKey(e.TryStart)) continue;
            body.ExceptionHandlers.Add(new ExceptionHandler(e.HandlerType) {
                TryStart = map[e.TryStart], TryEnd = e.TryEnd == null ? null : map[e.TryEnd],
                HandlerStart = map[e.HandlerStart], HandlerEnd = e.HandlerEnd == null ? null : map[e.HandlerEnd],
                FilterStart = e.FilterStart == null ? null : map[e.FilterStart], CatchType = e.CatchType == null ? null : TypeRef(e.CatchType) });
        }
    }
    static void Merge(TypeDefinition root)
    {
        MakeType(root, null);
        foreach (var old in AllTypes(root)) {
            var n=types[old.FullName];
            foreach(var p in old.GenericParameters){var g=new GenericParameter(p.Name,n){Attributes=p.Attributes};n.GenericParameters.Add(g);genericParameters.Add(p,g);}
            foreach(var m in old.Methods){var x=new MethodDefinition(m.Name,m.Attributes,target.TypeSystem.Void){ImplAttributes=m.ImplAttributes};n.Methods.Add(x);methods.Add(m.FullName,x);foreach(var p in m.GenericParameters){var g=new GenericParameter(p.Name,x){Attributes=p.Attributes};x.GenericParameters.Add(g);genericParameters.Add(p,g);}}
        }
        foreach (var old in AllTypes(root))
        {
            var n = types[old.FullName];
            n.BaseType=TypeRef(old.BaseType);
            foreach(var i in old.Interfaces)n.Interfaces.Add(new InterfaceImplementation(TypeRef(i.InterfaceType)));
            foreach (var f in old.Fields) { var x = new FieldDefinition(f.Name, f.Attributes, TypeRef(f.FieldType)); if (f.HasConstant) x.Constant = f.Constant; n.Fields.Add(x); fields.Add(f.FullName, x); }
            foreach (var m in old.Methods)
            {
                var x = methods[m.FullName]; x.ReturnType=TypeRef(m.ReturnType);
                foreach (var p in m.Parameters) x.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes, TypeRef(p.ParameterType)));
                foreach(var o in m.Overrides)x.Overrides.Add(MethodRef(o));
            }
        }
        foreach(var pair in genericParameters)foreach(var c in pair.Key.Constraints)pair.Value.Constraints.Add(TypeRef(c));
        foreach (var old in AllTypes(root)) foreach (var m in old.Methods) if (m.HasBody) CopyBody(m, methods[m.FullName], m.Body.Instructions);
    }
    static MethodDefinition Helper(string name) { return types["DnoCoop.GameAdapter.MenuMapCache"].Methods.Single(x => x.Name == name); }
    static MethodDefinition CloneOriginal(MethodDefinition m, string name)
    {
        var n = new MethodDefinition(name, MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, m.ReturnType);
        foreach (var p in m.Parameters) n.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes, p.ParameterType));
        m.DeclaringType.Methods.Add(n); CopyBody(m, n, m.Body.Instructions); return n;
    }
    static void ValidationWrapper(MethodDefinition m, FieldReference mapField)
    {
        var original = CloneOriginal(m, m.Name + "Uncached");
        m.Body = new MethodBody(m); m.Body.InitLocals = true;
        var il = m.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0); if (mapField != null) il.Emit(OpCodes.Ldfld, mapField);
        il.Emit(OpCodes.Call, Helper("BeginValidation"));
        var begin = Instruction.Create(OpCodes.Ldarg_0); il.Append(begin); il.Emit(OpCodes.Call, original);
        VariableDefinition result = null;
        if (m.ReturnType.MetadataType != MetadataType.Void) { result = new VariableDefinition(m.ReturnType); m.Body.Variables.Add(result); il.Emit(OpCodes.Stloc, result); }
        var end = Instruction.Create(OpCodes.Nop); il.Emit(OpCodes.Leave, end);
        var fin = Instruction.Create(OpCodes.Call, Helper("EndValidation")); il.Append(fin); il.Emit(OpCodes.Endfinally);
        il.Append(end); if (result != null) il.Emit(OpCodes.Ldloc, result); il.Emit(OpCodes.Ret);
        m.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally) { TryStart = begin, TryEnd = fin, HandlerStart = fin, HandlerEnd = end });
    }
    static void LongBranches(MethodDefinition m)
    {
        foreach (var i in m.Body.Instructions)
        {
            switch (i.OpCode.Code)
            {
                case Code.Br_S: i.OpCode = OpCodes.Br; break; case Code.Brfalse_S: i.OpCode = OpCodes.Brfalse; break;
                case Code.Brtrue_S: i.OpCode = OpCodes.Brtrue; break; case Code.Beq_S: i.OpCode = OpCodes.Beq; break;
                case Code.Bne_Un_S: i.OpCode = OpCodes.Bne_Un; break; case Code.Bge_S: i.OpCode = OpCodes.Bge; break;
                case Code.Bge_Un_S: i.OpCode = OpCodes.Bge_Un; break; case Code.Bgt_S: i.OpCode = OpCodes.Bgt; break;
                case Code.Bgt_Un_S: i.OpCode = OpCodes.Bgt_Un; break; case Code.Ble_S: i.OpCode = OpCodes.Ble; break;
                case Code.Ble_Un_S: i.OpCode = OpCodes.Ble_Un; break; case Code.Blt_S: i.OpCode = OpCodes.Blt; break;
                case Code.Blt_Un_S: i.OpCode = OpCodes.Blt_Un; break; case Code.Leave_S: i.OpCode = OpCodes.Leave; break;
            }
        }
    }

}
