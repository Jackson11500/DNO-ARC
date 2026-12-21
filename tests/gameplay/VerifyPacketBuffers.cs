using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Undo only the permitted substitutions in memory. Compare the complete
// remaining program, including the original checks, writes and finally blocks.
static class VerifyPacketBuffers
{
    const string Helper = "DnoCoop.Core.PacketBuffers";
    static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidDataException("PacketBuffers: " + what);
    }

    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return "";
        var b = m.Body;
        var code = b.Instructions;
        var indexes = code.Select((i,n) => new { i,n }).ToDictionary(p => p.i, p => p.n);
        Func<Instruction,int> id = i => i == null ? -1 : indexes[i];
        return String.Join("|", b.Variables.Select(v => v.VariableType.FullName)) + "\n" +
            String.Join("\n",code.Select(i => i.OpCode.Name + " " + (i.Operand is Instruction ?
                id((Instruction)i.Operand).ToString() : i.Operand is Instruction[] ?
                String.Join(",",((Instruction[])i.Operand).Select(id)) : Convert.ToString(i.Operand)))) +
            String.Join("|",b.ExceptionHandlers.Select(h => String.Join(":",h.HandlerType,
                id(h.TryStart),id(h.TryEnd),id(h.HandlerStart),id(h.HandlerEnd),id(h.FilterStart),h.CatchType)));
    }

    static Instruction Hook(MethodDefinition m,string name)
    {
        return m.Body.Instructions.Single(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference &&
            ((MethodReference)i.Operand).DeclaringType.FullName == Helper && ((MethodReference)i.Operand).Name == name);
    }

    static void UndoStream(MethodDefinition old,MethodDefinition next,bool bootstrap)
    {
        var code=next.Body.Instructions;
        var start=Hook(next, bootstrap ? "ForBootstrap":"ForPacket");
        var end=Hook(next, bootstrap ? "BootstrapBytes":"PacketBytes");
        Check(start.Previous.OpCode==OpCodes.Ldarg_0 && start.Next.OpCode==OpCodes.Stloc_0 &&
            end.Previous.OpCode==OpCodes.Ldarg_0 && end.Previous.Previous.OpCode==OpCodes.Ldloc_0,
            "stream operands");
        start.Previous.OpCode=OpCodes.Newobj;
        start.Previous.Operand=old.Body.Instructions.Single(i => i.OpCode==OpCodes.Newobj &&
            i.Operand.ToString()=="System.Void System.IO.MemoryStream::.ctor()").Operand;
        code.Remove(start);
        code.Remove(end.Previous);
        end.OpCode=OpCodes.Callvirt;
        end.Operand=old.Body.Instructions.Single(i => i.OpCode==OpCodes.Callvirt &&
            i.Operand.ToString()=="System.Byte[] System.IO.MemoryStream::ToArray()").Operand;
    }

    static void UndoRaw(MethodDefinition m)
    {
        var call=Hook(m,"ReserveRaw");
        Check(call.Previous.OpCode==OpCodes.Ldloc_0 && call.Previous.Previous.OpCode==OpCodes.Ldarg_0 &&
            call.Previous.Previous.Previous.OpCode==OpCodes.Brfalse_S && call.Next.OpCode==OpCodes.Ldarg_0,
            "raw branch only");
        var code=m.Body.Instructions;
        code.Remove(call.Previous);
        code.Remove(call.Previous);
        code.Remove(call);
    }

    static void Main(string[] args)
    {
        using(var old=ModuleDefinition.ReadModule(args[0]))
        using(var next=ModuleDefinition.ReadModule(args[1]))
        {
            var helper=next.GetType(Helper);
            Check(old.GetType(Helper)==null && helper!=null && !helper.IsPublic &&
                !helper.Fields.Any(f=>!f.IsLiteral) && next.Mvid!=old.Mvid, "helper or mutable storage");
            Check(old.AssemblyReferences.Select(r=>r.FullName).SequenceEqual(next.AssemblyReferences.Select(r=>r.FullName)),
                "assembly references");
            var methods=next.GetTypes().Where(t=>t!=helper).SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName);
            var original=old.GetTypes().SelectMany(t=>t.Methods).ToArray();
            Check(methods.Count==original.Length,"unexpected methods");
            int changed=0;
            foreach(var m in original)
            {
                var target=methods[m.FullName];
                if(m.DeclaringType.FullName=="DnoCoop.Core.Protocol" && m.Name=="Encode" && m.Parameters.Count==2)
                { UndoStream(m,target,false); ++changed; }
                if(m.DeclaringType.FullName=="DnoCoop.Core.BootstrapWire" && m.Name=="Encode")
                { UndoStream(m,target,true); ++changed; }
                if(m.DeclaringType.FullName=="DnoCoop.Core.FogWire" && m.Name=="WriteCells")
                { UndoRaw(target); ++changed; }
                Check(Body(m)==Body(target), m.FullName);
            }
            Check(changed==3,"hook count");
            Console.WriteLine("PASS packet buffers IL: {0} original methods, three guarded bodies, validation and cleanup preserved",methods.Count);
        }
    }
}
