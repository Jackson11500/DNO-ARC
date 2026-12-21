using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyNetworkAddresses
{
    static IEnumerable<TypeDefinition> Types(TypeDefinition t) { yield return t; foreach (var n in t.NestedTypes) foreach (var x in Types(n)) yield return x; }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return "";
        var list = m.Body.Instructions;
        return String.Join("\n", list.Select(i => {
            string op = i.OpCode.Name;
            if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object arg = i.Operand;
            if (arg is Instruction) arg = list.IndexOf((Instruction)arg);
            if (arg is Instruction[]) arg = String.Join(",", ((Instruction[])arg).Select(x => list.IndexOf(x)));
            return op + " " + arg;
        }));
    }
    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    static bool Is(Instruction i, string member)
    {
        var reference = i.Operand as MemberReference;
        return reference != null && reference.Name == member;
    }
    static void RoomLayout(TypeDefinition page)
    {
        Func<string, Instruction[]> code = n => page.Methods.Single(m => m.Name == n).Body.Instructions.ToArray();
        var ctor = code(".ctor");
        Check(ctor.Any(i => i.Operand is GenericInstanceMethod && i.Operand.ToString().Contains("<UnityEngine.UI.RectMask2D>")) &&
              ctor.Single(i => Is(i, "set_vertical")).Previous.OpCode == OpCodes.Ldc_I4_1 &&
              Is(ctor.Single(i => Is(i, "set_content")).Previous, "content") &&
              ctor.Single(i => Is(i, "set_verticalFit")).Previous.OpCode == OpCodes.Ldc_I4_2,
              "missing masked vertical scroll or preferred-size content fitter");
        Check(code("MakeText").Single(i => Is(i, "set_enableWordWrapping")).Previous.OpCode == OpCodes.Ldc_I4_1 &&
              code("Stack").Single(i => Is(i, "set_childControlHeight")).Previous.OpCode == OpCodes.Ldc_I4_1 &&
              code("UsePlayerPanel").Single(i => Is(i, "SetActive")).Previous.OpCode == OpCodes.Ldc_I4_1 &&
              code("Clear").Single(i => Is(i, "SetActive")).Previous.OpCode == OpCodes.Ldc_I4_0,
              "page stack, wrapping or overview lifetime changed");
        var label = code("Label");
        var height = label.Single(i => Is(i, "set_preferredHeight"));
        var width = label.Single(i => Is(i, "set_flexibleWidth"));
        var guards = label.Where(i => i.Operand == width.Previous).ToArray();
        Check(guards.Length == 3 &&
              guards[0].Previous.OpCode == OpCodes.Ldarg_2 && guards[0].OpCode == OpCodes.Brtrue &&
              Is(guards[1].Previous, "inAside") && guards[1].OpCode == OpCodes.Brtrue &&
              Is(guards[2].Previous, "get_activeSelf") && Is(guards[2].Previous.Previous.Previous, "aside") &&
              guards[2].OpCode == OpCodes.Brfalse, "navigation, players or other pages would be resized");
        Check(label.Single(i => Is(i, "Size")).Offset < guards[0].Offset &&
              guards[2].Next == height.Previous.Previous && height.Previous.Previous.OpCode == OpCodes.Dup &&
              (float)height.Previous.Operand == -1f && height.Next == width.Previous &&
              (float)width.Previous.Operand == 1f && !label.Any(i => Is(i, "set_minHeight")),
              "room labels must retain minimum height and use TMP preferred height at layout width");
    }
    static void HostDetails(ModuleDefinition runtime)
    {
        var lobby = runtime.Types.Single(t => t.Name == "Plugin").Methods.Single(m => m.Name == "DrawNativeLobby").Body.Instructions;
        var details = lobby.Single(i => Is(i, "DrawHostConnectionDetails"));
        Check(lobby.Single(i => Is(i, "UsePlayerPanel")).Offset < details.Offset &&
              lobby.Single(i => Equals(i.Operand, "房间标识 / 可选加入码：")).Offset < details.Offset &&
              lobby.Single(i => Equals(i.Operand, "复制加入码")).Offset > details.Offset &&
              lobby.Single(i => Equals(i.Operand, "复制手动加入地址")).Offset > details.Offset,
              "overview must include both original copy actions after connection details");
        var lines = runtime.Types.Single(t => t.Name == "OpenRoomSettings").Methods.Single(m => m.Name == "DrawRoomDetails").Body.Instructions;
        var text = lines.Single(i => Is(i, "DescribeRoom"));
        Check(text.Next.OpCode == OpCodes.Ldc_I4_0 && text.Next.Next.OpCode == OpCodes.Ldc_I4_0 &&
              text.Next.Next.Next.OpCode == OpCodes.Ldc_I4_0 && Is(text.Next.Next.Next.Next, "Label"),
              "multi-address text must be an ordinary scrolling body label");
    }
    static void Main(string[] args)
    {
        try
        {
            var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(args[1]);
            foreach (string path in args.Skip(2)) resolver.AddSearchDirectory(path);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            var allowed = new HashSet<string> { "LocalIpv4.DefaultAddress", "UdpTransport.Start", "UdpTransport.Connect", "LanDiscovery.SameSubnet", "Plugin.StartLobby", "OpenRoomSettings.DrawRoomDetails", "CooperativeNativePage.Label" };
            int compared = 0, references = 0;
            foreach (string name in new[] { "Core", "Transport", "Runtime", "GameAdapter" })
            {
                using (var before = AssemblyDefinition.ReadAssembly(Path.Combine(args[0], "DnoCoop." + name + ".dll"), rp))
                using (var after = AssemblyDefinition.ReadAssembly(Path.Combine(args[1], "DnoCoop." + name + ".dll"), rp))
                {
                    var all = after.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
                    var changed = new HashSet<MethodDefinition>(all.Values);
                    foreach (var method in before.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods))
                    {
                        compared++; Check(all.ContainsKey(method.FullName), "Lost method " + method.FullName);
                        var current = all[method.FullName];
                        if (Body(method) == Body(current)) changed.Remove(current);
                        else Check(allowed.Remove(method.DeclaringType.Name + "." + method.Name), "Unexpected change " + method.FullName);
                    }
                    foreach (var method in changed.Where(m => m.HasBody))
                    {
                        var body = method.Body.Instructions;
                        foreach (var i in body)
                        {
                            if (i.Operand is Instruction) Check(body.Contains((Instruction)i.Operand), "Bad branch");
                            if (i.Operand is Instruction[]) Check(((Instruction[])i.Operand).All(body.Contains), "Bad switch");
                            var mr = i.Operand as MethodReference; var fr = i.Operand as FieldReference;
                            if (mr != null) { Check(mr.Resolve() != null, "Unresolved " + mr); references++; }
                            if (fr != null) { Check(fr.Resolve() != null, "Unresolved " + fr); references++; }
                        }
                        foreach (var eh in method.Body.ExceptionHandlers) Check(body.Contains(eh.TryStart) && body.Contains(eh.HandlerStart), "Bad EH");
                    }
                    Check(!after.MainModule.GetTypeReferences().Any(t => t.Scope.Name == "NetworkAddressPolicy"), "External helper dependency");
                    if (name == "GameAdapter") RoomLayout(after.MainModule.GetType("DnoCoop.GameAdapter.CooperativeNativePage"));
                    if (name == "Runtime") HostDetails(after.MainModule);
                }
            }
            Check(allowed.Count == 0, "Missing intended change: " + String.Join(",", allowed));
            Console.WriteLine("PASS address boundary: " + compared + " methods, exactly 7 intended changes, " + references + " references resolved. Room scroll and dynamic TMP layout verified in IL only.");
        }
        catch (Exception error) { Console.WriteLine(error); Environment.ExitCode = 1; }
    }
}
