using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyPresentation
{
    static IEnumerable<TypeDefinition> Types(TypeDefinition t) { yield return t; foreach (var n in t.NestedTypes) foreach (var x in Types(n)) yield return x; }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return "";
        var list = m.Body.Instructions;
        return String.Join("\n", list.Select(i => {
            string op = i.OpCode.Name; if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object arg = i.Operand;
            if (arg is Instruction) arg = list.IndexOf((Instruction)arg);
            if (arg is Instruction[]) arg = String.Join(",", ((Instruction[])arg).Select(x => list.IndexOf(x)));
            return op + " " + arg;
        }));
    }
    static bool Calls(MethodDefinition m, string type, string name) { return m.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == type && ((MethodReference)i.Operand).Name == name); }
    static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(args[1]); foreach (string path in args.Where(p => p != args[1])) resolver.AddSearchDirectory(path);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        var allowed = new HashSet<string> { "NetworkWorld.CaptureInput", "ReplicaPresentation.ApplyVisibility", "CampaignMenuExtension.DecorateMaps", "ReplicaGate.FilterInput", "Plugin.ReplicaFogPrefix", "Plugin.DrawNativeLobby" };
        int count = 0, refs = 0;
        foreach (string dll in new[] { "DnoCoop.GameAdapter.dll", "DnoCoop.Runtime.dll" })
        {
            var old = AssemblyDefinition.ReadAssembly(Path.Combine(args[0], dll), rp);
            var updated = AssemblyDefinition.ReadAssembly(Path.Combine(args[1], dll), rp);
            var all = updated.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToArray();
            var addedOrChanged = new HashSet<MethodDefinition>(all);
            foreach (var m in old.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods))
            {
                var n = all.Single(x => x.FullName == m.FullName || (m.Name == "ReplicaFogPrefix" && x.Name == m.Name));
                if (Body(m) == Body(n)) addedOrChanged.Remove(n);
                else { string key = m.DeclaringType.Name + "." + m.Name; Require(allowed.Remove(key), "Unexpected change " + key); Console.WriteLine("CHANGED " + key); }
                count++;
            }
            foreach (var m in addedOrChanged.Where(m => m.HasBody))
            {
                var body = m.Body.Instructions;
                foreach (var i in body)
                {
                    if (i.Operand is Instruction) Require(body.Contains((Instruction)i.Operand), "Invalid branch");
                    if (i.Operand is Instruction[]) Require(((Instruction[])i.Operand).All(body.Contains), "Invalid switch");
                    var mr = i.Operand as MethodReference; var fr = i.Operand as FieldReference;
                    if (mr != null) { Require(mr.Resolve() != null, "Missing method " + mr); refs++; }
                    if (fr != null) { Require(fr.Resolve() != null, "Missing field " + fr); refs++; }
                }
                foreach (var eh in m.Body.ExceptionHandlers) Require(body.Contains(eh.TryStart) && body.Contains(eh.HandlerStart), "Invalid EH");
            }
            Require(!updated.MainModule.GetTypeReferences().Any(t => t.Scope.Name == "LocalPresentation"), "Leaked helper DLL dependency");
            if (dll.Contains("GameAdapter"))
            {
                var local = updated.MainModule.Types.Single(t => t.Name == "LocalPresentation");
                var fog = local.Methods.Single(m => m.Name == "FogUpdate");
                Require(Calls(fog, "RenderFeatureUtilities", "IsDirty"), "Renderer dirty handling missing");
                Require(!Calls(fog, "FogOfWarCalculationSystem", "OnUpdate") && !Calls(fog, "FogOfWarCalculationSystem", "DoComputeShaderFogOfWar"), "Replica simulation reopened");
                var capture = all.Single(m => m.DeclaringType.Name == "NetworkWorld" && m.Name == "CaptureInput");
                Require(capture.Body.Instructions.Count(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "ShowOrder") == 1, "Cursor hook not exactly once");
                Require(all.Count(m => m.HasBody && Calls(m, "LocalPresentation", "ShowOrder")) == 1, "Cursor echoed for remote commands");
                var filter = all.Single(m => m.DeclaringType.Name == "ReplicaGate" && m.Name == "FilterInput");
                Require(Calls(filter, "ReplicaGate", "get_Armed") && Calls(filter, "LocalPresentation", "AllowNativeCommand"), "HUD authority/hold input hook missing");
                Require(Calls(capture, "HudIndicatorsWorld", "Consume") && Calls(capture, "BuildingManagementWorld", "CaptureInput"), "Existing guest HUD/building command capture lost");
                Require(!updated.MainModule.Types.Any(t => t.Name == "InputSupport"), "Paused copy/status Input module enabled");
            }
            else
            {
                var prefix = all.Single(m => m.Name == "ReplicaFogPrefix");
                Require(prefix.Parameters.Count == 1 && prefix.Parameters[0].Name == "__instance", "Harmony system instance binding missing");
                Require(Calls(prefix, "ReplicaGate", "get_Armed") && Calls(prefix, "LocalPresentation", "FogUpdate"), "Authority gate lost");
                var draw = all.Single(m => m.Name == "DrawNativeLobby");
                Require(draw.Body.Instructions.Count(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "KeepMapOrder") == 2, "Lobby order overrides remain");
            }
        }
        Require(allowed.Count == 0, "Missing changes " + String.Join(",", allowed));
        Console.WriteLine("PASS presentation boundary: " + count + " existing methods; 6 intended changes; " + refs + " references resolved.");
    }
}
