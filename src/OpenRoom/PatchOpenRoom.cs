using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;
public static partial class PatchAdapter {
    static TypeDefinition T(ModuleDefinition m,string n){return m.Types.Single(t=>t.Name==n);}
    static MethodDefinition M(TypeDefinition t,string n){return t.Methods.Single(m=>m.Name==n);}
    static FieldDefinition F(TypeDefinition t,string n){return t.Fields.Single(f=>f.Name==n);}
    static Instruction Copy(Instruction i){var c=Instruction.Create(OpCodes.Nop);c.OpCode=i.OpCode;c.Operand=i.Operand;return c;}
    static void Before(MethodDefinition m,Instruction a,params Instruction[] list){foreach(var i in list)m.Body.GetILProcessor().InsertBefore(a,i);}
    static void After(MethodDefinition m,Instruction a,params Instruction[] list){foreach(var i in list){m.Body.GetILProcessor().InsertAfter(a,i);a=i;}}
    static string Hash(string p){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(p))).Replace("-","");}
    static MethodDefinition H(string n){return M(types["DnoCoop.Runtime.OpenRoomSettings"],n);}
    static void Finish(AssemblyDefinition a,string output){foreach(var t in a.MainModule.Types.SelectMany(AllTypes))foreach(var m in t.Methods)if(m.HasBody){LongBranches(m);m.Body.MaxStackSize=Math.Max(12,m.Body.MaxStackSize);}a.MainModule.Mvid=Guid.NewGuid();a.Write(output);}
    public static void Main(string[] args){try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run(string[] args){
        string input=args[0],output=args[2];Directory.CreateDirectory(output);
        // Input is the preceding stage of the unified build; upstream hashes are locked centrally.
        var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(input);foreach(var d in args.Skip(3))resolver.AddSearchDirectory(d);var rp=new ReaderParameters{AssemblyResolver=resolver};
        var trans=AssemblyDefinition.ReadAssembly(Path.Combine(input,"DnoCoop.Transport.dll"),rp);var tm=trans.MainModule;var udp=T(tm,"UdpTransport");
        var configured=new FieldDefinition("ConfiguredRequireJoinCode",FieldAttributes.Public|FieldAttributes.Static,tm.TypeSystem.Boolean);udp.Fields.Add(configured);
        var require=new FieldDefinition("requireJoinCode",FieldAttributes.Private|FieldAttributes.InitOnly,tm.TypeSystem.Boolean);udp.Fields.Add(require);
        var ctor=M(udp,".ctor");Before(ctor,ctor.Body.Instructions.Last(),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldsfld,configured),Instruction.Create(OpCodes.Stfld,require));
        var keyCall=M(udp,"AdmitParty").Body.Instructions.Single(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).Name=="AcceptIfKey");var key=(MethodReference)keyCall.Operand;
        var request=key.DeclaringType.Resolve();var accept=tm.ImportReference(M(request,"Accept"));var isCode=M(T(tm,"JoinCode"),"IsValid");
        var auth=new MethodDefinition("AcceptRoomRequest",MethodAttributes.Private|MethodAttributes.HideBySig,tm.ImportReference(key.ReturnType));auth.Parameters.Add(new ParameterDefinition("request",ParameterAttributes.None,tm.ImportReference(key.DeclaringType)));udp.Methods.Add(auth);
        var il=auth.Body.GetILProcessor();var protectedRoom=Instruction.Create(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldfld,require);il.Emit(OpCodes.Brtrue,protectedRoom);
        il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldfld,F(udp,"token"));il.Emit(OpCodes.Call,isCode);il.Emit(OpCodes.Brfalse,protectedRoom);
        il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Callvirt,accept);il.Emit(OpCodes.Ret);
        il.Append(protectedRoom);il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldfld,F(udp,"token"));il.Emit(OpCodes.Callvirt,key);il.Emit(OpCodes.Ret);
        foreach(string name in new[]{"OnConnectionRequest","AdmitParty"}){
            var m=M(udp,name);var call=m.Body.Instructions.Single(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).Name=="AcceptIfKey");
            if(call.Previous.OpCode!=OpCodes.Ldfld||((FieldReference)call.Previous.Operand).Name!="token"||call.Previous.Previous.OpCode!=OpCodes.Ldarg_0||call.Previous.Previous.Previous.OpCode!=OpCodes.Ldarg_1)throw new Exception("Unexpected request stack");
            call.Previous.Previous.Previous.OpCode=OpCodes.Ldarg_0;call.Previous.Previous.OpCode=OpCodes.Ldarg_1;call.Previous.OpCode=OpCodes.Nop;call.Previous.Operand=null;call.OpCode=OpCodes.Call;call.Operand=auth;
        }
        var valid=new MethodDefinition("ValidRoomCodeOrEmptyClient",MethodAttributes.Private|MethodAttributes.Static,tm.TypeSystem.Boolean);udp.Methods.Add(valid);valid.Parameters.Add(new ParameterDefinition("code",ParameterAttributes.None,tm.TypeSystem.String));valid.Parameters.Add(new ParameterDefinition("host",ParameterAttributes.None,tm.TypeSystem.Boolean));
        il=valid.Body.GetILProcessor();var checkCode=Instruction.Create(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Brtrue,checkCode);il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldstr,"");il.Emit(OpCodes.Call,tm.ImportReference(typeof(string).GetMethod("op_Equality",new[]{typeof(string),typeof(string)})));il.Emit(OpCodes.Brfalse,checkCode);il.Emit(OpCodes.Ldc_I4_1);il.Emit(OpCodes.Ret);il.Append(checkCode);il.Emit(OpCodes.Call,isCode);il.Emit(OpCodes.Ret);
        var start=M(udp,"Start");var validation=start.Body.Instructions.Single(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).Name=="IsValid");Before(start,validation,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(udp,"host")));validation.Operand=valid;
        Finish(trans,Path.Combine(output,"DnoCoop.Transport.dll"));

        var runtime=AssemblyDefinition.ReadAssembly(Path.Combine(input,"DnoCoop.Runtime.dll"),rp);target=runtime.MainModule;var rm=target;
        var helper=AssemblyDefinition.ReadAssembly(args[1],rp);Merge(T(helper.MainModule,"OpenRoomSettings"));var plugin=T(rm,"Plugin");
        var hostPort=new FieldDefinition("hostListenPort",FieldAttributes.Private,rm.TypeSystem.String);plugin.Fields.Add(hostPort);
        var path=M(plugin,"RestoreManualJoinHistory").Body.Instructions.Select(i=>i.Operand).OfType<MethodReference>().Single(m=>m.Name=="get_ConfigPath");
        var awake=M(plugin,"Awake");Before(awake,awake.Body.Instructions[0],Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,path),Instruction.Create(OpCodes.Call,H("LoadHostPort")),Instruction.Create(OpCodes.Stfld,hostPort));
        var setter=new MethodDefinition("SetHostListenPort",MethodAttributes.Private|MethodAttributes.HideBySig,rm.TypeSystem.Void);plugin.Methods.Add(setter);setter.Parameters.Add(new ParameterDefinition("value",ParameterAttributes.None,rm.TypeSystem.String));il=setter.Body.GetILProcessor();il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Stfld,hostPort);il.Emit(OpCodes.Ret);
        var save=new MethodDefinition("SaveHostListenPort",MethodAttributes.Private|MethodAttributes.HideBySig,rm.TypeSystem.Void);plugin.Methods.Add(save);il=save.Body.GetILProcessor();il.Emit(OpCodes.Call,path);il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldfld,hostPort);il.Emit(OpCodes.Call,H("SaveHostPort"));il.Emit(OpCodes.Ret);
        var create=M(plugin,"CreateRoom");var literal=create.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr&&(string)i.Operand=="27180");literal.OpCode=OpCodes.Ldarg_0;literal.Operand=null;After(create,literal,Instruction.Create(OpCodes.Ldfld,hostPort),Instruction.Create(OpCodes.Call,H("Port")));
        Before(create,create.Body.Instructions.Last(),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,save));
        var lobbyStart=M(plugin,"StartLobby");var original=lobbyStart.Body.Instructions[0];Before(lobbyStart,original,Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Brfalse,original),Instruction.Create(OpCodes.Call,path),Instruction.Create(OpCodes.Call,H("RequireJoinCode")),Instruction.Create(OpCodes.Stsfld,rm.ImportReference(configured)));
        var tunnel=M(plugin,"StartInternetTunnel");var write=tunnel.Body.Instructions.Single(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).DeclaringType.FullName=="System.IO.File"&&((MethodReference)i.Operand).Name=="WriteAllText");
        Before(tunnel,write,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(plugin,"lobbyPort")),Instruction.Create(OpCodes.Call,H("RewriteTunnel")));
        var ui=M(plugin,"DrawNativeLobby");var manual=ui.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr&&(string)i.Operand=="房主 IPv4 地址");var inputCall=ui.Body.Instructions.SkipWhile(i=>i!=manual).First(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).Name=="Input");
        var changedCtor=ui.Body.Instructions.SkipWhile(i=>i!=manual).TakeWhile(i=>i!=inputCall).First(i=>i.OpCode==OpCodes.Newobj).Operand as MethodReference;var actionCtor=rm.ImportReference(typeof(Action).GetConstructor(new[]{typeof(object),typeof(IntPtr)}));
        var header=ui.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr&&(string)i.Operand=="创建合作房间");var afterHeader=ui.Body.Instructions.SkipWhile(i=>i!=header).First(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).Name=="Label");
        After(ui,afterHeader,Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Ldstr,"监听 UDP 端口（1–65535）"),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,hostPort),Instruction.Create(OpCodes.Ldc_I4_5),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldftn,setter),Instruction.Create(OpCodes.Newobj,changedCtor),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldftn,save),Instruction.Create(OpCodes.Newobj,actionCtor),Instruction.Create(OpCodes.Callvirt,(MethodReference)inputCall.Operand));
        var details=new MethodDefinition("DrawHostConnectionDetails",MethodAttributes.Private|MethodAttributes.HideBySig,rm.TypeSystem.Void);plugin.Methods.Add(details);details.Parameters.Add(new ParameterDefinition("page",ParameterAttributes.None,ui.Parameters[0].ParameterType));il=details.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldfld,F(plugin,"lobbyBind"));il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldfld,F(plugin,"lobbyPort"));il.Emit(OpCodes.Ldsfld,rm.ImportReference(configured));
        il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldfld,F(plugin,"internetDirectory"));il.Emit(OpCodes.Dup);var directoryPort=Instruction.Create(OpCodes.Callvirt,M(T(rm,"InternetDirectory"),"get_Port"));var draw=Instruction.Create(OpCodes.Call,H("DrawRoomDetails"));il.Emit(OpCodes.Brtrue,directoryPort);il.Emit(OpCodes.Pop);il.Emit(OpCodes.Ldc_I4_0);il.Emit(OpCodes.Br,draw);il.Append(directoryPort);il.Append(draw);il.Emit(OpCodes.Ret);
        var codeLabel=ui.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr&&(string)i.Operand=="房间码：");codeLabel.Operand="房间标识 / 可选加入码：";var labelCall=ui.Body.Instructions.SkipWhile(i=>i!=codeLabel).First(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).Name=="Label");After(ui,labelCall,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Call,details));
        foreach(var i in ui.Body.Instructions.SkipWhile(i=>i!=manual))if(i.OpCode==OpCodes.Ldstr&&(string)i.Operand=="6 位加入码"){i.Operand="加入码（可留空，仅房主启用校验时填写）";break;}
        foreach(var i in M(plugin,"DrawLobby").Body.Instructions)if(i.OpCode==OpCodes.Ldstr&&(string)i.Operand=="6 位加入码（向房主获取）")i.Operand="加入码（免码房间可留空）";
        foreach(var r in rm.AssemblyReferences.Where(r=>r.Name==helper.Name.Name||r.Name==rm.Assembly.Name.Name).ToArray())rm.AssemblyReferences.Remove(r);
        Finish(runtime,Path.Combine(output,"DnoCoop.Runtime.dll"));
        foreach(string n in new[]{"Core","GameAdapter"})File.Copy(Path.Combine(input,"DnoCoop."+n+".dll"),Path.Combine(output,"DnoCoop."+n+".dll"),true);
        Console.WriteLine("V5 built: optional room-code checks, separate host port, actual endpoint display and FRP localPort.");
    }
}
