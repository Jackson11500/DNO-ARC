using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;
class VerifyPeerPresence
{
    static int checks;
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);checks++;}
    static IEnumerable<TypeDefinition> Types(TypeDefinition t){yield return t;foreach(var n in t.NestedTypes)foreach(var x in Types(n))yield return x;}
    static string Body(MethodDefinition m){if(!m.HasBody)return "";var list=m.Body.Instructions;return String.Join("\n",list.Select(i=>{string op=i.OpCode.Name;if(i.OpCode.OperandType==OperandType.ShortInlineBrTarget)op=op.Substring(0,op.Length-2);object arg=i.Operand;if(arg is Instruction)arg=list.IndexOf((Instruction)arg);if(arg is Instruction[])arg=String.Join(",",((Instruction[])arg).Select(x=>list.IndexOf(x)));return op+" "+arg;}));}
    static bool Calls(MethodDefinition m,string type,string name){return m.Body.Instructions.Any(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).DeclaringType.Name==type&&((MethodReference)i.Operand).Name==name);}
    public static void Main(string[] args){try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run(string[] args)
    {
        var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));foreach(string dir in args.Skip(2))resolver.AddSearchDirectory(dir);var rp=new ReaderParameters{AssemblyResolver=resolver};
        using(var before=AssemblyDefinition.ReadAssembly(args[0],rp))using(var after=AssemblyDefinition.ReadAssembly(args[1],rp))
        {
            var current=after.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName);
            var allowed=new HashSet<string>{"NetworkSession.Boundary","NetworkSession.Dispose","NetworkSession.PartyMemberLeft","Plugin.Update","Plugin.OnGUI","Plugin.DrawSessionCard","Plugin.SessionCardRect"};int receive=0,changes=0;
            foreach(var original in before.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods))
            {
                Check(current.ContainsKey(original.FullName),"existing method retained");var m=current[original.FullName];
                if(Body(m)==Body(original))continue;changes++;
                if(original.Name.StartsWith("<.ctor>")&&Calls(m,"Protocol","Decode")){Check(Calls(m,"PresenceSession","Receive"),"receive hook exists");receive++;}
                else Check(allowed.Remove(original.DeclaringType.Name+"."+original.Name),"only intended presentation hooks change "+original.FullName);
            }
            Check(allowed.Count==0&&receive==1&&changes==8,"all eight hooks applied");
            foreach(var method in current.Values.Where(m=>m.DeclaringType.FullName.Contains("Presence")&&m.HasBody))foreach(var i in method.Body.Instructions)
            {
                if(i.Operand is Instruction)Check(method.Body.Instructions.Contains((Instruction)i.Operand),"branch stays inside method");
                var mr=i.Operand as MethodReference;var fr=i.Operand as FieldReference;
                if(mr!=null){Check(mr.Resolve()!=null,"method resolves "+mr);Check(!(mr.DeclaringType.Name=="EntityManager"&&(mr.Name.StartsWith("Set")||mr.Name.StartsWith("Destroy")||mr.Name.StartsWith("Add"))),"no world mutation");Check(mr.DeclaringType.Name!="SteamAPI","no Steam lifecycle");}
                if(fr!=null)Check(fr.Resolve()!=null,"field resolves "+fr);
            }
            Check(!after.MainModule.AssemblyReferences.Any(r=>r.Name.Contains("PresenceHelper")),"no external helper");
            var session=after.MainModule.Types.Single(t=>t.Name=="PresenceSession");
            Check(Calls(session.Methods.Single(m=>m.Name=="Receive"),"UdpTransport","get_SourceSlot"),"source identity from authenticated transport");
            var card=current.Values.Single(m=>m.DeclaringType.Name=="Plugin"&&m.Name=="DrawSessionCard");
            Check(Calls(card,"NetworkSession","RequestTime")&&Calls(card,"NetworkSession","RequestCheckpoint")&&Calls(card,"PresenceSession","Rows"),"original time/save actions retained");
            var gui=current.Values.Single(m=>m.DeclaringType.Name=="Plugin"&&m.Name=="OnGUI");
            Check(gui.Body.Instructions.Take(5).Any(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).Name=="Overlay"),"world overlay precedes original F8 gate");
            foreach(var old in before.MainModule.Resources.OfType<EmbeddedResource>())Check(old.GetResourceData().SequenceEqual(after.MainModule.Resources.OfType<EmbeddedResource>().Single(r=>r.Name==old.Name).GetResourceData()),"policy resource unchanged");
        }
        Console.WriteLine("PASS Presence IL: "+checks+" checks; eight hooks; original control actions and world policies preserved.");
    }
}
