using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;
public static partial class PatchAdapter {
    static TypeDefinition T(ModuleDefinition m,string n){return m.Types.Single(t=>t.Name==n);}
    static MethodDefinition M(TypeDefinition t,string n){return t.Methods.Single(m=>m.Name==n);}
    static FieldDefinition F(TypeDefinition t,string n){return t.Fields.Single(f=>f.Name==n);}
    static void Before(MethodDefinition m,Instruction point,params Instruction[] list){foreach(var i in list)m.Body.GetILProcessor().InsertBefore(point,i);}
    static string Hash(string p){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(File.ReadAllBytes(p))).Replace("-","");}
    static void Finish(AssemblyDefinition a,string path){foreach(var t in a.MainModule.Types.SelectMany(AllTypes))foreach(var m in t.Methods)if(m.HasBody){LongBranches(m);m.Body.MaxStackSize=Math.Max(16,m.Body.MaxStackSize);}a.MainModule.Mvid=Guid.NewGuid();a.Write(path);}
    public static void Main(string[] args){try{Run(args);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static void Run(string[] args){
        var resolver=new DefaultAssemblyResolver();foreach(string d in args.Skip(3))resolver.AddSearchDirectory(d);
        var rp=new ReaderParameters{AssemblyResolver=resolver};var a=AssemblyDefinition.ReadAssembly(args[1],rp);target=a.MainModule;
        if(args[0]=="runtime"){PatchRuntime();Finish(a,Path.Combine(args[3],Path.GetFileName(args[1])));Console.WriteLine("Patched "+a.Name.Name);return;}
        var h=AssemblyDefinition.ReadAssembly(args[2],rp);bool core=args[0]=="core";Merge(T(h.MainModule,core?"SceneSync":"SceneWorld"));
        if(core)PatchCore();else PatchWorld();Finish(a,Path.Combine(args[3],Path.GetFileName(args[1])));Console.WriteLine("Patched "+a.Name.Name);
    }
    static void PatchCore(){
        var sync=types["DnoCoop.Core.SceneSync"];var packet=T(target,"Packet");var kind=F(packet,"Kind");
        var scene=new FieldDefinition("Scene",FieldAttributes.Public,types["DnoCoop.Core.SceneSync/Record"]);packet.Fields.Add(scene);
        T(target,"MessageKind").Fields.Add(new FieldDefinition("SceneObject",FieldAttributes.Public|FieldAttributes.Static|FieldAttributes.Literal|FieldAttributes.HasDefault,T(target,"MessageKind")){Constant=(byte)91});
        var protocol=T(target,"Protocol");var encode=protocol.Methods.Single(m=>m.Name=="Encode"&&m.Parameters.Count==2);var first=encode.Body.Instructions[0];
        Before(encode,first,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,kind),Instruction.Create(OpCodes.Ldc_I4,91),Instruction.Create(OpCodes.Bne_Un,first),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,scene),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Call,M(sync,"Encode")),Instruction.Create(OpCodes.Ret));
        var decode=protocol.Methods.Single(m=>m.Name=="Decode"&&m.Parameters.Count==2);first=decode.Body.Instructions[0];var parsed=new VariableDefinition(types["DnoCoop.Core.SceneSync/Decoded"]);decode.Body.Variables.Add(parsed);decode.Body.InitLocals=true;
        var decoded=types["DnoCoop.Core.SceneSync/Decoded"];
        Before(decode,first,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,M(sync,"IsData")),Instruction.Create(OpCodes.Brfalse,first),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Call,M(sync,"Decode")),Instruction.Create(OpCodes.Stloc,parsed),Instruction.Create(OpCodes.Ldloc,parsed),Instruction.Create(OpCodes.Ldfld,F(decoded,"Header")),Instruction.Create(OpCodes.Dup),Instruction.Create(OpCodes.Ldloc,parsed),Instruction.Create(OpCodes.Ldfld,F(decoded,"Value")),Instruction.Create(OpCodes.Stfld,scene),Instruction.Create(OpCodes.Ret));
        var world=M(T(target,"PacketChannels"),"IsWorldReplication");first=world.Body.Instructions[0];Before(world,first,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldc_I4,91),Instruction.Create(OpCodes.Bne_Un,first),Instruction.Create(OpCodes.Ldc_I4_1),Instruction.Create(OpCodes.Ret));
    }
    static void PatchWorld(){
        var world=T(target,"NetworkWorld");var sceneType=types["DnoCoop.GameAdapter.SceneWorld"];
        // The deliberately small merge utility does not copy field attributes.
        // Preserve the cleanup scope's thread isolation on this one new field.
        var cleanupScope=F(sceneType,"constructionCleanup");
        if(!cleanupScope.CustomAttributes.Any(a=>a.AttributeType.FullName==typeof(ThreadStaticAttribute).FullName))
            cleanupScope.CustomAttributes.Add(new CustomAttribute(target.ImportReference(typeof(ThreadStaticAttribute).GetConstructor(Type.EmptyTypes))));
        var scene=new FieldDefinition("sceneSyncV6",FieldAttributes.Private|FieldAttributes.InitOnly,sceneType);world.Fields.Add(scene);
        var ctor=M(world,".ctor");Before(ctor,ctor.Body.Instructions.Last(),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(world,"ids")),Instruction.Create(OpCodes.Ldarg_2),Instruction.Create(OpCodes.Newobj,M(sceneType,".ctor")),Instruction.Create(OpCodes.Stfld,scene));
        // Initialize once: ApplyCatalog is called per chunk, so use the first call only.
        foreach(string name in new[]{"CreateCatalog","ApplyCatalog"}){
            var m=M(world,name);Before(m,m.Body.Instructions[0],Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,scene),Instruction.Create(name=="CreateCatalog"?OpCodes.Ldarg_1:OpCodes.Ldarg_2),Instruction.Create(name=="CreateCatalog"?OpCodes.Ldc_I4_1:OpCodes.Ldc_I4_0),Instruction.Create(OpCodes.Callvirt,M(sceneType,"Initialize")));
        }
        var baseline=M(world,"CapturePickableBaseline");var result=new VariableDefinition(baseline.ReturnType);baseline.Body.Variables.Add(result);baseline.Body.InitLocals=true;
        foreach(var ret in baseline.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray())Before(baseline,ret,Instruction.Create(OpCodes.Stloc,result),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,scene),Instruction.Create(OpCodes.Ldloc,result),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Callvirt,M(sceneType,"Baseline")));
        var capture=M(world,"CaptureSlice");result=new VariableDefinition(capture.ReturnType);capture.Body.Variables.Add(result);capture.Body.InitLocals=true;
        var credits=new VariableDefinition(target.TypeSystem.Int32);capture.Body.Variables.Add(credits);
        // Reserve 16 world credits for scene traffic; aggregate remains within the existing 128 cap.
        Before(capture,capture.Body.Instructions[0],Instruction.Create(OpCodes.Ldarg_3),Instruction.Create(OpCodes.Stloc,credits),Instruction.Create(OpCodes.Ldarg_3),Instruction.Create(OpCodes.Ldc_I4,16),Instruction.Create(OpCodes.Sub),Instruction.Create(OpCodes.Ldc_I4_0),Instruction.Create(OpCodes.Call,target.ImportReference(typeof(Math).GetMethod("Max",new[]{typeof(int),typeof(int)}))),Instruction.Create(OpCodes.Starg,capture.Parameters[2]));
        var globals=target.ImportReference(capture.Parameters[3].ParameterType.Resolve().Methods.Single(m=>m.Name=="get_CaptureGlobals"));
        foreach(var ret in capture.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray())Before(capture,ret,Instruction.Create(OpCodes.Stloc,result),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,scene),Instruction.Create(OpCodes.Ldloc,result),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Ldarg_2),Instruction.Create(OpCodes.Ldloc,credits),Instruction.Create(OpCodes.Ldarga,capture.Parameters[3]),Instruction.Create(OpCodes.Call,globals),Instruction.Create(OpCodes.Callvirt,M(sceneType,"Capture")));
        var apply=M(world,"Apply");var first=apply.Body.Instructions[0];Before(apply,first,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,scene),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Callvirt,M(sceneType,"Apply")),Instruction.Create(OpCodes.Brfalse,first),Instruction.Create(OpCodes.Ret));
        var finish=M(world,"FinishPickableBaseline");Before(finish,finish.Body.Instructions[0],Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,scene),Instruction.Create(OpCodes.Callvirt,M(sceneType,"FinishBaseline")));
        var render=M(world,"Render");
        var market=render.Body.Instructions.Single(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).FullName=="System.Void DnoCoop.GameAdapter.MarketWorld::Render(System.Single)");
        if(market.Previous.OpCode!=OpCodes.Ldloc_0||render.Body.Variables[0].VariableType.MetadataType!=MetadataType.Single)
            throw new InvalidDataException("Replica presentation clock changed");
        Before(render,market.Next,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,scene),Instruction.Create(OpCodes.Ldloc_0),Instruction.Create(OpCodes.Callvirt,M(sceneType,"RenderFairy")));
        var effects=T(target,"HealingEffects");
        var catalog=M(effects,".ctor");
        var requests=catalog.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldfld&&((FieldReference)i.Operand).Name=="requested");
        if(((FieldReference)requests.Operand).FieldType.FullName!="System.Collections.Generic.Dictionary`2<System.Int32,System.Byte>" ||
            catalog.Parameters[0].ParameterType.FullName!="Unity.Entities.World")
            throw new InvalidDataException("Effect catalog inputs changed");
        Before(catalog,requests.Next,Instruction.Create(OpCodes.Dup),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Ldsfld,F(effects,"Types")),Instruction.Create(OpCodes.Call,M(sceneType,"RegisterFairyEffects")));
        var dispose=M(world,"Dispose");Before(dispose,dispose.Body.Instructions[0],Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,scene),Instruction.Create(OpCodes.Callvirt,M(sceneType,"Dispose")));
        var resource=target.Resources.OfType<EmbeddedResource>().Single(r=>r.Name=="DnoCoop.GameAdapter.engine-systems.txt");string policy=System.Text.Encoding.UTF8.GetString(resource.GetResourceData());policy=policy.TrimEnd()+"\r\nSystems.DrawSystems.AttackRangeDrawSystem\r\n";target.Resources.Remove(resource);target.Resources.Add(new EmbeddedResource(resource.Name,resource.Attributes,System.Text.Encoding.UTF8.GetBytes(policy)));
        PatchGarrison();PatchRanges();PatchConstruction();
    }
    static void PatchConstruction(){
        var adapter=T(target,"ConstructionCommandAdapter");var commit=M(adapter,"Commit");
        if(commit.ReturnType.FullName!="DnoCoop.Core.CommandResult"||commit.Parameters.Count!=1)throw new Exception("Construction commit signature changed");
        var result=new VariableDefinition(commit.ReturnType);commit.Body.Variables.Add(result);commit.Body.InitLocals=true;
        var il=commit.Body.GetILProcessor();
        foreach(var ret in commit.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray()){
            // Mutate the existing return so branches/leaves to it also execute the hook.
            ret.OpCode=OpCodes.Stloc;ret.Operand=result;var point=ret;
            foreach(var i in new[]{Instruction.Create(OpCodes.Ldloc,result),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(adapter,"native")),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(adapter,"audit")),Instruction.Create(OpCodes.Call,M(types["DnoCoop.GameAdapter.SceneWorld"],"CleanupConstruction")),Instruction.Create(OpCodes.Ret)}){il.InsertAfter(point,i);point=i;}
        }
    }
    static void PatchGarrison(){
        var adapter=T(target,"UnitCommandAdapter");var m=M(adapter,"PrepareFormation");
        var call=m.Body.Instructions.First(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).Name=="GetAreaIdByPosition");
        // Reuse the exact Entity loaded for this origin lookup, identified by the nearby Translation access.
        int index=m.Body.Instructions.IndexOf(call);var translation=m.Body.Instructions.Take(index).Last(i=>i.Operand is GenericInstanceMethod&&((GenericInstanceMethod)i.Operand).Name=="GetComponentData"&&((GenericInstanceMethod)i.Operand).GenericArguments[0].Name=="Translation");
        int at=m.Body.Instructions.IndexOf(translation);var load=m.Body.Instructions.Skip(at-4).Take(4).ToArray();
        if(load.Length!=4||load[1].OpCode!=OpCodes.Ldfld||load[3].OpCode!=OpCodes.Ldelem_Any)throw new Exception("Formation origin IL shape changed");
        Before(m,call,Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldfld,F(adapter,"manager")),Clone(load[0]),Clone(load[1]),Clone(load[2]),Clone(load[3]),Instruction.Create(OpCodes.Ldarg_2));
        call.OpCode=OpCodes.Call;call.Operand=M(types["DnoCoop.GameAdapter.SceneWorld"],"FormationArea");
    }
    static Instruction Clone(Instruction i){var n=Instruction.Create(OpCodes.Nop);n.OpCode=i.OpCode;n.Operand=i.Operand;return n;}
    static void PatchRuntime(){
        var boundary=M(T(target,"NetworkSession"),"Boundary");
        var check=boundary.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldc_I4_S&&Convert.ToInt32(i.Operand)==71);
        int at=boundary.Body.Instructions.IndexOf(check);var load=boundary.Body.Instructions[at-2];var field=boundary.Body.Instructions[at-1];var branch=boundary.Body.Instructions[at+1];
        if(field.OpCode!=OpCodes.Ldfld||branch.OpCode!=OpCodes.Beq)throw new Exception("Bootstrap whitelist shape changed");
        var entry=Clone(load);Before(boundary,load,entry,Clone(field),Instruction.Create(OpCodes.Ldc_I4,91),Instruction.Create(OpCodes.Beq,(Instruction)branch.Operand));
        foreach(var i in boundary.Body.Instructions){if(i.Operand==load)i.Operand=entry;var list=i.Operand as Instruction[];if(list!=null)for(int n=0;n<list.Length;n++)if(list[n]==load)list[n]=entry;}
    }
    static void PatchRanges(){
        var scene=types["DnoCoop.GameAdapter.SceneWorld"];
        var ctor=M(T(target,"LocalWorkRadiusPresentation"),".ctor");var create=ctor.Body.Instructions.Single(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).Name=="CreateEntityQuery");
        var old=(MethodReference)create.Operand;if(old.Parameters.Count!=1||old.Parameters[0].ParameterType.FullName!="Unity.Entities.EntityQueryDesc[]")throw new Exception("Radius query shape changed");
        create.OpCode=OpCodes.Call;create.Operand=M(scene,"RangeQuery");
        foreach(var m in new[]{M(T(target,"LocalWorkRadiusPresentation"),"Draw"),M(T(target,"LocalConstructionPreview"),"TryWorkRadius")})foreach(var i in m.Body.Instructions){
            var mr=i.Operand as GenericInstanceMethod;if(mr==null||mr.GenericArguments.Count!=1||mr.GenericArguments[0].Name!="WorkRadius")continue;
            if(mr.Name=="GetComponentData"){i.OpCode=OpCodes.Call;i.Operand=M(scene,"RangeData");}
            else if(mr.Name=="HasComponent"){i.OpCode=OpCodes.Call;i.Operand=M(scene,"HasRange");}
        }
    }
}
