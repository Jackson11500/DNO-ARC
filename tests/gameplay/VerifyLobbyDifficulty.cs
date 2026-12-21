using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyLobbyDifficulty
{
    static int checks;
    static void Check(bool value, string why) { if (!value) throw new Exception(why); checks++; }
    static IEnumerable<TypeDefinition> Types(TypeDefinition t)
    { yield return t; foreach (var child in t.NestedTypes) foreach (var item in Types(child)) yield return item; }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return "";
        var code = m.Body.Instructions;
        return String.Join("\n", code.Select(i => {
            string op = i.OpCode.Name; if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object arg = i.Operand;
            if (arg is Instruction) arg = code.IndexOf((Instruction)arg);
            if (arg is Instruction[]) arg = String.Join(",", ((Instruction[])arg).Select(v => code.IndexOf(v)));
            return op + " " + arg;
        }));
    }
    static int Calls(MethodDefinition m, string type, string method)
    { return !m.HasBody ? 0 : m.Body.Instructions.Count(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == type && ((MethodReference)i.Operand).Name == method); }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(args[1]); resolver.AddSearchDirectory(args[0]);
        foreach (var dir in args.Skip(2)) resolver.AddSearchDirectory(dir);
        var rp = new ReaderParameters { AssemblyResolver = resolver }; int changed = 0, same = 0, refs = 0;
        foreach (string file in new[] { "DnoCoop.GameAdapter.dll", "DnoCoop.Runtime.dll" })
        using (var before = AssemblyDefinition.ReadAssembly(Path.Combine(args[0], file), rp))
        using (var after = AssemblyDefinition.ReadAssembly(Path.Combine(args[1], file), rp))
        {
            var methods = after.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToArray();
            var byName = methods.ToDictionary(m => m.FullName);
            var inspect = new HashSet<MethodDefinition>(methods);
            foreach (var original in before.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods))
            {
                var current = byName[original.FullName];
                if (Body(original) == Body(current)) { inspect.Remove(current); same++; continue; }
                Check(file == "DnoCoop.Runtime.dll" && original.DeclaringType.Name == "Plugin" &&
                    new[] { "DrawNativeLobby", "DrawLobby", "DrawCheckpointWindow" }.Contains(original.Name), "unexpected edit " + original.FullName);
                changed++;
                Check(original.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldftn).Select(i => i.Operand.ToString()).SequenceEqual(
                    current.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldftn).Select(i => i.Operand.ToString())), "existing authority/action delegates preserved");
                Check(!current.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldstr && ((string)i.Operand == "难度 " || (string)i.Operand == " · 难度 ")), "numeric difficulty labels removed");
                if (original.Name == "DrawNativeLobby")
                {
                    Check(Calls(current, "LobbyDifficulty", "SelectionName") == 2, "both native summaries use native difficulty name");
                    Check(Calls(current, "LobbyDifficulty", "LegacyChoices") == 1, "native choices use original order and real-index callbacks");
                }
                if (original.Name == "DrawLobby")
                {
                    Check(Calls(current, "LobbyDifficulty", "SelectionName") == 1, "fallback summary uses native difficulty name");
                    Check(Calls(current, "LobbyDifficulty", "PositionName") == 1 && Calls(current, "LobbyDifficulty", "PositionIndex") == 1,
                        "fallback labels and captured callbacks share the native order");
                    var code = current.Body.Instructions;
                    var index = code.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "PositionIndex");
                    Check(index.Next.OpCode == OpCodes.Stfld && ((FieldReference)index.Next.Operand).Name == "difficulty", "callback captures actual index");
                    var actual = (FieldReference)index.Next.Operand;
                    Check(code.Any(i => i.OpCode == OpCodes.Ldfld && i.Operand.ToString() == actual.ToString() && i.Next.OpCode == OpCodes.Beq), "fallback highlight compares actual index");
                }
                if (original.Name == "DrawCheckpointWindow") Check(Calls(current, "LobbyDifficulty", "SaveName") == 1, "checkpoint summary uses stored actual index");
            }
            foreach (var method in inspect.Where(m => m.HasBody)) foreach (var i in method.Body.Instructions)
            {
                if (i.Operand is Instruction) Check(method.Body.Instructions.Contains((Instruction)i.Operand), "valid branch target");
                if (i.Operand is MethodReference) { Check(((MethodReference)i.Operand).Resolve() != null, "method reference resolves"); refs++; }
                if (i.Operand is FieldReference) { Check(((FieldReference)i.Operand).Resolve() != null, "field reference resolves"); refs++; }
            }
            Check(!after.MainModule.GetTypeReferences().Any(t => t.Scope.Name == "LobbyDifficultyHelper"), "no standalone helper DLL dependency");
            if (file == "DnoCoop.GameAdapter.dll")
            {
                var helper = after.MainModule.Types.Single(t => t.Name == "LobbyDifficulty");
                Check(Calls(helper.Methods.Single(m => m.Name == "Common"), "CampaignProfileAdapter", "get_Common") == 1, "shared local profile catalog source is bound");
                Check(Calls(helper.Methods.Single(m => m.Name == "NativeName"), "LocalizationStrings", "GetMissionsString") == 1, "original mission localization used");
                Check(Calls(helper.Methods.Single(m => m.Name == "DrawChoices"), "LobbyDifficulty", "DisplayIndex") == 1, "selected actual index maps to visible position");
                Check(helper.NestedTypes.SelectMany(Types).SelectMany(t => t.Methods).Any(m => Calls(m, "LobbyDifficulty", "ActualIndex") == 1), "click maps back to actual index");
                Check(!inspect.Any(m => Calls(m, "EntityManager", "SetComponentData") > 0 || Calls(m, "MainMenu", "StartNewGame") > 0), "helper has no gameplay mutation");
            }
        }
        Check(changed == 3, "exactly three existing UI methods changed");
        Console.WriteLine("PASS lobby difficulty IL: " + checks + " checks; " + same + " methods unchanged; 3 UI methods changed; " + refs +
            " references resolved. Startup, default map selection, protocol and action callbacks preserved.");
    }
}
