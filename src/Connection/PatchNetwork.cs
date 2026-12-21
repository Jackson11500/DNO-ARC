using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(ModuleDefinition module, string name) { return module.Types.Single(t => t.Name == name); }
    static MethodDefinition M(TypeDefinition type, string name) { return type.Methods.Single(m => m.Name == name); }
    static void Before(MethodDefinition method, Instruction at, params Instruction[] instructions)
    { foreach (var instruction in instructions) method.Body.GetILProcessor().InsertBefore(at, instruction); }
    static void Finish(AssemblyDefinition assembly, string path)
    {
        foreach (var t in assembly.MainModule.Types.SelectMany(AllTypes)) foreach (var m in t.Methods)
            if (m.HasBody) { LongBranches(m); m.Body.MaxStackSize = Math.Max(16, m.Body.MaxStackSize); }
        assembly.MainModule.Mvid = Guid.NewGuid(); assembly.Write(path);
    }
    static void FitRoomLabels(ModuleDefinition adapter)
    {
        // The page already has a masked ScrollRect and a preferred-size vertical stack.
        // Size() pins every Label to 32/45/55 units. Keep that as the minimum but let
        // TMP report all lines, including soft wraps after the player panel narrows the view.
        var page = T(adapter, "CooperativeNativePage");
        var label = M(page, "Label");
        var width = label.Body.Instructions.Single(i => i.Operand is MethodReference &&
            ((MethodReference)i.Operand).FullName == "System.Void UnityEngine.UI.LayoutElement::set_flexibleWidth(System.Single)");
        var resume = width.Previous;
        if (resume.OpCode != OpCodes.Ldc_R4 || (float)resume.Operand != 1f ||
            !(resume.Previous.Operand is GenericInstanceMethod) ||
            ((GenericInstanceMethod)resume.Previous.Operand).GenericArguments.Single().FullName != "UnityEngine.UI.LayoutElement" ||
            label.Parameters[1].Name != "navigation")
            throw new InvalidOperationException("Unexpected native page label layout");
        var preferred = M(page, "Size").Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
            .Single(m => m.FullName == "System.Void UnityEngine.UI.LayoutElement::set_preferredHeight(System.Single)");
        var gameObject = M(page, "UsePlayerPanel").Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
            .Single(m => m.Name == "get_gameObject");
        var active = M(page, "get_Visible").Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
            .Single(m => m.Name == "get_activeSelf");
        // Restrict this to the room overview's main column. The navigation bar and
        // player list have separate, fixed-height layouts and never scroll with it.
        Before(label, resume,
            Instruction.Create(OpCodes.Ldarg_2), Instruction.Create(OpCodes.Brtrue, resume),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, page.Fields.Single(f => f.Name == "inAside")),
            Instruction.Create(OpCodes.Brtrue, resume),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, page.Fields.Single(f => f.Name == "aside")),
            Instruction.Create(OpCodes.Callvirt, gameObject), Instruction.Create(OpCodes.Callvirt, active),
            Instruction.Create(OpCodes.Brfalse, resume),
            Instruction.Create(OpCodes.Dup), Instruction.Create(OpCodes.Ldc_R4, -1f), Instruction.Create(OpCodes.Callvirt, preferred));
    }
    static void Main(string[] args)
    {
        try
        {
            string input = args[0], output = args[2]; Directory.CreateDirectory(output);
            var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(input);
            foreach (string path in args.Skip(3)) resolver.AddSearchDirectory(path);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            var transport = AssemblyDefinition.ReadAssembly(Path.Combine(input, "DnoCoop.Transport.dll"), rp);
            target = transport.MainModule;
            var helper = AssemblyDefinition.ReadAssembly(args[1], rp);
            Merge(T(helper.MainModule, "NetworkAddressPolicy"));
            var policy = T(target, "NetworkAddressPolicy");
            var local = T(target, "LocalIpv4"); var udp = T(target, "UdpTransport");
            var choose = M(local, "DefaultAddress"); choose.Body = new MethodBody(choose);
            choose.Body.GetILProcessor().Emit(OpCodes.Call, M(policy, "DefaultAddress")); choose.Body.GetILProcessor().Emit(OpCodes.Ret);
            var start = M(udp, "Start");
            var check = start.Body.Instructions.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == "LocalIpv4" && ((MethodReference)i.Operand).Name == "CheckBind");
            var address = start.Body.Variables.Single(v => v.VariableType.FullName == "System.Net.IPAddress");
            // Insert before the address/port load, preserving all original argument and token validation.
            var loadAddress = check.Previous.Previous;
            if (!(loadAddress.Operand == address || loadAddress.OpCode == OpCodes.Ldloc_0) || check.Previous.OpCode != OpCodes.Ldarg_2) throw new Exception("Unexpected UDP bind stack");
            var bindStart = Instruction.Create(OpCodes.Ldloc, address);
            Before(start, loadAddress, bindStart, Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldfld, udp.Fields.Single(f => f.Name == "host")), Instruction.Create(OpCodes.Call, M(policy, "HostBind")), Instruction.Create(OpCodes.Stloc, address));
            foreach (var instruction in start.Body.Instructions) if (instruction.Operand == loadAddress) instruction.Operand = bindStart;
            var connect = M(udp, "Connect");
            Before(connect, connect.Body.Instructions[0], Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldarg_2),
                Instruction.Create(OpCodes.Call, M(policy, "ClientBind")), Instruction.Create(OpCodes.Starg, connect.Parameters[0]));
            var discovery = T(target, "LanDiscovery"); var sameSubnet = M(discovery, "SameSubnet"); var original = sameSubnet.Body.Instructions[0];
            Before(sameSubnet, original, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, discovery.Fields.Single(f => f.Name == "host")),
                Instruction.Create(OpCodes.Brfalse, original), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, M(policy, "DiscoveryPeer")), Instruction.Create(OpCodes.Ret));
            foreach (var reference in target.AssemblyReferences.Where(r => r.Name == helper.Name.Name || r.Name == transport.Name.Name).ToArray()) target.AssemblyReferences.Remove(reference);
            Finish(transport, Path.Combine(output, "DnoCoop.Transport.dll"));

            var runtime = AssemblyDefinition.ReadAssembly(Path.Combine(input, "DnoCoop.Runtime.dll"), rp); var rm = runtime.MainModule;
            var plugin = T(rm, "Plugin"); var lobbyStart = M(plugin, "StartLobby"); original = lobbyStart.Body.Instructions[0];
            var bind = plugin.Fields.Single(f => f.Name == "lobbyBind"); var remote = plugin.Fields.Single(f => f.Name == "lobbyAddress");
            Before(lobbyStart, original, Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Brtrue, original),
                Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, bind),
                Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, remote), Instruction.Create(OpCodes.Call, rm.ImportReference(M(policy, "ClientBind"))), Instruction.Create(OpCodes.Stfld, bind));
            var details = M(T(rm, "OpenRoomSettings"), "DrawRoomDetails");
            var prefix = details.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "本地监听 UDP：");
            var colon = prefix.Next.Next;
            var concat = details.Body.Instructions.SkipWhile(i => i != prefix).First(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "Concat");
            if (colon.OpCode != OpCodes.Ldstr || (string)colon.Operand != ":" || ((MethodReference)concat.Operand).Parameters.Count != 4) throw new Exception("Unexpected room detail text");
            prefix.OpCode = colon.OpCode = OpCodes.Nop; prefix.Operand = colon.Operand = null;
            concat.Operand = rm.ImportReference(M(policy, "DescribeRoom"));
            Finish(runtime, Path.Combine(output, "DnoCoop.Runtime.dll"));
            var adapter = AssemblyDefinition.ReadAssembly(Path.Combine(input, "DnoCoop.GameAdapter.dll"), rp);
            FitRoomLabels(adapter.MainModule);
            Finish(adapter, Path.Combine(output, "DnoCoop.GameAdapter.dll"));
            File.Copy(Path.Combine(input, "DnoCoop.Core.dll"), Path.Combine(output, "DnoCoop.Core.dll"), true);
            Console.WriteLine("Network addresses merged: EasyTier preference, all-interface IP host, routed client, loopback isolation, scrolling room labels.");
        }
        catch (Exception error) { Console.WriteLine(error); Environment.ExitCode = 1; }
    }
}
