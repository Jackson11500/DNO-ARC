using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyRallyControls
{
    static int checks;
    static void Check(bool value, string why) { if (!value) throw new Exception(why); checks++; }
    static IEnumerable<TypeDefinition> Types(TypeDefinition type)
    {
        yield return type;
        foreach (var nested in type.NestedTypes) foreach (var value in Types(nested)) yield return value;
    }
    static bool Has(Instruction instruction, string component)
    {
        var method = instruction.Operand as GenericInstanceMethod;
        return method != null && method.Name == "HasComponent" && method.GenericArguments.Count == 1 &&
            method.GenericArguments[0].FullName == component;
    }
    static string Body(MethodDefinition method)
    {
        if (!method.HasBody) return "";
        var code = method.Body.Instructions;
        var instructions = code.Select(i => {
            object value = i.Operand;
            if (value is Instruction) value = code.IndexOf((Instruction)value);
            if (value is Instruction[]) value = String.Join(",", ((Instruction[])value).Select(v => code.IndexOf(v)));
            return i.OpCode.Name + " " + value;
        });
        var handlers = method.Body.ExceptionHandlers.Select(h => h.HandlerType + ":" + h.CatchType + ":" +
            code.IndexOf(h.TryStart) + ":" + code.IndexOf(h.TryEnd) + ":" + code.IndexOf(h.HandlerStart) + ":" +
            code.IndexOf(h.HandlerEnd) + ":" + code.IndexOf(h.FilterStart));
        return method.Body.InitLocals + "|" + method.Body.MaxStackSize + "|" +
            String.Join(",", method.Body.Variables.Select(v => v.VariableType.FullName)) + "\n" +
            String.Join("\n", instructions) + "\n" + String.Join("\n", handlers);
    }

    // Execute the real guard's stack and branches with supplied component flags.
    // No Unity runtime or simulation is loaded by this offline verifier.
    static bool Accepts(MethodDefinition method, bool disabled, bool undead, bool construction)
    {
        var call = method.Body.Instructions.Single(i => Has(i, "Unity.Entities.Disabled"));
        var rejected = (Instruction)call.Next.Operand;
        var allowed = (Instruction)rejected.Previous.Operand;
        var cursor = call;
        for (int i = 0; i < 5; i++) cursor = cursor.Previous;
        var stack = new Stack<object>();
        var locals = new Dictionary<VariableDefinition, object>();
        for (int steps = 0; steps < 100; steps++)
        {
            if (Object.ReferenceEquals(cursor, rejected)) return false;
            if (Object.ReferenceEquals(cursor, allowed)) return true;
            switch (cursor.OpCode.Code)
            {
                case Code.Ldarg_0: stack.Push("adapter"); break;
                case Code.Ldfld: stack.Pop(); stack.Push("manager"); break;
                case Code.Stloc_S: locals[(VariableDefinition)cursor.Operand] = stack.Pop(); break;
                case Code.Ldloca_S: stack.Push(locals[(VariableDefinition)cursor.Operand]); break;
                case Code.Ldloc_S: stack.Push("entity"); break;
                case Code.Call:
                    stack.Pop(); stack.Pop();
                    if (Has(cursor, "Unity.Entities.Disabled")) stack.Push(disabled);
                    else if (Has(cursor, "Components.RawComponents.UndeadDisabled")) stack.Push(undead);
                    else if (Has(cursor, "Components.RawComponents.InConstruction")) stack.Push(construction);
                    else throw new Exception("Unexpected call inside rally state guard");
                    break;
                case Code.Pop: stack.Pop(); break;
                case Code.Ldc_I4_0: stack.Push(false); break;
                case Code.Brtrue:
                case Code.Brfalse:
                    bool value = (bool)stack.Pop();
                    if (value == (cursor.OpCode.Code == Code.Brtrue)) { cursor = (Instruction)cursor.Operand; continue; }
                    break;
                default: throw new Exception("Unexpected rally guard instruction: " + cursor);
            }
            cursor = cursor.Next;
        }
        throw new Exception("Rally state guard did not terminate");
    }

    static void Main(string[] args)
    {
        try { Run(args); }
        catch (Exception error) { Console.WriteLine(error); Environment.ExitCode = 1; }
    }
    static void Run(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("before.dll after.dll [dependency directories...]");
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        foreach (var path in args.Skip(2)) resolver.AddSearchDirectory(path);
        var parameters = new ReaderParameters { AssemblyResolver = resolver };
        using (var before = AssemblyDefinition.ReadAssembly(args[0], parameters))
        using (var after = AssemblyDefinition.ReadAssembly(args[1], parameters))
        {
            var oldMethods = before.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToArray();
            var newMethods = after.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToArray();
            Check(oldMethods.Length == newMethods.Length, "method inventory unchanged");
            var original = oldMethods.Single(m => m.DeclaringType.Name == "TrainingCommandAdapter" && m.Name == "SetRally");
            var current = newMethods.Single(m => m.FullName == original.FullName);
            var oldCheck = original.Body.Instructions.Single(i => Has(i, "Components.RawComponents.InConstruction"));
            var changed = current.Body.Instructions[original.Body.Instructions.IndexOf(oldCheck)];
            Check(changed.OpCode == OpCodes.Pop && changed.Next.OpCode == OpCodes.Pop && changed.Next.Next.OpCode == OpCodes.Ldc_I4_0,
                "construction call consumes its original two operands and yields false");
            Check(!current.Body.Instructions.Any(i => Has(i, "Components.RawComponents.InConstruction")), "no rally construction rejection remains");
            Check(current.Body.Instructions.Count == original.Body.Instructions.Count + 2, "exactly two instructions inserted");
            foreach (bool disabled in new[] { false, true }) foreach (bool undead in new[] { false, true }) foreach (bool construction in new[] { false, true })
            {
                Check(Accepts(original, disabled, undead, construction) == !(disabled || undead || construction), "original guard behavior");
                Check(Accepts(current, disabled, undead, construction) == !(disabled || undead), "new guard preserves disabled states and allows construction");
            }
            foreach (var instruction in current.Body.Instructions)
            {
                if (instruction.Operand is MethodReference) Check(((MethodReference)instruction.Operand).Resolve() != null, "method reference resolves");
                if (instruction.Operand is FieldReference) Check(((FieldReference)instruction.Operand).Resolve() != null, "field reference resolves");
                if (instruction.Operand is Instruction) Check(current.Body.Instructions.Contains((Instruction)instruction.Operand), "branch target retained");
            }
            var train = newMethods.Single(m => m.DeclaringType.Name == "TrainingCommandAdapter" && m.Name == "Train");
            foreach (var component in new[] { "InConstruction", "InUpgrade", "ConstructionOnPause" })
                Check(train.Body.Instructions.Any(i => Has(i, "Components.RawComponents." + component)), "training retains " + component);

            // Undo the one local replacement, then compare every original body,
            // including Valid, all host/map checks, training and replica handling.
            var popManager = changed.Next;
            var constant = popManager.Next;
            changed.OpCode = oldCheck.OpCode;
            changed.Operand = oldCheck.Operand;
            current.Body.Instructions.Remove(popManager);
            current.Body.Instructions.Remove(constant);
            foreach (var method in oldMethods)
                Check(Body(method) == Body(newMethods.Single(m => m.FullName == method.FullName)), "unexpected change: " + method.FullName);
            Console.WriteLine("PASS rally controls: " + checks + " checks; all 8 state combinations; " + oldMethods.Length +
                " method bodies unchanged except SetRally construction predicate; host validation, training and replica simulation policy preserved.");
        }
    }
}
