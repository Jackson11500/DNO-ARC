using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;
class PatchConfig
{
    static TypeDefinition T(ModuleDefinition m,string name) { return m.Types.Single(t=>t.Name==name); }
    static MethodDefinition M(TypeDefinition t,string name) { return t.Methods.Single(m=>m.Name==name); }
    static FieldDefinition F(TypeDefinition t,string name) { return t.Fields.Single(f=>f.Name==name); }
    static Instruction C(Instruction i) { var n=Instruction.Create(OpCodes.Nop); n.OpCode=i.OpCode;n.Operand=i.Operand;return n; }
    static void Before(MethodDefinition m,Instruction a,params Instruction[] code) { foreach(var i in code)m.Body.GetILProcessor().InsertBefore(a,i); }
    static void After(MethodDefinition m,Instruction a,params Instruction[] code) { foreach(var i in code){m.Body.GetILProcessor().InsertAfter(a,i);a=i;} }
    static Instruction Store(MethodDefinition m,string name) {return m.Body.Instructions.Single(i=>i.OpCode==OpCodes.Stfld && ((FieldReference)i.Operand).Name==name);}
    static MethodDefinition Getter(TypeDefinition t,string name,FieldDefinition f) {
        var m=new MethodDefinition("get_"+name,MethodAttributes.Public|MethodAttributes.HideBySig|MethodAttributes.SpecialName,t.Module.TypeSystem.Int32);
        t.Methods.Add(m);var il=m.Body.GetILProcessor();il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldfld,f);il.Emit(OpCodes.Ret);
        t.Properties.Add(new PropertyDefinition(name,PropertyAttributes.None,t.Module.TypeSystem.Int32){GetMethod=m});return m;
    }
    static void ExtendBranches(ModuleDefinition m) {
        var codes=typeof(OpCodes).GetFields().Where(f=>f.FieldType==typeof(OpCode)).Select(f=>(OpCode)f.GetValue(null)).Where(o=>o.OperandType==OperandType.InlineBrTarget).ToDictionary(o=>o.Name);
        foreach(var type in m.Types) foreach(var method in type.Methods.Where(x=>x.HasBody)) {
            foreach(var i in method.Body.Instructions) if(i.OpCode.OperandType==OperandType.ShortInlineBrTarget)i.OpCode=codes[i.OpCode.Name.Substring(0,i.OpCode.Name.Length-2)];
            method.Body.MaxStackSize=Math.Max(8,method.Body.MaxStackSize);
        }
    }
    static void Limit(MethodDefinition m,MethodReference capacity,FieldReference transport) {
        Instruction constant;
        if(m.Name=="AdmitParty")constant=m.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldc_I4 && (int)i.Operand==5);
        else constant=m.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="get_PartyCount").Next;
        if(constant.OpCode!=OpCodes.Ldc_I4 || (int)constant.Operand!=5)throw new Exception("Capacity constant missing: "+m.FullName);
        constant.OpCode=OpCodes.Ldarg_0;constant.Operand=null;
        var code=new List<Instruction>();if(transport!=null)code.Add(Instruction.Create(OpCodes.Ldfld,transport));
        code.Add(Instruction.Create(OpCodes.Call,capacity));code.Add(Instruction.Create(OpCodes.Ldc_I4_1));code.Add(Instruction.Create(OpCodes.Sub));After(m,constant,code.ToArray());
    }
    public static void Main(string[] args) {try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run(string[] args) {
        string input=args[0],output=args[1];Directory.CreateDirectory(output);
        var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(input);foreach(var dir in args.Skip(2))resolver.AddSearchDirectory(dir);
        var rp=new ReaderParameters{AssemblyResolver=resolver};
        var core=AssemblyDefinition.ReadAssembly(Path.Combine(input,"DnoCoop.Core.dll"),rp);var cm=core.MainModule;
        var packet=T(cm,"LobbyPacket");var cap=new FieldDefinition("PlayerCapacity",FieldAttributes.Public,cm.TypeSystem.Byte);packet.Fields.Add(cap);
        var ctor=M(packet,".ctor");Before(ctor,ctor.Body.Instructions.Last(),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldc_I4_6),Instruction.Create(OpCodes.Stfld,cap));
        var wire=T(cm,"LobbyWire");var enc=M(wire,"Encode");
        var ready=enc.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldfld&&((FieldReference)i.Operand).Name=="ReadyMask");
        After(enc,ready.Next,C(ready.Previous.Previous),C(ready.Previous),Instruction.Create(OpCodes.Ldfld,cap),C(ready.Next));
        var dec=M(wire,"Decode");ready=Store(dec,"ReadyMask");
        After(dec,ready,C(ready.Previous.Previous.Previous),C(ready.Previous.Previous),C(ready.Previous),Instruction.Create(OpCodes.Stfld,cap));
        var validate=M(wire,"ValidateRoster");var invalid=validate.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="Invalid party roster");
        Before(validate,validate.Body.Instructions[0],
            Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,cap),Instruction.Create(OpCodes.Ldc_I4_2),Instruction.Create(OpCodes.Blt,invalid),
            Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,cap),Instruction.Create(OpCodes.Ldc_I4_6),Instruction.Create(OpCodes.Bgt,invalid),
            Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(packet,"Recipient")),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,cap),Instruction.Create(OpCodes.Bge,invalid),
            Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(packet,"OccupiedMask")),Instruction.Create(OpCodes.Ldc_I4_1),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,cap),Instruction.Create(OpCodes.Shl),Instruction.Create(OpCodes.Ldc_I4_1),Instruction.Create(OpCodes.Sub),Instruction.Create(OpCodes.Not),Instruction.Create(OpCodes.And),Instruction.Create(OpCodes.Brtrue,invalid));
        var trans=AssemblyDefinition.ReadAssembly(Path.Combine(input,"DnoCoop.Transport.dll"),rp);var tm=trans.MainModule;
        var udp=T(tm,"UdpTransport");var configured=new FieldDefinition("ConfiguredMaxPlayers",FieldAttributes.Public|FieldAttributes.Static,tm.TypeSystem.Int32);udp.Fields.Add(configured);
        var snapshot=new FieldDefinition("playerCapacity",FieldAttributes.Private|FieldAttributes.InitOnly,tm.TypeSystem.Int32);udp.Fields.Add(snapshot);
        var cctor=udp.Methods.SingleOrDefault(m=>m.Name==".cctor");
        if(cctor==null){cctor=new MethodDefinition(".cctor",MethodAttributes.Private|MethodAttributes.Static|MethodAttributes.SpecialName|MethodAttributes.RTSpecialName,tm.TypeSystem.Void);udp.Methods.Add(cctor);cctor.Body.GetILProcessor().Emit(OpCodes.Ret);}
        Before(cctor,cctor.Body.Instructions[0],Instruction.Create(OpCodes.Ldc_I4_6),Instruction.Create(OpCodes.Stsfld,configured));
        ctor=M(udp,".ctor");var clampMax=tm.ImportReference(typeof(Math).GetMethod("Max",new[]{typeof(int),typeof(int)}));var clampMin=tm.ImportReference(typeof(Math).GetMethod("Min",new[]{typeof(int),typeof(int)}));
        Before(ctor,ctor.Body.Instructions.Last(),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldc_I4_6),Instruction.Create(OpCodes.Ldc_I4_2),Instruction.Create(OpCodes.Ldsfld,configured),Instruction.Create(OpCodes.Call,clampMax),Instruction.Create(OpCodes.Call,clampMin),Instruction.Create(OpCodes.Stfld,snapshot));
        var udpCapacity=Getter(udp,"PlayerCapacity",snapshot);Limit(M(udp,"AdmitParty"),udpCapacity,null);
        var lobby=T(tm,"LobbyConnection");var transportField=F(lobby,"transport");
        Limit(M(lobby,"get_CanJoin"),udpCapacity,transportField);
        var publish=M(lobby,"PublishRoster");ready=Store(publish,"ReadyMask");
        After(publish,ready,Instruction.Create(OpCodes.Dup),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,transportField),Instruction.Create(OpCodes.Call,udpCapacity),Instruction.Create(OpCodes.Conv_U1),Instruction.Create(OpCodes.Stfld,tm.ImportReference(cap)));
        var lobbyCapacity=new MethodDefinition("get_PlayerCapacity",MethodAttributes.Public|MethodAttributes.HideBySig|MethodAttributes.SpecialName,tm.TypeSystem.Int32);lobby.Methods.Add(lobbyCapacity);
        lobby.Properties.Add(new PropertyDefinition("PlayerCapacity",PropertyAttributes.None,tm.TypeSystem.Int32){GetMethod=lobbyCapacity});
        var il=lobbyCapacity.Body.GetILProcessor();var roster=Instruction.Create(OpCodes.Ldarg_0);var fallback=Instruction.Create(OpCodes.Ldc_I4_6);var getRoster=M(lobby,"get_Roster");
        il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldfld,F(lobby,"host"));il.Emit(OpCodes.Brfalse,roster);
        il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldfld,transportField);il.Emit(OpCodes.Brfalse,roster);
        il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldfld,transportField);il.Emit(OpCodes.Call,udpCapacity);il.Emit(OpCodes.Ret);
        il.Append(roster);il.Emit(OpCodes.Call,getRoster);il.Emit(OpCodes.Brfalse,fallback);
        il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Call,getRoster);il.Emit(OpCodes.Ldfld,tm.ImportReference(cap));il.Emit(OpCodes.Ret);il.Append(fallback);il.Emit(OpCodes.Ret);
        var runtime=AssemblyDefinition.ReadAssembly(Path.Combine(input,"DnoCoop.Runtime.dll"),rp);var rm=runtime.MainModule;var plugin=T(rm,"Plugin");var session=T(rm,"NetworkSession");
        foreach(string name in new[]{"get_AdvertiseLiveJoin","PollLiveJoin"})Limit(M(session,name),rm.ImportReference(udpCapacity),F(session,"transport"));
        var waiting=M(session,"PartyWaitingReceived");ready=Store(waiting,"ReadyMask");
        After(waiting,ready,C(ready.Next),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(session,"transport")),Instruction.Create(OpCodes.Call,rm.ImportReference(udpCapacity)),Instruction.Create(OpCodes.Conv_U1),Instruction.Create(OpCodes.Stfld,rm.ImportReference(cap)));
        var start=M(plugin,"StartLobby");var first=start.Body.Instructions[0];
        var path=M(plugin,"RestoreManualJoinHistory").Body.Instructions.Select(i=>i.Operand).OfType<MethodReference>().Single(m=>m.Name=="get_ConfigPath");
        Before(start,first,Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Brfalse,first),Instruction.Create(OpCodes.Call,path),Instruction.Create(OpCodes.Call,M(T(rm,"ConnectionHistory"),"LoadCapacity")),Instruction.Create(OpCodes.Stsfld,rm.ImportReference(configured)),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldc_I4_1),Instruction.Create(OpCodes.Stfld,F(plugin,"createParty")));
        var ui=M(plugin,"DrawNativeLobby");var bound=ui.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldc_I4 && (int)i.Operand==6 && i.Next.OpCode.FlowControl==FlowControl.Cond_Branch);
        bound.OpCode=OpCodes.Ldarg_0;bound.Operand=null;After(ui,bound,Instruction.Create(OpCodes.Ldfld,F(plugin,"lobby")),Instruction.Create(OpCodes.Call,rm.ImportReference(lobbyCapacity)));
        var range=ui.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.FullName=="System.Linq.Enumerable" && ((MethodReference)i.Operand).Name=="Range" && i.Previous.OpCode==OpCodes.Ldc_I4_4);
        if(range.Previous.OpCode!=OpCodes.Ldc_I4_4)throw new Exception("Unexpected roster count");range.Previous.OpCode=OpCodes.Ldc_I4_6;
        var denominator=ui.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand==" / 4");denominator.Operand=" / ";
        After(ui,denominator,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(plugin,"lobby")),Instruction.Create(OpCodes.Call,rm.ImportReference(lobbyCapacity)),Instruction.Create(OpCodes.Box,rm.TypeSystem.Int32),Instruction.Create(OpCodes.Call,rm.ImportReference(typeof(string).GetMethod("Concat",new[]{typeof(object),typeof(object)}))));
        var redundant=ui.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="创建六人房间");
        var end=ui.Body.Instructions.SkipWhile(i=>i!=redundant).First(i=>i.OpCode==OpCodes.Callvirt && ((MethodReference)i.Operand).Name=="Button").Next;
        for(var i=redundant.Previous;i!=end;i=i.Next){i.OpCode=OpCodes.Nop;i.Operand=null;}
        foreach(var method in plugin.Methods.Where(m=>m.HasBody))foreach(var i in method.Body.Instructions)if(i.OpCode==OpCodes.Ldstr)i.Operand=((string)i.Operand).Replace("六人","多人");
        foreach(var a in new[]{core,trans,runtime}){ExtendBranches(a.MainModule);a.MainModule.Mvid=Guid.NewGuid();a.Write(Path.Combine(output,a.Name.Name+".dll"));Console.WriteLine("CONFIGURED "+a.Name.Name);}
        File.Copy(Path.Combine(input,"DnoCoop.GameAdapter.dll"),Path.Combine(output,"DnoCoop.GameAdapter.dll"),true);
    }
}
