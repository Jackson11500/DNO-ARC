using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Native disband destroys the soldier without selecting/grouping the returned
// resident. Only building upgrades inherit local selection and squad markers.
public static class PatchDisbandActions
{
    static bool Call(Instruction i,string name,string argument)
    {
        var m=i.Operand as GenericInstanceMethod;
        return m!=null && m.Name==name && m.GenericArguments.Count==1 && m.GenericArguments[0].Name==argument;
    }
    public static void Main(string[] args)
    {
        try { Run(args); } catch(Exception e) { Console.WriteLine(e); Environment.ExitCode=1; }
    }
    static void Run(string[] args)
    {
        var resolver=new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        foreach(var path in args.Skip(2)) resolver.AddSearchDirectory(path);
        using(var assembly=AssemblyDefinition.ReadAssembly(args[0],new ReaderParameters{AssemblyResolver=resolver})) {
            var world=assembly.MainModule.Types.Single(t=>t.Name=="NetworkWorld");
            var method=world.Methods.Single(m=>m.Name=="Apply"); var code=method.Body.Instructions;
            var invalid=code.Single(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="Unsupported entity replacement roles");
            var loaded=invalid.Previous.Previous;
            var role=loaded.Operand as VariableDefinition;
            if((loaded.OpCode!=OpCodes.Ldloc && loaded.OpCode!=OpCodes.Ldloc_S) || role==null || role.VariableType.FullName!="System.Boolean" ||
                invalid.Previous.OpCode.FlowControl!=FlowControl.Cond_Branch)
                throw new InvalidOperationException("Validated disband role local shape changed");
            var passenger=code.Single(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="Disband replacement preceded passenger release");
            var start=passenger.Next.Next.Next;
            if(passenger.Next.OpCode!=OpCodes.Newobj || passenger.Next.Next.OpCode!=OpCodes.Throw || start.OpCode!=OpCodes.Ldarg_0)
                throw new InvalidOperationException("Post-passenger validation boundary changed");
            var squad=code.Skip(code.IndexOf(start)).First(i=>Call(i,"HasComponent","SquadMarker"));
            var end=squad.Next.Operand as Instruction;
            if(squad.Next.OpCode.FlowControl!=FlowControl.Cond_Branch || end==null || end.OpCode!=OpCodes.Ldarg_0)
                throw new InvalidOperationException("Replacement selection transfer boundary changed");
            var transfer=code.Skip(code.IndexOf(start)).Take(code.IndexOf(end)-code.IndexOf(start)).ToArray();
            if(!transfer.Any(i=>Call(i,"AddComponent","Selected")) || !transfer.Any(i=>Call(i,"AddComponent","HighlighterEnabled")) ||
                !transfer.Any(i=>Call(i,"AddComponentData","SquadMarker")) ||
                end.Next.OpCode!=OpCodes.Newobj || ((MethodReference)end.Next.Operand).DeclaringType.Name!="Packet")
                throw new InvalidOperationException("Expected selection/highlight/squad transfer before reliable delete");
            // Retain the existing instruction identity: all incoming branches from
            // the passenger checks must enter the guard, not skip over it.
            start.OpCode=OpCodes.Ldloc; start.Operand=role;
            var il=method.Body.GetILProcessor(); var branch=Instruction.Create(OpCodes.Brtrue,end);
            il.InsertAfter(start,branch); il.InsertAfter(branch,Instruction.Create(OpCodes.Ldarg_0));
            foreach(var i in code.Where(i=>i.OpCode.OperandType==OperandType.ShortInlineBrTarget)) {
                string name=i.OpCode.Name.Substring(0,i.OpCode.Name.Length-2);
                i.OpCode=(OpCode)typeof(OpCodes).GetFields().Single(f=>f.FieldType==typeof(OpCode) && ((OpCode)f.GetValue(null)).Name==name).GetValue(null);
            }
            method.Body.MaxStackSize=Math.Max(16,method.Body.MaxStackSize);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
            assembly.MainModule.Mvid=Guid.NewGuid(); assembly.Write(args[1]);
            Console.WriteLine("Disband replacement no longer inherits Selected/HighlighterEnabled/SquadMarker; building remap and reliable delete/refresh unchanged.");
        }
    }
}
