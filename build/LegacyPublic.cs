using System;
using System.Linq;
using System.Net;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Only for the pinned Mono release. The public installer has no relay service.
static class LegacyPublic
{
    static void Main(string[] args)
    {
        using (var assembly = AssemblyDefinition.ReadAssembly(args[0]))
        {
            var module = assembly.MainModule;
            var plugin = module.GetType("DnoCoop.Runtime.Plugin");
            var factory = plugin.Methods.Single(m => m.Name == "NewInternetDirectory");
            var directory = module.GetType("DnoCoop.Runtime.InternetDirectory");
            var exception = directory.Methods.Single(m => m.Name == "Request").Body.Instructions
                .Where(i => i.OpCode == OpCodes.Newobj).Select(i => (MethodReference)i.Operand)
                .First(m => m.DeclaringType.FullName == "System.IO.IOException" && m.Parameters.Count == 1);
            factory.Body = new MethodBody(factory);
            var il = factory.Body.GetILProcessor();
            il.Emit(OpCodes.Ldstr, "公开版请使用局域网或手动 IP 加入。");
            il.Emit(OpCodes.Newobj, exception);
            il.Emit(OpCodes.Throw);

            int removed = 0;
            foreach (var method in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
            foreach (var i in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldstr))
            {
                var value = (string)i.Operand;
                IPAddress address;
                if (value.Split('.').Length == 4 && IPAddress.TryParse(value, out address) && !IPAddress.IsLoopback(address))
                {
                    if (method.Name != "Request" && method.Name != "JoinInternetRoom")
                        throw new Exception("Unexpected endpoint in " + method.FullName);
                    i.Operand = "relay.invalid";
                    removed++;
                }
                if (value == "创建互联网多人房间" || value == "加入互联网房间")
                    i.Operand = "中继（公开版不可用）";
            }
            if (removed != 2) throw new Exception("Unexpected relay layout");
            assembly.Write(args[1]);
        }
    }
}
