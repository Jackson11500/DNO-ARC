using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;
class VerifyLobbyPresentation
{
    static IEnumerable<TypeDefinition> Types(TypeDefinition t) { yield return t; foreach(var nested in t.NestedTypes)foreach(var child in Types(nested))yield return child; }
    static string Body(MethodDefinition m) { if(!m.HasBody)return "";var body=m.Body.Instructions;return String.Join("\n",body.Select(i=>{string op=i.OpCode.Name;if(i.OpCode.OperandType==OperandType.ShortInlineBrTarget)op=op.Substring(0,op.Length-2);object arg=i.Operand;if(arg is Instruction)arg=body.IndexOf((Instruction)arg);if(arg is Instruction[])arg=String.Join(",",((Instruction[])arg).Select(x=>body.IndexOf(x)));return op+" "+arg;})); }
    static void Check(bool value,string message) { if(!value)throw new Exception(message); }
    static bool Calls(MethodDefinition m,string type,string name) { return m.HasBody&&m.Body.Instructions.Any(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).DeclaringType.Name==type&&((MethodReference)i.Operand).Name==name); }
    static void Main(string[] args) { try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;} }
    static void Run(string[] args)
    {
        var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(args[1]);foreach(var dir in args.Skip(2))resolver.AddSearchDirectory(dir);resolver.AddSearchDirectory(args[0]);
        var rp=new ReaderParameters{AssemblyResolver=resolver};int changed=0,refs=0;
        foreach(string file in new[]{"DnoCoop.GameAdapter.dll","DnoCoop.Runtime.dll"})
        {
            var original=AssemblyDefinition.ReadAssembly(Path.Combine(args[0],file),rp);
            var output=AssemblyDefinition.ReadAssembly(Path.Combine(args[1],file),rp);
            var methods=output.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods).ToArray();
            var added=new HashSet<MethodDefinition>(methods);
            foreach(var old in original.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods))
            {
                var current=methods.Single(m=>m.FullName==old.FullName);
                if(Body(old)==Body(current)){added.Remove(current);continue;}
                bool mapping=old.ReturnType.Name=="CooperativePerkEntry"&&old.Parameters.Count==1&&old.Parameters[0].ParameterType.Name=="PerkData";
                bool display=old.DeclaringType.Name=="Plugin"&&old.Name=="DrawNativeStartOptions";
                Check(mapping||display,"unexpected method change "+old.FullName);changed++;
                if(mapping)Check(Calls(current,"LobbyPerkPresentation","CreateEntry"),"entry mapping not applied");
                if(display)
                {
                    Check(Calls(current,"LobbyPerkPresentation","DrawCard")&&Calls(current,"LobbyPerkPresentation","CardDescription"),"card hook missing");
                    Check(current.Body.Instructions.Count(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).DeclaringType.Name=="CooperativeNativePage"&&((MethodReference)i.Operand).Name=="Button")==2,"seed/endless buttons changed");
                    var oldDelegates=old.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ldftn).Select(i=>i.Operand.ToString()).ToArray();
                    var newDelegates=current.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ldftn).Select(i=>i.Operand.ToString()).ToArray();
                    Check(oldDelegates.SequenceEqual(newDelegates),"original action delegates replaced");
                }
            }
            foreach(var m in added.Where(m=>m.HasBody))foreach(var i in m.Body.Instructions)
            {
                if(i.Operand is Instruction)Check(m.Body.Instructions.Contains((Instruction)i.Operand),"branch target");
                var mr=i.Operand as MethodReference;var fr=i.Operand as FieldReference;
                if(mr!=null){Check(mr.Resolve()!=null,"method "+mr);refs++;}
                if(fr!=null){Check(fr.Resolve()!=null,"field "+fr);refs++;}
            }
            Check(!output.MainModule.GetTypeReferences().Any(t=>t.Scope.Name=="LobbyPerkPresentation"),"external helper dependency");
            if(file.Contains("GameAdapter"))
            {
                var helper=output.MainModule.Types.Single(t=>t.Name=="LobbyPerkPresentation");
                var draw=helper.Methods.Single(m=>m.Name=="DrawCard");
                Check(Calls(draw,"Image","set_sprite"),"native sprite not used");
                Check(!helper.Methods.Any(m=>Calls(m,"PerksWindow","Setup")||Calls(m,"EntityManager","SetComponentData")||Calls(m,"LocalizationSettings","set_SelectedLocale")),"single player/language/simulation mutation");
                Check(draw.Body.ExceptionHandlers.Any(e=>e.HandlerType==ExceptionHandlerType.Catch),"UI fallback missing");
                Check(Calls(draw,"CooperativeNativePage","Button"),"fallback does not retain action button");
            }
        }
        Check(changed==2,"expected exactly two existing methods changed");
        Console.WriteLine("PASS lobby presentation: 2 intended methods; original callbacks/seed/endless/sandbox retained; "+refs+" references resolved.");
    }
}
