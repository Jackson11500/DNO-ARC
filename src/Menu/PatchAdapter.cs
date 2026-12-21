using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static class PatchAdapter
{
    static ModuleDefinition target;
    static readonly Dictionary<string, TypeDefinition> types = new Dictionary<string, TypeDefinition>();
    static readonly Dictionary<string, MethodDefinition> methods = new Dictionary<string, MethodDefinition>();
    static readonly Dictionary<string, FieldDefinition> fields = new Dictionary<string, FieldDefinition>();
    static TypeReference TypeRef(TypeReference t)
    {
        if (t is GenericParameter) return t;
        TypeDefinition own;
        if (types.TryGetValue(t.FullName, out own)) return own;
        var g = t as GenericInstanceType;
        if (g != null) { var n = new GenericInstanceType(TypeRef(g.ElementType)); foreach (var a in g.GenericArguments) n.GenericArguments.Add(TypeRef(a)); return n; }
        var aType = t as ArrayType; if (aType != null) return new ArrayType(TypeRef(aType.ElementType), aType.Rank);
        var r = t as ByReferenceType; if (r != null) return new ByReferenceType(TypeRef(r.ElementType));
        return target.ImportReference(t);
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
        foreach (var old in AllTypes(root))
        {
            var n = types[old.FullName];
            foreach (var f in old.Fields) { var x = new FieldDefinition(f.Name, f.Attributes, TypeRef(f.FieldType)); n.Fields.Add(x); fields.Add(f.FullName, x); }
            foreach (var m in old.Methods)
            {
                var x = new MethodDefinition(m.Name, m.Attributes, TypeRef(m.ReturnType)); x.ImplAttributes = m.ImplAttributes;
                foreach (var p in m.Parameters) x.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes, TypeRef(p.ParameterType)));
                n.Methods.Add(x); methods.Add(m.FullName, x);
            }
        }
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
    public static void Main(string[] args)
    {
        try { Run(args); }
        catch (Exception ex) { Console.WriteLine(ex.GetType().FullName); Console.WriteLine(ex.Message); Console.WriteLine(ex.StackTrace); Environment.ExitCode = 1; }
    }
    static void Run(string[] args)
    {
        string actual; using (var sha = SHA256.Create()) actual = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(args[0]))).Replace("-", "");
        if (actual != "22831B66A890BE8BDE7518B512FB5780125F5431D18F2DB2775FC5255FD197F5") throw new Exception("Unexpected input adapter SHA256");
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(args[3]); resolver.AddSearchDirectory(Path.GetDirectoryName(args[0]));
        var asm = AssemblyDefinition.ReadAssembly(args[0], new ReaderParameters { AssemblyResolver = resolver }); target = asm.MainModule;
        Console.WriteLine("Loaded original");
        var helper = AssemblyDefinition.ReadAssembly(args[1]); Merge(helper.MainModule.Types.Single(x => x.Name == "MenuMapCache"));
        Console.WriteLine("Merged cache type");
        var catalog = target.Types.Single(x => x.Name == "CustomMapCatalog");
        var capture = catalog.Methods.Single(x => x.Name == "Capture");
        var segment = capture.Body.Instructions.Where(x => x.Offset >= 0x009c && x.Offset <= 0x0195).ToArray();
        if (segment[0].OpCode != OpCodes.Ldloc_S || !segment.Any(x => x.Operand != null && x.Operand.ToString().Contains("BootstrapWorkflow::Hash"))) throw new Exception("Fingerprint IL shape changed");
        var pairType = capture.Body.Variables[4].VariableType;
        var raw = new MethodDefinition("ComputeFingerprintUncached", MethodAttributes.Private | MethodAttributes.Static, target.TypeSystem.String);
        raw.Parameters.Add(new ParameterDefinition("pair", ParameterAttributes.None, pairType)); catalog.Methods.Add(raw);
        CopyBody(capture, raw, segment);
        Console.WriteLine("Extracted fingerprint");
        var getValue = (MethodReference)capture.Body.Instructions.Single(x => x.Offset == 0x0079).Operand;
        var getKey = capture.Body.Instructions.Select(x => x.Operand as MethodReference).First(x => x != null && x.Name == "get_Key");
        var ri = raw.Body.GetILProcessor(); var first = raw.Body.Instructions[0];
        foreach (var i in new[] { Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Stloc, raw.Body.Variables[4]), Instruction.Create(OpCodes.Ldloca, raw.Body.Variables[4]), Instruction.Create(OpCodes.Call, getValue), Instruction.Create(OpCodes.Stloc, raw.Body.Variables[5]) }) ri.InsertBefore(first, i);
        ri.Emit(OpCodes.Ldloc, raw.Body.Variables[11]); ri.Emit(OpCodes.Ret);
        var typeFromHandle = target.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle"));
        var replace = new[] {
            Instruction.Create(OpCodes.Ldloc, capture.Body.Variables[5]), Instruction.Create(OpCodes.Ldloca, capture.Body.Variables[4]), Instruction.Create(OpCodes.Call, getKey),
            Instruction.Create(OpCodes.Ldloc, capture.Body.Variables[4]), Instruction.Create(OpCodes.Box, pairType), Instruction.Create(OpCodes.Ldtoken, catalog),
            Instruction.Create(OpCodes.Call, typeFromHandle), Instruction.Create(OpCodes.Call, Helper("Get")) };
        // Retain instruction identity so original branches/exception boundaries remain valid.
        for (int n = 0; n < segment.Length - 1; n++) { segment[n].OpCode = n < replace.Length ? replace[n].OpCode : OpCodes.Nop; segment[n].Operand = n < replace.Length ? replace[n].Operand : null; }
        var ci = capture.Body.GetILProcessor(); ci.InsertAfter(capture.Body.Instructions[0], Instruction.Create(OpCodes.Call, Helper("CaptureBegin")));
        foreach (var ret in capture.Body.Instructions.Where(x => x.OpCode == OpCodes.Ret).ToArray()) { ret.OpCode = OpCodes.Call; ret.Operand = Helper("CaptureEnd"); ci.InsertAfter(ret, Instruction.Create(OpCodes.Ret)); }
        var read = catalog.Methods.Single(x => x.Name == "ReadNativeLocalMap"); CloneOriginal(read, "ReadNativeLocalMapUncached");
        read.Body = new MethodBody(read); var li = read.Body.GetILProcessor();
        li.Emit(OpCodes.Ldarg_0); li.Emit(OpCodes.Ldarg_1); li.Emit(OpCodes.Ldarg_2); li.Emit(OpCodes.Ldtoken, catalog); li.Emit(OpCodes.Call, typeFromHandle); li.Emit(OpCodes.Call, Helper("ReadLocal")); li.Emit(OpCodes.Castclass, read.ReturnType); li.Emit(OpCodes.Ret);
        var menu = target.Types.Single(x => x.Name == "CooperativeMenu"); var ready = menu.Methods.Single(x => x.Name == "get_Ready"); var mi = ready.Body.GetILProcessor();
        foreach (var ret in ready.Body.Instructions.Where(x => x.OpCode == OpCodes.Ret).ToArray()) { ret.OpCode = OpCodes.Call; ret.Operand = Helper("ObserveReady"); mi.InsertAfter(ret, Instruction.Create(OpCodes.Ret)); }
        var validate = menu.Methods.Single(x => x.Name == "ValidateSelection");
        var mapField = validate.Body.Instructions.Select(x => x.Operand as FieldReference).First(x => x != null && x.Name == "Map");
        ValidationWrapper(validate, mapField); ValidationWrapper(menu.Methods.Single(x => x.Name == "MapContentHash"), null);
        foreach (var t in target.Types.SelectMany(AllTypes)) foreach (var m in t.Methods)
            if (m.HasBody && (types.ContainsKey(t.FullName) || m == capture || m == ready || m == validate || m.Name == "MapContentHash" || m.Name.EndsWith("Uncached"))) LongBranches(m);
        // Remove compile-time helper reference; all its types have been transplanted.
        foreach (var r in target.AssemblyReferences.Where(x => x.Name == helper.Name.Name).ToArray()) target.AssemblyReferences.Remove(r);
        target.Mvid = Guid.NewGuid(); asm.Write(args[2]);
        Console.WriteLine("Patched adapter written: " + args[2]);
    }
}
