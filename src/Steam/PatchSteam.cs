using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static MethodDefinition M(TypeDefinition t, string name) { return t.Methods.Single(m => m.Name == name); }
    static void Before(MethodDefinition m, Instruction p, params Instruction[] list) { foreach (var i in list) m.Body.GetILProcessor().InsertBefore(p, i); }
    static void Tail(MethodDefinition m, params Instruction[] list)
    {
        foreach (var ret in m.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
        {
            ret.OpCode = OpCodes.Nop; var last = ret;
            foreach (var source in list.Concat(new[] { Instruction.Create(OpCodes.Ret) }))
            { var i = Instruction.Create(OpCodes.Nop); i.OpCode = source.OpCode; i.Operand = source.Operand; m.Body.GetILProcessor().InsertAfter(last, i); last = i; }
        }
    }
    static void Main(string[] args)
    {
        try
        {
            var resolver = new DefaultAssemblyResolver(); foreach (var path in args.Skip(3)) resolver.AddSearchDirectory(path);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            var assembly = AssemblyDefinition.ReadAssembly(args[0], rp); target = assembly.MainModule;
            var helper = AssemblyDefinition.ReadAssembly(args[1], rp);
            Merge(helper.MainModule.Types.Single(t => t.Name == "SteamFriendsBridge"));
            var bridge = types["DnoCoop.Runtime.SteamFriendsBridge"];
            var plugin = target.Types.Single(t => t.Name == "Plugin");
            var update = M(plugin, "Update"); Before(update, update.Body.Instructions[0], Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(bridge, "Tick")));
            var draw = M(plugin, "DrawNativeLobby"); var drawStart = draw.Body.Instructions[0];
            Before(draw, drawStart, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, M(bridge, "Draw")),
                Instruction.Create(OpCodes.Call, M(bridge, "Waiting")), Instruction.Create(OpCodes.Brfalse, drawStart), Instruction.Create(OpCodes.Ret));
            int buttons = 0, labels = 0;
            foreach (var i in draw.Body.Instructions)
            {
                var call = i.Operand as MethodReference; if (call == null || call.DeclaringType.Name != "CooperativeNativePage") continue;
                if (call.Name == "Button") { i.OpCode = OpCodes.Call; i.Operand = M(bridge, "Button"); buttons++; }
                if (call.Name == "Label") { i.OpCode = OpCodes.Call; i.Operand = M(bridge, "Label"); labels++; }
            }
            if (buttons == 0 || labels == 0) throw new Exception("Native lobby UI changed");
            var details = M(plugin, "DrawHostConnectionDetails"); var start = details.Body.Instructions[0];
            Before(details, start, Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, M(bridge, "Details")), Instruction.Create(OpCodes.Brtrue, start), Instruction.Create(OpCodes.Ret));
            var discovery = M(plugin, "TickDiscovery"); start = discovery.Body.Instructions[0];
            Before(discovery, start, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(bridge, "Discovery")), Instruction.Create(OpCodes.Brtrue, start), Instruction.Create(OpCodes.Ret));
            var internet = M(plugin, "TickInternetDirectory"); start = internet.Body.Instructions[0];
            Before(internet, start, Instruction.Create(OpCodes.Call, M(bridge, "Active")), Instruction.Create(OpCodes.Brfalse, start), Instruction.Create(OpCodes.Ret));
            Tail(M(plugin, "ResetLobby"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(bridge, "Reset")));
            var shutdown = M(plugin, "OnDestroy"); Before(shutdown, shutdown.Body.Instructions[0], Instruction.Create(OpCodes.Call, M(bridge, "Shutdown")));
            foreach (var t in target.Types.SelectMany(AllTypes)) foreach (var m in t.Methods) if (m.HasBody) { LongBranches(m); m.Body.MaxStackSize = Math.Max(16, m.Body.MaxStackSize); }
            target.Mvid = Guid.NewGuid(); assembly.Write(args[2]); Console.WriteLine("Steam Lobby + P2P carrier merged; UDP/session protocol unchanged.");
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
