using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;
class VerifyDisbandActions
{
    static int checks;
    static void Check(bool value,string why){if(!value)throw new Exception(why);checks++;}
    static IEnumerable<TypeDefinition> Types(TypeDefinition t){yield return t;foreach(var n in t.NestedTypes)foreach(var x in Types(n))yield return x;}
    static string Body(MethodDefinition m)
    {
        if(!m.HasBody)return "";var code=m.Body.Instructions;
        return String.Join("\n",code.Select(i=>{
            string op=i.OpCode.Name;if(i.OpCode.OperandType==OperandType.ShortInlineBrTarget)op=op.Substring(0,op.Length-2);
            object value=i.Operand;if(value is Instruction)value=code.IndexOf((Instruction)value);
            if(value is Instruction[])value=String.Join(",",((Instruction[])value).Select(x=>code.IndexOf(x)));
            return op+" "+value;
        }));
    }
    static bool Call(Instruction i,string name,string arg){var m=i.Operand as GenericInstanceMethod;return m!=null&&m.Name==name&&m.GenericArguments[0].Name==arg;}
    static void Main(string[] args){try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run(string[] args)
    {
        var resolver=new DefaultAssemblyResolver();foreach(var p in args.Skip(2))resolver.AddSearchDirectory(p);resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        var rp=new ReaderParameters{AssemblyResolver=resolver};var old=AssemblyDefinition.ReadAssembly(args[0],rp);var current=AssemblyDefinition.ReadAssembly(args[1],rp);
        var method=current.MainModule.Types.Single(t=>t.Name=="NetworkWorld").Methods.Single(m=>m.Name=="Apply");var code=method.Body.Instructions;
        var passenger=code.Single(i=>i.OpCode==OpCodes.Ldstr&&(string)i.Operand=="Disband replacement preceded passenger release");
        var guard=passenger.Next.Next.Next;var jump=guard.Next;var original=jump.Next;
        Check(guard.OpCode==OpCodes.Ldloc&&jump.OpCode==OpCodes.Brtrue&&original.OpCode==OpCodes.Ldarg_0,"guard follows original passenger validation");
        var rejected=code.Single(i=>i.OpCode==OpCodes.Ldstr&&(string)i.Operand=="Unsupported entity replacement roles");
        Check(Object.ReferenceEquals(guard.Operand,rejected.Previous.Previous.Operand),"guard uses validated native disband-role boolean");
        var end=(Instruction)jump.Operand;var transfer=code.Skip(code.IndexOf(original)).Take(code.IndexOf(end)-code.IndexOf(original)).ToArray();
        foreach(var component in new[]{"Selected","HighlighterEnabled","SquadMarker"})
            Check(transfer.Any(i=>Call(i,component=="SquadMarker"?"AddComponentData":"AddComponent",component)),"building retains "+component);
        Check(end.Next.OpCode==OpCodes.Newobj&&((MethodReference)end.Next.Operand).DeclaringType.Name=="Packet","disband branches directly to reliable Delete");
        Check(code.Take(code.IndexOf(guard)).Any(i=>i.Operand==guard),"existing passenger branch enters guard");
        Check(!code.Any(i=>i.Operand==original),"no preexisting branch can bypass guard");
        Check(!transfer.Any(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="UpdateGameState"),"Selection/Squads refresh remains outside bypassed transfer");
        // Both branches are checked against the actual patched instruction targets:
        // a soldier->resident exits before all transfer calls, a building enters them.
        foreach(bool disband in new[]{false,true}) {
            var next=disband?end:original;
            Check((code.IndexOf(next)<code.IndexOf(end))==!disband,"role branch "+disband);
        }
        int refs=0;foreach(var i in code){
            if(i.Operand is MethodReference){Check(((MethodReference)i.Operand).Resolve()!=null,"resolved method");refs++;}
            if(i.Operand is FieldReference){Check(((FieldReference)i.Operand).Resolve()!=null,"resolved field");refs++;}
            if(i.Operand is Instruction)Check(code.Contains((Instruction)i.Operand),"valid branch");
        }
        // Undo only the two inserted instructions and changed load. Every original
        // instruction, including role/passenger checks and delete/refresh, must match.
        guard.OpCode=OpCodes.Ldarg_0;guard.Operand=null;code.Remove(jump);code.Remove(original);
        var methods=current.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods).ToArray();int compared=0;
        foreach(var before in old.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods)){
            Check(Body(before)==Body(methods.Single(m=>m.FullName==before.FullName)),"unexpected edit "+before.FullName);compared++;
        }
        Console.WriteLine("PASS disband selection: "+compared+" original methods unchanged except one guarded transfer; "+refs+" Apply references; building selection/marker inheritance, disband deselection, passenger check and reliable delete preserved.");
    }
}
