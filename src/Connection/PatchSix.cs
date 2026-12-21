using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;
public static class PatchSix
{
    static ModuleDefinition module;
    static HashSet<string> changed;
    static TypeDefinition T(string name) { return module.Types.Single(t=>t.Name==name); }
    static MethodDefinition M(string type,string name,int args=-1) { return T(type).Methods.Single(m=>m.Name==name && (args<0 || m.Parameters.Count==args)); }
    static IEnumerable<TypeDefinition> Types(TypeDefinition t) { yield return t; foreach(var n in t.NestedTypes) foreach(var x in Types(n)) yield return x; }
    static int? Int(Instruction i) {
        switch(i.OpCode.Code) {
            case Code.Ldc_I4_M1:return -1; case Code.Ldc_I4_0:return 0; case Code.Ldc_I4_1:return 1; case Code.Ldc_I4_2:return 2;
            case Code.Ldc_I4_3:return 3; case Code.Ldc_I4_4:return 4; case Code.Ldc_I4_5:return 5; case Code.Ldc_I4_6:return 6;
            case Code.Ldc_I4_7:return 7; case Code.Ldc_I4_8:return 8; case Code.Ldc_I4:case Code.Ldc_I4_S:return Convert.ToInt32(i.Operand);
            default:return null;
        }
    }
    static void Set(MethodDefinition m,Instruction i,int from,int to) { if(Int(i)!=from) throw new Exception("Unexpected constant "+m.FullName); i.OpCode=OpCodes.Ldc_I4; i.Operand=to; changed.Add(m.FullName); }
    static void All(MethodDefinition m,int from,int to,int count) { var list=m.Body.Instructions.Where(i=>Int(i)==from).ToArray(); if(list.Length!=count) throw new Exception("Constant count "+m.FullName+" expected "+count+" got "+list.Length); foreach(var i in list) Set(m,i,from,to); }
    static void First(MethodDefinition m,int from,int to) { Set(m,m.Body.Instructions.First(i=>Int(i)==from),from,to); }
    static void Before(MethodDefinition m,Instruction anchor,params Instruction[] code) { var il=m.Body.GetILProcessor(); foreach(var i in code) il.InsertBefore(anchor,i); changed.Add(m.FullName); }
    static Instruction Store(MethodDefinition m,string field) { return m.Body.Instructions.Single(i=>i.OpCode==OpCodes.Stfld && ((FieldReference)i.Operand).Name==field); }
    static void ArrayLength(MethodDefinition m,string field) {
        var store=Store(m,field); var array=m.Body.Instructions.TakeWhile(i=>i!=store).Last(i=>i.OpCode==OpCodes.Newarr); Set(m,array.Previous,4,6);
    }
    static void NameExtras(MethodDefinition m,string field) {
        ArrayLength(m,field); var store=Store(m,field);
        for(int n=4;n<6;n++) Before(m,store,Instruction.Create(OpCodes.Dup),Instruction.Create(OpCodes.Ldc_I4,n),Instruction.Create(OpCodes.Ldstr,field=="names"?"":"队友 "+n),Instruction.Create(OpCodes.Stelem_Ref));
    }
    static string Hash(string path) { using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-",""); }
    static string Body(MethodDefinition m) { return m.HasBody?String.Join("\n",m.Body.Instructions.Select(i=>i.ToString())):""; }
    static void Write(AssemblyDefinition assembly,string input,string output,ReaderParameters rp) {
        var longCodes=typeof(OpCodes).GetFields().Where(f=>f.FieldType==typeof(OpCode)).Select(f=>(OpCode)f.GetValue(null)).Where(o=>o.OperandType==OperandType.InlineBrTarget).ToDictionary(o=>o.Name);
        foreach(var m in module.Types.SelectMany(Types).SelectMany(t=>t.Methods).Where(m=>changed.Contains(m.FullName))) {
            foreach(var i in m.Body.Instructions) if(i.OpCode.OperandType==OperandType.ShortInlineBrTarget) i.OpCode=longCodes[i.OpCode.Name.Substring(0,i.OpCode.Name.Length-2)];
            m.Body.MaxStackSize=Math.Max(8,m.Body.MaxStackSize);
        }
        module.Mvid=Guid.NewGuid(); assembly.Write(output);
        var before=AssemblyDefinition.ReadAssembly(input,rp); var after=AssemblyDefinition.ReadAssembly(output,rp);
        var newer=after.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName);
        int total=0,diff=0;
        foreach(var old in before.MainModule.Types.SelectMany(Types).SelectMany(t=>t.Methods)) {
            total++; var now=newer[old.FullName];
            if(Body(old)!=Body(now)) { if(!changed.Contains(old.FullName)) throw new Exception("Unexpected method change"); diff++; Console.WriteLine("CHANGED "+old.FullName); }
        }
        if(diff!=changed.Count || newer.Count!=total) throw new Exception("Diff count mismatch");
        Console.WriteLine("VERIFIED "+assembly.Name.Name+": "+total+" methods, "+diff+" intentional modifications.");
    }
    static void Core() {
        All(M("CommandSequencer",".ctor",2),4,6,1);
        All(M("InterestScheduler",".ctor"),4,6,1); All(M("InterestScheduler","Update"),3,5,1);
        All(M("SessionTimeAuthority",".ctor"),4,6,1);
        var dialogue=M("DialogueSequencer",".ctor"); All(dialogue,4,6,3);
        var init=dialogue.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="InitializeArray");
        if(init.Previous.OpCode!=OpCodes.Ldtoken || init.Previous.Previous.OpCode!=OpCodes.Dup) throw new Exception("Unexpected dialogue initialization");
        foreach(var i in new[]{init.Previous.Previous,init.Previous,init}) { i.OpCode=OpCodes.Nop; i.Operand=null; }
        for(int n=0;n<6;n++) Before(dialogue,Store(dialogue,"next"),Instruction.Create(OpCodes.Dup),Instruction.Create(OpCodes.Ldc_I4,n),Instruction.Create(OpCodes.Ldc_I4_1),Instruction.Create(OpCodes.Conv_I8),Instruction.Create(OpCodes.Stelem_I8));
        All(M("LobbyWire","ValidateRoster"),4,6,1); All(M("LobbyWire","ValidateRoster"),3,5,1); All(M("LobbyWire","ValidateRoster"),-16,-64,1);
        All(M("LobbyWire","Decode"),4,6,2);
        First(M("Protocol","Encode",2),4,6); First(M("Protocol","Decode",2),4,6);
        First(M("GlobalSpellState","Validate"),3,5); First(M("SpellCheckpoint","Validate"),3,5);
    }
    static void Transport() {
        NameExtras(M("LobbyConnection",".ctor"),"names"); All(M("LobbyConnection","get_CanJoin"),3,5,1);
        ArrayLength(M("UdpTransport",".ctor"),"sockets"); All(M("UdpTransport","AdmitParty"),3,5,1);
        First(M("UdpTransport","SendTo"),3,5); // Channel 3 remains the fourth wire channel.
    }
    static void Adapter() { First(M("GlobalSpellWorld","Commit"),3,5); }
    static void Runtime() {
        int sites=0;
        foreach(var m in module.Types.SelectMany(Types).SelectMany(t=>t.Methods).Where(m=>m.HasBody)) {
            foreach(var call in m.Body.Instructions.ToArray()) {
                var reference=call.Operand as MethodReference;
                if(reference==null || !((reference.DeclaringType.Name=="Protocol" && (reference.Name=="Encode" || reference.Name=="Decode") && reference.Parameters.Count==2) || (reference.DeclaringType.Name=="CommandSequencer" && reference.Name==".ctor" && reference.Parameters.Count==2))) continue;
                var recent=m.Body.Instructions.TakeWhile(i=>i!=call).Reverse().Take(10).ToArray();
                if(!recent.Any(i=>Int(i)==2) || !recent.Any(i=>i.Operand is FieldReference && ((FieldReference)i.Operand).Name=="party")) throw new Exception("Unexpected party capacity call "+m.FullName);
                Set(m,recent.Single(i=>Int(i)==4),4,6); sites++;
            }
            foreach(var i in m.Body.Instructions.ToArray()) {
                var reference=i.Operand as MethodReference;
                if(reference!=null && reference.DeclaringType.Name=="UdpTransport" && reference.Name=="get_PartyCount" && Int(i.Next)==3) Set(m,i.Next,3,5);
                if(i.OpCode==OpCodes.Ldstr && ((string)i.Operand).Contains("四人")) { i.Operand=((string)i.Operand).Replace("四人","六人"); changed.Add(m.FullName); }
            }
        }
        if(sites!=6) throw new Exception("Expected 6 party capacity call sites, saw "+sites);
        NameExtras(M("NetworkSession","PartyWaitingReceived"),"Names");
        var ui=M("Plugin","DrawNativeLobby");
        var bound=ui.Body.Instructions.Single(i=>Int(i)==4 && (i.Next.OpCode.Code==Code.Blt || i.Next.OpCode.Code==Code.Blt_S)); Set(ui,bound,4,6);
    }
    public static void Main(string[] args) { try { Run(args); } catch(Exception ex) { Console.WriteLine(ex); Environment.ExitCode=1; } }
    static void Run(string[] args) {
        var resolver=new DefaultAssemblyResolver(); foreach(var d in args.Skip(5)) resolver.AddSearchDirectory(d);
        var rp=new ReaderParameters{AssemblyResolver=resolver}; Directory.CreateDirectory(args[4]);
        var expected=new[]{"F116655E91C1BBCB7B02B5FCAF23D122E67483C61A9BF1BFB95EAB5C0E3A1F68","FFBD58BB123E4005B0B9C09EDB0F59CBF51A0FAD1EA20328D1F7AB8855444259",Hash(args[2]),Hash(args[3])};
        for(int n=0;n<4;n++) {
            if(Hash(args[n])!=expected[n]) throw new Exception("Unsupported input "+args[n]);
            var a=AssemblyDefinition.ReadAssembly(args[n],rp); module=a.MainModule; changed=new HashSet<string>();
            if(n==0)Core(); else if(n==1)Transport(); else if(n==2)Adapter(); else Runtime();
            Write(a,args[n],Path.Combine(args[4],a.Name.Name+".dll"),rp);
        }
    }
}
