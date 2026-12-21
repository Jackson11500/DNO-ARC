using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(ModuleDefinition m, string name) { return m.Types.Single(t => t.Name == name); }
    static MethodDefinition M(TypeDefinition t, string name) { return t.Methods.Single(m => m.Name == name); }
    static bool Call(Instruction i, string type, string name)
    { var m = i.Operand as MethodReference; return m != null && m.DeclaringType.Name == type && m.Name == name; }
    static bool Field(Instruction i, string type, string name)
    { var f = i.Operand as FieldReference; return f != null && f.DeclaringType.Name == type && f.Name == name; }
    static Instruction Copy(Instruction original)
    { var i = Instruction.Create(OpCodes.Nop); i.OpCode = original.OpCode; i.Operand = original.Operand; return i; }
    static void Before(MethodDefinition method, Instruction point, params Instruction[] instructions)
    { foreach (var i in instructions) method.Body.GetILProcessor().InsertBefore(point, i); }
    static void After(MethodDefinition method, Instruction point, params Instruction[] instructions)
    { foreach (var i in instructions) { method.Body.GetILProcessor().InsertAfter(point, i); point = i; } }
    static void ReplaceRange(Instruction start, Instruction end, params Instruction[] replacement)
    {
        int index = 0;
        for (var i = start; ; i = i.Next)
        {
            i.OpCode = index < replacement.Length ? replacement[index].OpCode : OpCodes.Nop;
            i.Operand = index < replacement.Length ? replacement[index].Operand : null;
            index++;
            if (i == end) break;
        }
        if (index < replacement.Length) throw new InvalidOperationException("UI replacement exceeds validated range");
    }
    static int Summaries(MethodDefinition method, MethodReference name)
    {
        int count = 0;
        foreach (var field in method.Body.Instructions.Where(i => Field(i, "LobbySelection", "Difficulty")).ToArray())
        {
            if (field.Next.OpCode != OpCodes.Ldc_I4_1 || field.Next.Next.OpCode != OpCodes.Add) continue;
            var end = field.Next.Next.Next.Next.Next;
            if (!Call(end, "Int32", "ToString")) throw new InvalidOperationException("Difficulty summary shape changed");
            ReplaceRange(field, end, Instruction.Create(OpCodes.Call, name)); count++;
        }
        foreach (var i in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldstr))
        {
            if ((string)i.Operand == " · 难度 ") i.Operand = " · ";
            else if ((string)i.Operand == "难度 ") i.Operand = "";
        }
        return count;
    }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        if (args.Length < 4) throw new ArgumentException("adapter|runtime input.dll helper.dll|adapter.dll outdir dependencyDirs...");
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        foreach (var dir in args.Skip(3)) resolver.AddSearchDirectory(dir);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        using (var assembly = AssemblyDefinition.ReadAssembly(args[1], rp))
        using (var helper = AssemblyDefinition.ReadAssembly(args[2], rp))
        {
            target = assembly.MainModule;
            if (args[0] == "adapter")
            {
                if (target.Types.Any(t => t.Name == "LobbyDifficulty")) throw new InvalidOperationException("Lobby difficulty already applied");
                Merge(T(helper.MainModule, "LobbyDifficulty"));
                var common = M(types["DnoCoop.GameAdapter.LobbyDifficulty"], "Common");
                common.Body = new MethodBody(common);
                common.Body.GetILProcessor().Emit(OpCodes.Call, M(T(target, "CampaignProfileAdapter"), "get_Common"));
                common.Body.GetILProcessor().Emit(OpCodes.Ret);
                foreach (var reference in target.AssemblyReferences.Where(r => r.Name == helper.Name.Name || r.Name == target.Assembly.Name.Name).ToArray())
                    target.AssemblyReferences.Remove(reference);
            }
            else if (args[0] == "runtime")
            {
                var view = T(helper.MainModule, "LobbyDifficulty");
                Func<string, MethodReference> h = n => target.ImportReference(M(view, n));
                var plugin = T(target, "Plugin");
                var native = M(plugin, "DrawNativeLobby");
                var legacy = M(plugin, "DrawLobby");
                if (native.Body.Instructions.Any(i => Call(i, "LobbyDifficulty", "LegacyChoices")))
                    throw new InvalidOperationException("Lobby difficulty already applied");
                if (Summaries(native, h("SelectionName")) != 2 || Summaries(legacy, h("SelectionName")) != 1)
                    throw new InvalidOperationException("Expected three lobby difficulty summaries");

                var choices = native.Body.Instructions.Where(i => Call(i, "CooperativeNativePage", "ChoiceRow")).ToArray();
                var choice = choices.Single(i => i.Previous.Previous.OpCode == OpCodes.Ldftn &&
                    ((MethodReference)i.Previous.Previous.Operand).DeclaringType.Resolve().Fields.Any(f => f.FieldType.Name == "CooperativeMapEntry"));
                var closureLoad = choice.Previous.Previous.Previous;
                var closure = ((MethodReference)choice.Previous.Previous.Operand).DeclaringType.Resolve();
                var map = closure.Fields.Single(f => f.FieldType.Name == "CooperativeMapEntry");
                Before(native, choice, Copy(closureLoad), Instruction.Create(OpCodes.Ldfld, map));
                choice.OpCode = OpCodes.Call; choice.Operand = h("LegacyChoices");

                var capture = legacy.Body.Instructions.Single(i => i.OpCode == OpCodes.Stfld &&
                    i.Operand is FieldReference && ((FieldReference)i.Operand).Name == "difficulty");
                var capturedField = (FieldReference)capture.Operand;
                var capturedLoad = capture.Previous.Previous;
                var positionLoad = capture.Previous;
                var outer = capturedField.DeclaringType.Resolve().Fields.Single(f => f.FieldType.Name.StartsWith("<>c__DisplayClass"));
                var mapField = outer.FieldType.Resolve().Fields.Single(f => f.FieldType.Name == "CooperativeMapEntry");
                Before(legacy, capture, Copy(capturedLoad), Instruction.Create(OpCodes.Ldfld, outer), Instruction.Create(OpCodes.Ldfld, mapField), Instruction.Create(OpCodes.Call, h("PositionIndex")));
                var selected = legacy.Body.Instructions.Skip(legacy.Body.Instructions.IndexOf(capture)).First(i => Field(i, "LobbySelection", "Difficulty"));
                if (selected.Next.OpCode != positionLoad.OpCode || !Object.Equals(selected.Next.Operand, positionLoad.Operand) || selected.Next.Next.OpCode != OpCodes.Beq)
                    throw new InvalidOperationException("Legacy selected difficulty comparison changed");
                selected.Next.OpCode = capturedLoad.OpCode; selected.Next.Operand = capturedLoad.Operand;
                After(legacy, selected.Next, Instruction.Create(OpCodes.Ldfld, capturedField));
                var labelNumber = legacy.Body.Instructions.Skip(legacy.Body.Instructions.IndexOf(selected)).First(i =>
                    i.OpCode == positionLoad.OpCode && Object.Equals(i.Operand, positionLoad.Operand) && i.Next.OpCode == OpCodes.Ldc_I4_1 && i.Next.Next.OpCode == OpCodes.Add);
                var labelEnd = labelNumber.Next.Next.Next.Next.Next;
                if (!Call(labelEnd, "Int32", "ToString")) throw new InvalidOperationException("Legacy difficulty label shape changed");
                ReplaceRange(labelNumber, labelEnd, Copy(positionLoad), Copy(capturedLoad), Instruction.Create(OpCodes.Ldfld, outer),
                    Instruction.Create(OpCodes.Ldfld, mapField), Instruction.Create(OpCodes.Call, h("PositionName")));

                var saves = M(plugin, "DrawCheckpointWindow");
                var saveNumber = saves.Body.Instructions.Single(i => Field(i, "CooperativeSaveEntry", "Difficulty"));
                if (saveNumber.OpCode != OpCodes.Ldflda || !Call(saveNumber.Next, "Int32", "ToString"))
                    throw new InvalidOperationException("Checkpoint difficulty summary shape changed");
                ReplaceRange(saveNumber, saveNumber.Next, Instruction.Create(OpCodes.Call, h("SaveName")));
                foreach (var i in saves.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == " · 难度 ")) i.Operand = " · ";
                foreach (var method in new[] { native, legacy, saves }) { LongBranches(method); method.Body.MaxStackSize = Math.Max(16, method.Body.MaxStackSize); }
            }
            else throw new ArgumentException("mode");
            Directory.CreateDirectory(args[3]); target.Mvid = Guid.NewGuid();
            assembly.Write(Path.Combine(args[3], Path.GetFileName(args[1])));
            Console.WriteLine("Lobby native difficulty names/order applied: " + assembly.Name.Name);
        }
    }
}
