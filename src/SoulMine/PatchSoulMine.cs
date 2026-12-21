using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Human SoulMine is a map placement even when this map has no such sites.
// Keep the existing Build request and the host's fixed-site validator.
public static class PatchSoulMine
{
    static bool Component(Instruction i, string method, string type)
    {
        var call = i.Operand as GenericInstanceMethod;
        return i.OpCode == OpCodes.Call && call != null && call.Name == method &&
            call.DeclaringType.FullName == "Unity.Entities.EntityManager" &&
            call.GenericArguments.Count == 1 && call.GenericArguments[0].FullName == type;
    }

    static MethodReference AllowGeometry(MethodDefinition geometry)
    {
        var code = geometry.Body.Instructions;
        var farm = code.Single(i => Component(i, "HasComponent", "Components.FarmField"));
        var mine = code.Single(i => Component(i, "HasComponent", "Components.SoulMine"));
        var tail = code.Skip(code.IndexOf(farm) + 1).ToArray();
        if (!tail.Select(i => i.OpCode.Code).SequenceEqual(new[] {
                Code.Brtrue, Code.Ldarg_0, Code.Ldfld, Code.Stloc_0, Code.Ldloca_S, Code.Ldarg_1,
                Code.Call, Code.Ldc_I4_0, Code.Ceq, Code.Ret, Code.Ldc_I4_0, Code.Ret }) ||
            tail[0].Operand != tail[10] || mine != tail[6] ||
            ((FieldReference)tail[2].Operand).Name != "manager")
            throw new InvalidOperationException("Unexpected farm field / SoulMine geometry guard");

        // Keep the existing four component prerequisites, then simply return !FarmField.
        var il = geometry.Body.GetILProcessor();
        foreach (var i in tail.Take(7).Concat(tail.Skip(10))) il.Remove(i);
        return (MethodReference)mine.Operand;
    }

    static void RequirePlacement(MethodDefinition resolve, MethodReference hasMine)
    {
        var code = resolve.Body.Instructions;
        var read = code.Single(i => Component(i, "GetComponentData", "Components.BuildingBase"));
        var prefab = resolve.Parameters.Single(p => p.Name == "prefab" && p.ParameterType.FullName == "Unity.Entities.Entity&");
        var manager = read.Previous.Previous.Previous;
        var map = code.Single(i => i.Operand is MethodReference &&
            ((MethodReference)i.Operand).FullName == "System.Boolean Utility.NativeContainers.GlobalMap::HasPlacementForObjectId(System.Int32)");
        var fixedSite = code.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "CheckFixedPlacement");
        if (read.Previous.OpCode != OpCodes.Ldobj || read.Previous.Previous.Operand != prefab ||
            manager.OpCode != OpCodes.Ldloca_S || ((VariableDefinition)manager.Operand).VariableType.FullName != "Unity.Entities.EntityManager" ||
            manager.Previous.OpCode != OpCodes.Stloc_S || manager.Previous.Operand != manager.Operand ||
            ((FieldReference)manager.Previous.Previous.Operand).Name != "manager" || read.Offset >= map.Offset ||
            code.Any(i => i.Offset > read.Offset && i.Offset < map.Offset && i.Operand == manager.Operand) ||
            map.Next.OpCode != OpCodes.Brfalse || fixedSite.Next.OpCode != OpCodes.Ret ||
            map.Next.Operand != fixedSite.Next.Next || fixedSite.Offset <= map.Offset)
            throw new InvalidOperationException("Unexpected fixed placement dispatch or prefab source");

        // Mirror ConstructionSystem.InitializeConstruction and NativeConstructionOverlay.
        // The EntityManager copy used to read BuildingBase is still live here. A missing
        // placement must hit CheckFixedPlacement and return InvalidPosition before spend.
        var il = resolve.Body.GetILProcessor();
        var branch = map.Next;
        il.InsertBefore(branch, Instruction.Create(OpCodes.Brtrue, branch.Next));
        il.InsertBefore(branch, Instruction.Create(OpCodes.Ldloca_S, (VariableDefinition)manager.Operand));
        il.InsertBefore(branch, Instruction.Create(OpCodes.Ldarg_S, prefab));
        il.InsertBefore(branch, Instruction.Create(OpCodes.Ldobj, (TypeReference)read.Previous.Operand));
        il.InsertBefore(branch, Instruction.Create(OpCodes.Call, hasMine));
    }

    static void PreviewOffSite(MethodDefinition preview, MethodReference hasMine)
    {
        var code = preview.Body.Instructions;
        var exists = code.Single(i => i.Operand is MethodReference &&
            ((MethodReference)i.Operand).FullName == "System.Boolean Unity.Entities.EntityManager::Exists(Unity.Entities.Entity)");
        var result = (Instruction)exists.Next.Operand;
        var check = code.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "Check");
        if (check.Next.OpCode != OpCodes.Stloc_0 || check.Next.Next.OpCode != OpCodes.Ldloc_0 ||
            check.Next.Next.Next.OpCode != OpCodes.Ldc_I4_3 || check.Next.Next.Next.Next.OpCode != OpCodes.Bne_Un ||
            check.Next.Next.Next.Next.Operand != result || exists.Previous.OpCode != OpCodes.Ldloc_1 ||
            exists.Previous.Previous.OpCode != OpCodes.Ldloca_S || exists.Next.OpCode != OpCodes.Brfalse ||
            result.OpCode != OpCodes.Ldloc_0 || result.Next.OpCode != OpCodes.Ret)
            throw new InvalidOperationException("Unexpected preview status or prefab guard");

        var manager = (VariableDefinition)exists.Previous.Previous.Operand;
        var bound = preview.Parameters.Single(p => p.Name == "bound" && p.ParameterType.FullName == "Unity.Mathematics.int4&");
        var position = preview.Parameters.Single(p => p.Name == "position" && p.ParameterType.FullName == "Unity.Mathematics.float3&");
        var snap = preview.DeclaringType.Methods.Single(m => m.Name == "SnapBounds");
        var fields = preview.Module.GetMemberReferences().OfType<FieldReference>().ToArray();
        var orientation = fields.First(f => f.DeclaringType.FullName == "DnoCoop.Core.BuildRequest" && f.Name == "Orientation");
        var il = preview.Body.GetILProcessor();
        var original = exists.Next.Next;
        Action<Instruction> emit = i => il.InsertBefore(original, i);
        emit(Instruction.Create(OpCodes.Ldloca_S, manager));
        emit(Instruction.Create(OpCodes.Ldloc_1));
        emit(Instruction.Create(OpCodes.Call, hasMine));
        emit(Instruction.Create(OpCodes.Brfalse, original));

        // CheckFixedPlacement fills the bounds even for a blocked or fogged site.
        // Only an unmatched cursor leaves default(int4). Draw its red preview at
        // the cursor, discarding SnapBounds' status and preserving InvalidPosition.
        foreach (string name in new[] { "x", "y", "z", "w" })
        {
            var field = fields.First(f => f.DeclaringType.FullName == "Unity.Mathematics.int4" && f.Name == name);
            emit(Instruction.Create(OpCodes.Ldarg_S, bound));
            emit(Instruction.Create(OpCodes.Ldfld, field));
            emit(Instruction.Create(OpCodes.Brtrue, result));
        }
        emit(Instruction.Create(OpCodes.Ldarg_0));
        emit(Instruction.Create(OpCodes.Ldloc_1));
        emit(Instruction.Create(OpCodes.Ldarg_2));
        emit(Instruction.Create(OpCodes.Ldarg_3));
        emit(Instruction.Create(OpCodes.Ldarg_1));
        emit(Instruction.Create(OpCodes.Ldfld, orientation));
        emit(Instruction.Create(OpCodes.Ldarg_S, position));
        emit(Instruction.Create(OpCodes.Ldarg_S, bound));
        emit(Instruction.Create(OpCodes.Call, snap));
        emit(Instruction.Create(OpCodes.Pop));
        emit(Instruction.Create(OpCodes.Br, result));
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length != 4) throw new ArgumentException("inputAdapter.dll outputAdapter.dll refsDir coreDir");
            using (var resolver = new DefaultAssemblyResolver())
            {
                resolver.AddSearchDirectory(args[3]);
                resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
                resolver.AddSearchDirectory(args[2]);
                using (var assembly = AssemblyDefinition.ReadAssembly(args[0], new ReaderParameters { AssemblyResolver = resolver }))
                {
                    var adapter = assembly.MainModule.GetType("DnoCoop.GameAdapter.ConstructionCommandAdapter");
                    var hasMine = AllowGeometry(adapter.Methods.Single(m => m.Name == "SupportsGeometry"));
                    RequirePlacement(adapter.Methods.Single(m => m.Name == "CheckResolved"), hasMine);
                    PreviewOffSite(adapter.Methods.Single(m => m.Name == "CheckPreview"), hasMine);
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
                    assembly.MainModule.Mvid = Guid.NewGuid();
                    assembly.Write(args[1]);
                }
            }
            Console.WriteLine("SoulMine enabled in cooperative preview and host validation, restricted to map placements.");
            return 0;
        }
        catch (Exception error) { Console.WriteLine(error); return 1; }
    }
}
