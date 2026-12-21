using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifySessionControls
{
    static int checks;
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; }
    static IEnumerable<TypeDefinition> Types(TypeDefinition type)
    { yield return type; foreach (var child in type.NestedTypes) foreach (var t in Types(child)) yield return t; }
    static MethodDefinition Method(AssemblyDefinition assembly, string type, string method)
    { return assembly.MainModule.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == method); }
    static bool Call(Instruction instruction, string name)
    { var m = instruction.Operand as MethodReference; return m != null && m.Name == name; }
    static bool Field(Instruction instruction, string name)
    { var f = instruction.Operand as FieldReference; return f != null && f.Name == name; }
    static string Body(MethodDefinition method)
    {
        if (!method.HasBody) return "";
        var code = method.Body.Instructions;
        return String.Join("\n", code.Select(i => {
            string op = i.OpCode.Name;
            if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object operand = i.Operand;
            if (operand is Instruction) operand = code.IndexOf((Instruction)operand);
            if (operand is Instruction[]) operand = String.Join(",", ((Instruction[])operand).Select(x => code.IndexOf(x)));
            return op + " " + operand;
        }));
    }
    static void Inspect(AssemblyDefinition before, AssemblyDefinition after, string[] additions, params string[] changes)
    {
        var oldTypes = before.MainModule.Types.SelectMany(Types).ToArray();
        var newTypes = after.MainModule.Types.SelectMany(Types).ToArray();
        Check(String.Join("|", oldTypes.Select(t => t.FullName)) == String.Join("|", newTypes.Select(t => t.FullName)), "no types added or removed");
        var oldMethods = oldTypes.SelectMany(t => t.Methods).ToArray();
        var newMethods = newTypes.SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var originalNames = new HashSet<string>(oldMethods.Select(m => m.FullName));
        var added = newMethods.Values.Where(m => !originalNames.Contains(m.FullName)).ToArray();
        Check(oldMethods.Length + additions.Length == newMethods.Count &&
            added.Select(m => m.DeclaringType.Name + "." + m.Name).OrderBy(n => n).SequenceEqual(additions.OrderBy(n => n)),
            "only the scoped paused-construction helper may be added");
        var expected = new HashSet<string>(changes);
        foreach (var method in oldMethods)
        {
            var current = newMethods[method.FullName];
            if (Body(method) == Body(current)) continue;
            Check(expected.Remove(method.DeclaringType.Name + "." + method.Name), "unexpected changed method " + method.FullName);
            foreach (var i in current.Body.Instructions)
            {
                if (i.Operand is Instruction) Check(current.Body.Instructions.Contains((Instruction)i.Operand), "valid branch target");
                if (i.Operand is Instruction[]) foreach (var target in (Instruction[])i.Operand) Check(current.Body.Instructions.Contains(target), "valid switch target");
                var called = i.Operand as MethodReference;
                if (called != null) Check(called.Resolve() != null, "resolved method " + called.FullName);
                var field = i.Operand as FieldReference;
                if (field != null) Check(field.Resolve() != null, "resolved field " + field.FullName);
            }
        }
        Check(expected.Count == 0, "all expected methods changed");
        foreach (var method in added) foreach (var i in method.Body.Instructions)
        {
            if (i.Operand is Instruction) Check(method.Body.Instructions.Contains((Instruction)i.Operand), "valid new helper branch");
            var called = i.Operand as MethodReference;
            if (called != null) Check(called.Resolve() != null, "resolved new helper method " + called.FullName);
            var field = i.Operand as FieldReference;
            if (field != null) Check(field.Resolve() != null, "resolved new helper field " + field.FullName);
        }
        Check(String.Join("|", before.MainModule.AssemblyReferences) == String.Join("|", after.MainModule.AssemblyReferences), "assembly dependencies unchanged");
    }
    static void Run(string[] args)
    {
        if (args.Length < 3) throw new ArgumentException("Expected original core, original runtime, patched directory, optional resolver directories");
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(args[2]);
        foreach (var path in args.Skip(3)) resolver.AddSearchDirectory(path);
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        var read = new ReaderParameters { AssemblyResolver = resolver };
        using (var oldCore = AssemblyDefinition.ReadAssembly(args[0], read))
        using (var oldRuntime = AssemblyDefinition.ReadAssembly(args[1], read))
        using (var core = AssemblyDefinition.ReadAssembly(Path.Combine(args[2], "DnoCoop.Core.dll"), read))
        using (var runtime = AssemblyDefinition.ReadAssembly(Path.Combine(args[2], "DnoCoop.Runtime.dll"), read))
        {
            Inspect(oldCore, core, new string[0], "SessionTimeAuthority.Apply");
            Inspect(oldRuntime, runtime, new[] { "NetworkSession.AllowPausedConstruction" }, "NetworkSession.RequestTime", "Plugin.DrawSessionCard", "NetworkSession.Boundary", "NetworkSession.AllowManagedUpdate");
            var apply = Method(core, "SessionTimeAuthority", "Apply");
            Check(apply.Body.Instructions.Count(i => Call(i, "Validate")) == 1, "time request validation retained");
            Check(apply.Body.Instructions.Count(i => Field(i, "sequences")) == 4, "per-seat sequencing retained");
            Check(apply.Body.Instructions.Count(i => i.OpCode == OpCodes.Stelem_I8) == 1, "only validated contiguous sequence advances");
            Check(apply.Body.Instructions.Count(i => i.OpCode == OpCodes.Switch && ((Instruction[])i.Operand).Length == 5) == 1, "existing five-action state machine retained");
            var request = Method(runtime, "NetworkSession", "RequestTime");
            foreach (var name in new[] { "get_Running", "get_Failed", "get_PeerUnavailable", "get_ClosingSession", "get_InCampaignNode" })
                Check(request.Body.Instructions.Count(i => Call(i, name)) == 1, "request state guard retained: " + name);
            Check(request.Body.Instructions.Count(i => Field(i, "pendingDisconnect")) == 1, "disconnect guard retained");
            Check(!request.Body.Instructions.Any(i => Call(i, "Notify")), "guest request permission denial removed");
            Check(request.Body.Instructions.Count(i => Field(i, "host")) == 1, "host versus remote request routing retained");
            Check(request.Body.Instructions.Count(i => Call(i, "QueueTime")) == 1 && request.Body.Instructions.Count(i => Call(i, "Send")) == 1, "same authoritative queue and reliable send");
            var oldCard = Method(oldRuntime, "Plugin", "DrawSessionCard");
            var card = Method(runtime, "Plugin", "DrawSessionCard");
            Check(oldCard.Body.Instructions.Count(i => Call(i, "get_IsHost")) - card.Body.Instructions.Count(i => Call(i, "get_IsHost")) == 1, "only speed-button host visibility removed");
            Check(card.Body.Instructions.Count(i => Call(i, "RequestTime")) == 2, "pause/resume and speed buttons both route to RequestTime");
            var endSpeed = card.Body.Instructions.Single(i => i.OpCode == OpCodes.Newarr && i.Operand is TypeReference && ((TypeReference)i.Operand).FullName.Contains("DnoCoop.Core.SessionTimeAction"));
            Check(endSpeed.Previous.Previous.OpCode == OpCodes.Nop && endSpeed.Previous.Previous.Previous.OpCode == OpCodes.Nop, "speed buttons no longer hidden from guest");
            var boundary = Method(runtime, "NetworkSession", "Boundary");
            Check(boundary.Body.Instructions.Count(i => Call(i, "GameplayCommandsPaused")) == 1, "automatic reconciliation retains manual/movie pause");
            var queueGate = boundary.Body.Instructions.Single(i => Call(i, "CinematicGameplayFrozen"));
            Check(queueGate.Next.OpCode.Code == Code.Brtrue && Field(queueGate.Next.Next.Next, "commands"), "manual pause only bypassed at FIFO queue condition");
            var priorBoundary = Method(oldRuntime, "NetworkSession", "Boundary");
            var expectedGate = priorBoundary.Body.Instructions.Last(i => Call(i, "GameplayCommandsPaused"));
            var newReference = queueGate.Operand;
            queueGate.Operand = expectedGate.Operand;
            Check(Body(priorBoundary) == Body(boundary), "queue gate is the only Boundary change; guards, FIFO/sequencer, save barrier and replication unchanged");
            queueGate.Operand = newReference;
            Check(boundary.Body.Instructions.Count(i => Call(i, "TickCinematics")) == 1, "movie network control remains live");
            Check(Method(runtime, "NetworkSession", "AuthorityFrozen").Body.Instructions.Any(i => Call(i, "CinematicGameplayFrozen")), "movie simulation freeze retained");
            // Full method comparison above also pins all queue, broadcast, native
            // time application, failed-session and disconnect/rejoin behavior.
        }
        Console.WriteLine("PASS SessionControls IL: " + checks + " checks; five scoped method changes and one paused-construction helper; queue dispatch retains authority and protection paths.");
    }
    public static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
}
