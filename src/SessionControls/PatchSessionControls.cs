using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Time requests already travel over the authenticated reliable control channel.
// Open the existing host-authoritative actions, not the replica's native clock.
// A manual pause freezes simulation, not the player's command submission.
public static partial class PatchSessionControls
{
    static MethodDefinition Method(ModuleDefinition module, string type, string method)
    { return module.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == method); }
    static bool Field(Instruction i, string type, string name)
    { var f = i.Operand as FieldReference; return f != null && f.DeclaringType.Name == type && f.Name == name; }
    static bool Call(Instruction i, string type, string name)
    { var m = i.Operand as MethodReference; return m != null && m.DeclaringType.Name == type && m.Name == name; }
    static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    static void Nop(Instruction first, Instruction end)
    {
        for (var i = first; i != end; i = i.Next) { i.OpCode = OpCodes.Nop; i.Operand = null; }
    }
    static void Core(ModuleDefinition module)
    {
        var method = Method(module, "SessionTimeAuthority", "Apply");
        var action = method.Body.Instructions.Single(i => Field(i, "SessionTimeRequest", "Action") && i.Next.OpCode.FlowControl == FlowControl.Cond_Branch);
        var first = action.Previous.Previous.Previous;
        var end = action.Next.Operand as Instruction;
        Require(first.OpCode == OpCodes.Ldarg_1 && first.Next.OpCode.Code == Code.Brfalse &&
            first.Next.Operand == end && action.Previous.OpCode == OpCodes.Ldarg_2 &&
            action.Next.OpCode.Code == Code.Brfalse && action.Next.Next.OpCode == OpCodes.Ldc_I4_2 &&
            action.Next.Next.Next.OpCode == OpCodes.Ret && action.Next.Next.Next.Next == end &&
            first.Previous.OpCode == OpCodes.Stelem_I8 && end.OpCode == OpCodes.Ldarg_0 &&
            Call(end.Next, "SessionTimeAuthority", "get_State"), "Unexpected guest time authority restriction");
        Nop(first, end);
    }
    static void Runtime(ModuleDefinition module)
    {
        var request = Method(module, "NetworkSession", "RequestTime");
        var message = request.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "由房主恢复游戏或调整倍速。");
        var first = message.Previous.Previous.Previous.Previous.Previous.Previous;
        var end = message.Next.Next.Next;
        Require(first.OpCode == OpCodes.Ldarg_0 && Field(first.Next, "NetworkSession", "host") &&
            first.Next.Next.OpCode.Code == Code.Brtrue && first.Next.Next.Operand == end &&
            first.Next.Next.Next.OpCode == OpCodes.Ldarg_1 && first.Next.Next.Next.Next.OpCode.Code == Code.Brfalse &&
            first.Next.Next.Next.Next.Operand == end && message.Previous.OpCode == OpCodes.Ldarg_0 &&
            Call(message.Next, "NetworkSession", "Notify") && message.Next.Next.OpCode == OpCodes.Ret &&
            end.OpCode.Code == Code.Ldloca_S && end.Next.OpCode == OpCodes.Initobj,
            "Unexpected guest time request restriction");
        Nop(first, end);

        var card = Method(module, "Plugin", "DrawSessionCard");
        var host = card.Body.Instructions.Single(i => Call(i, "NetworkSession", "get_IsHost") &&
            i.Next.OpCode.Code == Code.Brfalse && i.Next.Next.OpCode == OpCodes.Ldc_I4_3 &&
            i.Next.Next.Next.OpCode == OpCodes.Newarr &&
            ((TypeReference)i.Next.Next.Next.Operand).FullName.Contains("DnoCoop.Core.SessionTimeAction"));
        var after = host.Next.Operand as Instruction;
        Require(host.Previous.OpCode == OpCodes.Ldloc_0 && Call(after, "GUILayout", "EndHorizontal") &&
            Call(after.Next.Next, "NetworkSession", "get_IsHost"), "Unexpected speed button group boundary");
        Nop(host.Previous, host.Next.Next);

        var boundary = Method(module, "NetworkSession", "Boundary");
        var paused = boundary.Body.Instructions.Where(i => Call(i, "NetworkSession", "GameplayCommandsPaused")).ToArray();
        Require(paused.Length == 2, "Expected reconciliation and command queue pause guards");
        var queue = paused[1];
        Require(queue.Previous.OpCode == OpCodes.Ldarg_1 && queue.Previous.Previous.OpCode == OpCodes.Ldarg_0 &&
            queue.Next.OpCode.Code == Code.Brtrue && queue.Next.Next.OpCode == OpCodes.Ldarg_0 &&
            Field(queue.Next.Next.Next, "NetworkSession", "commands") && Call(queue.Next.Next.Next.Next, "Queue`1", "get_Count"),
            "Unexpected world command queue guard");
        // Keep reconciliation and AuthorityFrozen on the combined pause gate:
        // their automatic state changes must not run while time is paused.
        // Only FIFO command dispatch ignores manual pause. Movie freeze and
        // the earlier failure/recovery/exit checks plus save barrier remain.
        queue.Operand = Method(module, "NetworkSession", "CinematicGameplayFrozen");
    }
    static void LongBranches(MethodDefinition method)
    {
        var codes = typeof(OpCodes).GetFields().Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null))
            .Where(c => c.OperandType == OperandType.InlineBrTarget).ToDictionary(c => c.Name);
        foreach (var i in method.Body.Instructions) if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget)
            i.OpCode = codes[i.OpCode.Name.Substring(0, i.OpCode.Name.Length - 2)];
    }
    static void Save(AssemblyDefinition assembly, string path, params string[] names)
    {
        foreach (var name in names)
        {
            var pair = name.Split('.'); LongBranches(Method(assembly.MainModule, pair[0], pair[1]));
        }
        assembly.MainModule.Mvid = Guid.NewGuid(); assembly.Write(path);
        Console.WriteLine("SessionControls: " + assembly.Name.Name + ": " + String.Join(", ", names));
    }
    public static void Main(string[] args)
    {
        try
        {
            if (args.Length < 3) throw new ArgumentException("Expected core, runtime, output directory, optional resolver directories");
            var resolver = new DefaultAssemblyResolver();
            foreach (var path in args.Skip(3)) resolver.AddSearchDirectory(path);
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
            var read = new ReaderParameters { AssemblyResolver = resolver };
            Directory.CreateDirectory(args[2]);
            using (var core = AssemblyDefinition.ReadAssembly(args[0], read))
            using (var runtime = AssemblyDefinition.ReadAssembly(args[1], read))
            {
                Core(core.MainModule); Runtime(runtime.MainModule); PausedConstruction(runtime.MainModule);
                Save(core, Path.Combine(args[2], "DnoCoop.Core.dll"), "SessionTimeAuthority.Apply");
                Save(runtime, Path.Combine(args[2], "DnoCoop.Runtime.dll"), "NetworkSession.RequestTime", "Plugin.DrawSessionCard", "NetworkSession.Boundary", "NetworkSession.AllowManagedUpdate", "NetworkSession.AllowPausedConstruction");
            }
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
