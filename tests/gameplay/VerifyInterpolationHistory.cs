using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Reflection.Emit;
using Mono.Cecil;
using DnoCoop.Core;

static unsafe class VerifyInterpolationHistory
{
    static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }
    delegate void Push(List<StateRecord> history, StateRecord state);

    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return "";
        var c = m.Body.Instructions;
        Func<Mono.Cecil.Cil.Instruction,int> pos = i => i == null ? -1 : c.IndexOf(i);
        return String.Join("\n", new[] { m.Body.InitLocals.ToString(), String.Join(",",m.Body.Variables.Select(v => v.VariableType.FullName)) }
            .Concat(c.Select(i => i.OpCode.Name + " " +
                (i.Operand is Mono.Cecil.Cil.Instruction ? pos((Mono.Cecil.Cil.Instruction)i.Operand).ToString() :
                i.Operand is Mono.Cecil.Cil.Instruction[] ? String.Join(",", ((Mono.Cecil.Cil.Instruction[])i.Operand).Select(pos)) : Convert.ToString(i.Operand))))
            .Concat(m.Body.ExceptionHandlers.Select(h => String.Join(",", h.HandlerType, h.CatchType,
                pos(h.TryStart), pos(h.TryEnd), pos(h.HandlerStart), pos(h.HandlerEnd), pos(h.FilterStart)))));
    }

    // Substitute only the List and state loads. Keep the calls and branch from each actual DLL.
    static Push Extract(ModuleDefinition module, bool patched)
    {
        var w = module.GetType("DnoCoop.GameAdapter.NetworkWorld");
        var history = w.NestedTypes.Single(t => t.Name == "Pair").Fields.Single(f => f.Name == "History");
        var code = w.Methods.Single(m => m.Name == "Apply" && m.Parameters.Count == 1).Body.Instructions;
        var s = code.Skip(code.IndexOf(code.First(i => i.Operand == history)) - 1).Take(13).ToArray();
        Check(String.Join(" ", s.Select(i => i.OpCode.Name)) == (patched ?
            "ldloc.s ldfld callvirt ldc.i4.4 blt ldloc.s ldfld ldc.i4.0 callvirt ldloc.s ldfld ldloc.s callvirt" :
            "ldloc.s ldfld ldloc.s callvirt ldloc.s ldfld callvirt ldc.i4.4 ble ldloc.s ldfld ldc.i4.0 callvirt"), "sequence");
        var branch = s[patched ? 4 : 8];
        Check(branch.Operand == (patched ? s[9] : s[12].Next), "branch destination");
        var list = typeof(List<StateRecord>);
        var fn = new DynamicMethod("Push" + patched, typeof(void), new[] { list,typeof(StateRecord) });
        var il = fn.GetILGenerator();
        var target = il.DefineLabel();
        foreach (var i in s)
        {
            if (i == branch.Operand) il.MarkLabel(target);
            switch (i.OpCode.Name)
            {
                case "ldloc.s":
                    if (i.Operand != s[0].Operand)
                    {
                        Check(((Mono.Cecil.Cil.VariableDefinition)i.Operand).VariableType.FullName == "DnoCoop.Core.StateRecord", "state");
                        il.Emit(OpCodes.Ldarg_1);
                    }
                    break;
                case "ldfld":
                    Check(i.Operand == history, "list");
                    il.Emit(OpCodes.Ldarg_0);
                    break;
                case "callvirt":
                    var method = (MethodReference)i.Operand;
                    Check(method.DeclaringType.FullName == history.FieldType.FullName, "method owner");
                    il.Emit(OpCodes.Callvirt, list.GetMethod(method.Name));
                    break;
                case "ldc.i4.4": il.Emit(OpCodes.Ldc_I4_4); break;
                case "ldc.i4.0": il.Emit(OpCodes.Ldc_I4_0); break;
                case "ble": il.Emit(OpCodes.Ble, target); break;
                case "blt": il.Emit(OpCodes.Blt, target); break;
                default: throw new Exception("opcode");
            }
        }
        if (!patched) il.MarkLabel(target);
        il.Emit(OpCodes.Ret);
        // Invert the patch in memory for the whole-module equivalence check.
        if (patched)
        {
            var order = s.Skip(9).Concat(s.Take(9)).ToArray();
            var ops = order.Select(i => i.OpCode).ToArray();
            var operands = order.Select(i => i.Operand).ToArray();
            for (int j = 0; j < s.Length; ++j)
            {
                s[j].OpCode = ops[j];
                s[j].Operand = operands[j];
            }
            s[8].OpCode = Mono.Cecil.Cil.OpCodes.Ble;
            s[8].Operand = s[12].Next;
        }
        return (Push)fn.CreateDelegate(typeof(Push));
    }
    static StateRecord NewState(int version, float clock)
    {
        int n = version;
        return new StateRecord { Id = 79, Version = (ulong)version, HostTime = clock, X=n, Y=-n, Z=n+0.03f, RotationX=n/6f, RotationY=n+0.5f,
            RotationZ=-n/8f, RotationW=n/3f, Health=n+32, BarFill=n/99f, Animation=n+3, AnimationTime=-n, HideInFog=n,
            AttackAnimationSpeed=n, Emission=n, ScaleX=n, ScaleY=n, ScaleZ=n, Flags=(byte)n, AnimationLoop=(n&1)!=0, Hold=(n&2)!=0,
            SpeedLimited=(n&4)!=0, LimitSpeed=n+2, LimitRotation=n*2, LimitAcceleration=-n+0.25f, LimitRotationSlowdown=n/4f};
    }
    static bool Equal(StateRecord a, StateRecord b)
    {
        for (int i=0; i<sizeof(StateRecord); ++i) if (((byte*)&a)[i] != ((byte*)&b)[i]) return false;
        return true;
    }
    static void Compare(List<StateRecord> a, List<StateRecord> b)
    {
        Check(a.Count == b.Count && a.Count <= 4 && b.Capacity == 4, "count/capacity");
        for (int j=0;j<a.Count;j++) Check(Equal(a[j],b[j]), "record");
    }
    static void Trim(List<StateRecord> h, float t)
    {
        while (h.Count>2 && h[1].HostTime <= t) h.RemoveAt(0);
    }
    static void Diff(Push before, Push after)
    {
        var a = new List<StateRecord>(4); var b = new List<StateRecord>(4);
        var random = new Random(145);
        var offsets = new[] { -1000f, -0.2f, -0.05f, 0f, 0.2f, 1000f };
        float time=0;
        int full=0, deleted=0, render=0, sameTime=0;
        for (int i=1;i<=300000;i++) {
            if (random.Next(100) == 0)
            {
                a = new List<StateRecord>(4);
                b = new List<StateRecord>(4);
                time = 0;
                ++deleted;
            }
            if (random.Next(7)!=0) time+=0.05f; else sameTime++;
            var v=NewState(i,time);
            if (a.Count==4) full++;
            before(a,v); after(b,v); Compare(a,b);
            if (random.Next(5)==0) {
                float t = time + offsets[random.Next(offsets.Length)];
                Trim(a,t); Trim(b,t); Compare(a,b);
                ++render;
            }
        }
        Console.WriteLine("PASS 300000 pushes, {0} at full capacity, {1} render trims, {2} clock ties, {3} fresh histories. Every live byte in all retained records compared after each operation.",full,render,sameTime,deleted);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static long Measure(int count, Push push, bool report)
    {
        var histories = new List<StateRecord>[count];
        for (int i=0;i<count;i++) {
            var x = histories[i] = new List<StateRecord>(4);
            for (int j=0;j<4;j++) push(x,NewState(j,1f));
        }
        var v=NewState(5,1f);
        long start=GC.GetAllocatedBytesForCurrentThread();
        for (int i=0;i<count;i++) push(histories[i],v);
        long diff=GC.GetAllocatedBytesForCurrentThread()-start;
        long next=GC.GetAllocatedBytesForCurrentThread();
        for (int i=0;i<count;i++) push(histories[i],v);
        long steady=GC.GetAllocatedBytesForCurrentThread()-next;
        if (report) Console.WriteLine("n={0} cap={1} allocOnFifth={2} nextPush={3} reservedStateBytes={4}",
            count, histories[0].Capacity, diff, steady, (long)histories[0].Capacity * count * sizeof(StateRecord));
        GC.KeepAlive(histories);
        return diff;
    }
    static void Run(string[] args)
    {
        Push before, after;
        using (var a = ModuleDefinition.ReadModule(args[0]))
        using (var b = ModuleDefinition.ReadModule(args[1]))
        using (var final = ModuleDefinition.ReadModule(Path.Combine(args[2], "DnoCoop.GameAdapter.dll")))
        {
            Check(a.Mvid != b.Mvid && a.AssemblyReferences.Select(r=>r.FullName).SequenceEqual(b.AssemblyReferences.Select(r=>r.FullName)), "module identity and dependencies");
            // Check final output before normalizing the intermediate Apply for comparison.
            var stageWorld = b.GetType("DnoCoop.GameAdapter.NetworkWorld");
            var finalWorld = final.GetType(stageWorld.FullName);
            foreach (var name in new[] { "Apply", "Render" })
            {
                var stage = stageWorld.Methods.Single(m => m.Name == name);
                var output = finalWorld.Methods.Single(m => m.FullName == stage.FullName);
                Check(Body(stage) == Body(output), "final " + name);
            }
            Func<TypeDefinition, MethodDefinition> pairCtor = w => w.NestedTypes.Single(t => t.Name == "Pair")
                .Methods.Single(m => m.Name == ".ctor");
            Check(Body(pairCtor(stageWorld)) == Body(pairCtor(finalWorld)), "final Pair constructor");
            Console.WriteLine("PASS final GameAdapter Apply, Render and Pair constructor match interpolation stage.");
            before = Extract(a, false);
            after = Extract(b, true);
            var methods = b.GetTypes().SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName);
            int count = methods.Count;
            foreach (var m in a.GetTypes().SelectMany(t=>t.Methods))
            {
                Check(Body(m)==Body(methods[m.FullName]), "unexpected IL " + m.FullName);
                methods.Remove(m.FullName);
            }
            Check(methods.Count == 0, "new methods");
            Console.WriteLine("PASS {0} method bodies including Render and normalized Apply", count);
        }
        Console.WriteLine("PTR={0}, sizeof(StateRecord)={1}, CLR={2}",IntPtr.Size,sizeof(StateRecord),Environment.Version);
        Diff(before,after);
        Measure(24,before,false); Measure(24,after,false);
        long raw = Measure(10000,before,true);
        long candidate = Measure(10000,after,true);
        Check(raw >= 10000L * 8 * sizeof(StateRecord) && candidate == 0, "allocation delta");
        Console.WriteLine("PASS actual managed history IL. No game or Unity ECS execution. Actual frequency of reaches to capacity unknown.");
    }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender,e) => {
            var name = new System.Reflection.AssemblyName(e.Name).Name + ".dll";
            if (name != "DnoCoop.Core.dll") return null;
            var file = args.Skip(2).Concat(new[]{Path.GetDirectoryName(Path.GetFullPath(args[1]))})
                .Select(dir=>Path.Combine(dir,name)).FirstOrDefault(File.Exists);
            return file == null ? null : System.Reflection.Assembly.LoadFrom(file);
        };
        try { Run(args); } catch(Exception ex) { Console.WriteLine(ex); Environment.ExitCode=1; }
    }
}
