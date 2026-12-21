using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

static class VerifyRotation
{
    const string Rotation = "DnoCoop.GameAdapter.ConstructionRotation";
    static int checks;

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        checks++;
    }

    static MethodDefinition Method(TypeDefinition type, string name)
    {
        return type.Methods.Single(m => m.Name == name);
    }

    static bool Is(Instruction i, string name)
    {
        return i.Operand is MemberReference && ((MemberReference)i.Operand).Name == name;
    }

    static Instruction Unique(MethodDefinition method, string name)
    {
        return method.Body.Instructions.Single(i => Is(i, name));
    }

    static int Number(Instruction i)
    {
        if (i.OpCode == OpCodes.Ldc_I4_S || i.OpCode == OpCodes.Ldc_I4) return Convert.ToInt32(i.Operand);
        if (i.OpCode.Code >= Code.Ldc_I4_0 && i.OpCode.Code <= Code.Ldc_I4_8)
            return (int)i.OpCode.Code - (int)Code.Ldc_I4_0;
        throw new InvalidOperationException("Unexpected action id encoding " + i);
    }

    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return "";
        var code = m.Body.Instructions;
        return m.Body.InitLocals + "/" + String.Join(",", m.Body.Variables.Select(v => v.VariableType.FullName)) + "\n" +
            String.Join("\n", code.Select(i => {
                string op = i.OpCode.Name;
                if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
                object arg = i.Operand;
                if (arg is Instruction) arg = code.IndexOf((Instruction)arg);
                if (arg is Instruction[]) arg = String.Join(",", ((Instruction[])arg).Select(x => code.IndexOf(x)));
                return op + " " + arg;
            })) + "\n" + String.Join("\n", m.Body.ExceptionHandlers.Select(h => h.HandlerType + "/" + h.CatchType + "/" +
                code.IndexOf(h.TryStart) + "/" + code.IndexOf(h.TryEnd) + "/" +
                code.IndexOf(h.HandlerStart) + "/" + code.IndexOf(h.HandlerEnd) + "/" + code.IndexOf(h.FilterStart)));
    }

    static int Compare(ModuleDefinition before, ModuleDefinition after)
    {
        Check(before.AssemblyReferences.Select(r => r.FullName).SequenceEqual(after.AssemblyReferences.Select(r => r.FullName)),
            "no external helper or dependency change " + after.Name);
        var dict = after.GetTypes().Where(t => t.FullName != Rotation).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var old = before.GetTypes().SelectMany(t => t.Methods).ToArray();
        Check(old.Length == dict.Count, "method inventory " + after.Name);
        foreach (var m in old) Check(Body(m) == Body(dict[m.FullName]), "unexpected change " + m.FullName);
        foreach (var resource in before.Resources.OfType<EmbeddedResource>())
            Check(resource.GetResourceData().SequenceEqual(after.Resources.OfType<EmbeddedResource>()
                .Single(r => r.Name == resource.Name).GetResourceData()), "unchanged policy " + resource.Name);
        return old.Length;
    }

    static void Hook(ModuleDefinition runtime, TypeDefinition rotation)
    {
        var plugin = runtime.GetType("DnoCoop.Runtime.Plugin");
        var awake = Method(plugin, "Awake");
        var code = awake.Body.Instructions;
        var name = code.Single(i => (i.Operand as string) == "BeforeInput");
        var token = name.Previous.Previous;
        var prefix = name.Next.Next;
        var postfix = code.Single(i => (i.Operand as string) == "ReplicaInputPostfix");
        var patch = postfix.Next.Next.Next.Next.Next.Next;
        var before = Method(rotation, "BeforeInput");
        Check(before.IsStatic && before.IsPublic && !before.HasParameters && before.ReturnType.FullName == "System.Void" &&
            token.OpCode == OpCodes.Ldtoken && ((TypeReference)token.Operand).FullName == Rotation &&
            ((TypeReference)token.Operand).Resolve().Module.Mvid == rotation.Module.Mvid &&
            Is(name.Previous, "GetTypeFromHandle") && name.Next.OpCode == OpCodes.Ldnull,
            "Harmony prefix must bind to the merged adapter");
        Check(Is(token.Previous, "Method") && token.Previous.Previous.Previous.Previous.Operand as string == "OnUpdateSimulation" &&
            token.Previous.Previous.Previous.Previous.Previous.Previous.Operand as string == "Systems.GameStateSystems.UIInputHandler",
            "prefix targets native UI input");
        Check(prefix.OpCode == OpCodes.Newobj && ((MethodReference)prefix.Operand).DeclaringType.FullName == "HarmonyLib.HarmonyMethod" &&
            prefix.Operand == postfix.Next.Next.Operand && prefix.Next.Next.Next == postfix &&
            Is(patch, "Patch") && ((MethodReference)patch.Operand).DeclaringType.FullName == "HarmonyLib.Harmony",
            "one Harmony patch retains ReplicaInputPostfix");
        var capture = Method(plugin, "ReplicaInputPostfix");
        Check(Unique(capture, "CaptureInput").Offset < Unique(capture, "FilterInput").Offset &&
            capture.Body.ExceptionHandlers.Any(h => h.HandlerType == ExceptionHandlerType.Finally), "postfix capture before replica filtering");

        // Restore the old null prefix in memory to compare every pre-existing method.
        for (int n = 0; n < 4; n++) code.Remove(prefix.Previous);
        prefix.OpCode = OpCodes.Ldnull;
        prefix.Operand = null;
    }

    static void Routing(TypeDefinition rotation, ModuleDefinition game)
    {
        var action = game.GetType("Systems.InputSystems.PlayerActionGroups.PlayerActionType");
        Func<string, int> id = name => Convert.ToInt32(action.Fields.Single(f => f.Name == name).Constant);
        var ui = game.GetType("Systems.GameStateSystems.UIInputHandler");
        var filter = ui.NestedTypes.Single(t => t.Name == "PlayerActionFilterJob");
        Check(Method(filter, "Run").Body.Instructions.Any(i => Is(i, "inConstruction")) &&
            Method(filter, "FilterConstructionActions").Body.Instructions.Any(i => Is(i, "PushAllowedState") &&
                Number(i.Previous) == id("ConstructionRotate")), "native construction-mode filter accepts rotation");

        var input = Method(rotation, "BeforeInput");
        var code = input.Body.Instructions;
        var remove = Unique(input, "Remove");
        var add = Unique(input, "Add");
        foreach (var guard in new[] { "get_SessionActive", "get_Visible", "get_IsCreated", "isInsidePlayableWorld", "isOverGui",
            "isOverMinimap", "Typing", "IsDirectControl", "inWinOrLoseProcess", "mainMenuOpened", "researchWindowOpened",
            "missionPanelOpened", "marketWindowOpened", "sandboxWavePanelOpened", "isCtrlPress", "CanRoute" })
            Check(code.Any(i => Is(i, guard) && i.Offset < remove.Offset), "missing input guard " + guard);
        var typing = Method(rotation, "Typing");
        foreach (var focus in new[] { "get_keyboardControl", "get_currentSelectedGameObject", "UnityEngine.UI.InputField", "TMPro.TMP_InputField" })
            Check(typing.Body.Instructions.Any(i => Convert.ToString(i.Operand).Contains(focus)), "typing guard " + focus);
        var first = Unique(input, "TryGetFirstValue");
        var key = Unique(input, "GetKeyboard");
        Check(Number(first.Previous.Previous.Previous.Previous) == id("GridAction") &&
            first.Offset < Unique(input, "GetGridHotkey").Offset && Unique(input, "get_HotkeyId").Offset < Unique(input, "TryGetValue").Offset &&
            code.Any(i => Is(i, "get_RawBindings")) && Number(key.Previous) == 114 && Is(key.Next, "op_Equality") &&
            key.Next.Next.OpCode.FlowControl == FlowControl.Cond_Branch && ((Instruction)key.Next.Next.Operand).Offset > add.Offset,
            "use current grid R binding and ignore unrelated taps");
        Check(((MethodReference)remove.Operand).Parameters.Single().ParameterType.Name.StartsWith("NativeParallelMultiHashMapIterator") &&
            remove.Previous.Operand == first.Previous.Operand && Is(remove.Next, "PublishLocalMode"),
            "consume only this grid iterator and publish preview state");
        var contains = code.Where(i => Is(i, "ContainsKey") && i.Offset > remove.Offset).ToArray();
        Check(contains.Select(i => Number(i.Previous.Previous)).SequenceEqual(new[] { id("ConstructionRotate"), id("ConstructionAxisRotate") }) &&
            contains.All(i => i.Next.Operand == add.Next) && add.Next.OpCode == OpCodes.Ret &&
            ((MethodReference)add.Operand).DeclaringType.Name == "PlayerActionContainer" &&
            Number(add.Previous.Previous) == id("ConstructionRotate") && Number(add.Previous) == 0,
            "native rotate and wheel take precedence over the single fallback tap");
    }

    static void Ordering(ModuleDefinition adapter, TypeDefinition rotation)
    {
        var preview = adapter.GetType("DnoCoop.GameAdapter.LocalConstructionPreview");
        var begin = Method(preview, "BeginInputFrame");
        var code = begin.Body.Instructions;
        var order = Method(rotation, "OrderPreview");
        Check(code[0].OpCode == OpCodes.Ldarg_0 && Is(code[1], "manager") && code[2].OpCode == OpCodes.Ldarg_1 &&
            code[3].OpCode == OpCodes.Call && ((MethodReference)code[3].Operand).Resolve() == order, "reorder before preview consumption");
        var snapshot = Unique(Method(adapter.GetType("DnoCoop.GameAdapter.NetworkWorld"), "CaptureInput"), "BeginInputFrame");
        Check(snapshot.Previous.OpCode == OpCodes.Ldloc_2 && ((VariableDefinition)snapshot.Next.Operand).Index == 2 &&
            Is(snapshot.Next.Next, "GetEnumerator"), "capture traverses the same command snapshot");
        var components = order.Body.Instructions.Where(i => Is(i, "HasComponent"))
            .Select(i => ((GenericInstanceMethod)i.Operand).GenericArguments.Single().Name);
        Check(components.SequenceEqual(new[] { "ConstructionCancelCommand", "ConstructionCancelTotalCommand", "ConstructionSelectCommand",
            "FreeConstructionSelectCommand", "ConstructionRotateCommand", "ConstructionBuildCommand", "ConstructionDrawCommand" }),
            "cancel, selection, rotate and placement checks");
        Check(order.Body.Instructions.Count(i => Is(i, "set_Item") &&
            ((MethodReference)i.Operand).DeclaringType.FullName == "Unity.Collections.NativeArray`1<Unity.Entities.Entity>") == 2,
            "reorder local snapshot by shift and insert");
        Check(Method(preview, "Consume").Body.Instructions.Any(i => i.Operand is GenericInstanceMethod &&
            ((GenericInstanceMethod)i.Operand).GenericArguments.Any(a => a.Name == "ConstructionRotateCommand")),
            "existing rotation consumer retained");
        for (int n = 0; n < 4; n++) code.RemoveAt(0);
    }

    static void Verify(ModuleDefinition oldAdapter, ModuleDefinition oldRuntime, ModuleDefinition adapter, ModuleDefinition runtime, ModuleDefinition game)
    {
        var rotation = adapter.GetType(Rotation);
        Check(rotation != null && oldAdapter.GetType(Rotation) == null, "one new rotation helper");
        foreach (var m in rotation.Methods) foreach (var i in m.Body.Instructions)
        {
            if (i.Operand is Instruction) Check(m.Body.Instructions.Contains((Instruction)i.Operand), "local branch");
            var mr = i.Operand as MethodReference;
            if (mr != null)
            {
                Check(mr.Resolve() != null, "method resolves " + mr);
                Check((mr.DeclaringType.Name != "EntityManager" || mr.Name == "HasComponent") &&
                    mr.DeclaringType.Name != "NetworkSession" && mr.DeclaringType.FullName != "UnityEngine.Input",
                    "only native input and local command snapshot " + mr);
            }
            if (i.Operand is FieldReference) Check(((FieldReference)i.Operand).Resolve() != null, "field resolves " + i);
        }
        Routing(rotation, game);
        Hook(runtime, rotation);
        Ordering(adapter, rotation);
        int methods = Compare(oldAdapter, adapter) + Compare(oldRuntime, runtime);
        Console.WriteLine("PASS Rotation IL " + checks + " checks, " + methods +
            " original methods compared, only Plugin.Awake and LocalConstructionPreview.BeginInputFrame patched. Unity input not executed.");
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length != 5) throw new ArgumentException("inputAdapter.dll inputRuntime.dll outputDir coreDir refsDir");
            using (var resolver = new DefaultAssemblyResolver())
            {
                foreach (string dir in args.Skip(2)) resolver.AddSearchDirectory(dir);
                var read = new ReaderParameters { AssemblyResolver = resolver };
                using (var oldAdapter = ModuleDefinition.ReadModule(args[0], read))
                using (var oldRuntime = ModuleDefinition.ReadModule(args[1], read))
                using (var adapter = ModuleDefinition.ReadModule(Path.Combine(args[2], "DnoCoop.GameAdapter.dll"), read))
                using (var runtime = ModuleDefinition.ReadModule(Path.Combine(args[2], "DnoCoop.Runtime.dll"), read))
                using (var game = ModuleDefinition.ReadModule(Path.Combine(args[4], "DNO.Main.dll"), read))
                    Verify(oldAdapter, oldRuntime, adapter, runtime, game);
            }
            return 0;
        }
        catch (Exception error) { Console.WriteLine(error); return 1; }
    }
}
