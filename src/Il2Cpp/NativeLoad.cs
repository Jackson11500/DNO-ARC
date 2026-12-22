using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static unsafe partial class Native
    {
        // The three one-argument ECS overloads are selected by ExactMethod.
        // Never substitute a raw component write or a guessed struct layout.
        internal static P LoadInvoke(P method, P self, P argument)
        {
            P error;
            P value = il2cpp_runtime_invoke(method, self, &argument, out error);
            if (error != P.Zero) throw new InvalidOperationException("Native ECS load operation failed");
            return value;
        }

        internal static P LoadArray(string type, params P[] items)
        {
            using (var array = PinnedArray(type, items)) return array.Value;
        }

        internal static Ref PinnedArray(string type, P[] items)
        {
            var array = new Ref(Need(il2cpp_array_new(Class(type), (UIntPtr)(uint)items.Length), type + "[]"));
            try
            {
                for (int i = 0; i < items.Length; ++i) Call(array.Value, "SetValueImpl", items[i], (P)(&i));
                return array;
            }
            catch { array.Dispose(); throw; }
        }
    }

    // BootstrapWorkflow.BeginLoad for a freshly verified endless replica.
    // This submits the native request only. The loader runs on later frames.
    // The caller owns the frozen session, guest simulation guards and payload
    // validation throughout; a successful Begin is never a ready signal.
    internal static class NativeLoad
    {
        const string Menu = "UI.MainMenuScripts.MainMenu";
        const string Open = "UI.MainMenuScripts.MissionOpenState";
        const string Options = "Options.Options";
        const string Raw = "Components.RawComponents.";
        const string Load = Raw + "LoadData";
        const string Wrapper = Load + "ManagedWrapper";
        const string Scene = Raw + "LoadSceneData";
        const string Mode = "UnityEngine.SceneManagement.LoadSceneMode";
        const string SceneManager = "UnityEngine.SceneManagement.SceneManager";
        const string SceneValue = "UnityEngine.SceneManagement.Scene";
        const string Manager = "Unity.Entities.EntityManager";
        const string Entity = "Unity.Entities.Entity";
        const string Component = "Unity.Entities.ComponentType";
        const string World = "Unity.Entities.World";
        const string Loader = "Systems.GameWorldLoaderSystem";
        const string Save = "Utility.SaveContainer";
        const string Growth = "ScriptableObjectDefinitions.ConfigOverrides.EndlessOverrideSaveData";
        const string Common = "ScriptableObjectDefinitions.CommonConfigurationDefinition";
        const string Difficulty = "ScriptableObjectDefinitions.DifficultyConfiguration";
        static bool starting;
        static N.Ref owned, origin, payloadRequest, sceneRequest, submittedSave;
        static N.SingletonReader sceneReader;
        static RequestReader submittedRequests;
        static N.Ref waitingScene;
        // A thrown Begin is not proof of a submitted world. Before any
        // mutation, or after complete rollback, there is nothing to unload.
        // Keep partial requests and all live loader references isolated.
        internal static bool PendingSubmission
        {
            get { return starting || owned!=null || origin!=null || submittedSave!=null ||
                payloadRequest!=null || sceneRequest!=null || waitingScene!=null; }
        }

        static bool progressing;
        static ulong originSequence;

        static void Require(bool condition, string reason)
        {
            if (!condition) throw new InvalidDataException("Native replica load: " + reason);
        }

        static unsafe P At(P array, int index)
        {
            return N.Call(array, "GetValueImpl", (P)(&index));
        }

        static int Count(P array, int limit)
        {
            int length = N.Int(N.Call(array, "get_Length"));
            Require(length >= 0 && length <= limit, "array count");
            return length;
        }

        static void Field(string type, string name, string expected)
        {
            Require(N.FieldShape(type, name) == expected, type + "." + name);
        }

        // Resolve the public generic Entity overload in the game's runtime.
        // SystemHandle has the same arity. Require a single exact definition,
        // then check the closed parameters before any structural change.
        static P Setter(P methods)
        {
            P found = P.Zero;
            int length = Count(methods, 4096);
            for (int i = 0; i < length; ++i)
            {
                P method = At(methods, i);
                if (N.Text(N.Call(method, "get_Name")) != "SetComponentData" ||
                    !N.Bool(N.Call(method, "get_IsGenericMethodDefinition")) ||
                    N.Bool(N.Call(method, "get_IsStatic")) || N.Call(method, "get_ReturnType") != N.TypeOf("System.Void"))
                    continue;
                P args = N.Call(method, "GetGenericArguments"), parameters = N.Call(method, "GetParameters");
                if (Count(args, 16) != 1 || Count(parameters, 16) != 2 ||
                    N.Call(At(parameters, 0), "get_ParameterType") != N.TypeOf(Entity) ||
                    N.Call(At(parameters, 1), "get_ParameterType") != At(args, 0)) continue;
                Require(found == P.Zero, "ambiguous SetComponentData");
                found = method;
            }
            return N.Need(found, "SetComponentData<T>(Entity, T)");
        }

        static P Close(P method, string type)
        {
            P arg = N.TypeOf(type);
            P closed = N.Call(method, "MakeGenericMethod", N.LoadArray("System.Type", arg));
            P parameters = N.Call(closed, "GetParameters");
            Require(!N.Bool(N.Call(closed, "get_ContainsGenericParameters")) && Count(parameters, 2) == 2 &&
                N.Call(At(parameters, 0), "get_ParameterType") == N.TypeOf(Entity) &&
                N.Call(At(parameters, 1), "get_ParameterType") == arg, "unavailable setter for " + type);
            return closed;
        }

        const string Transform="Unity.Transforms.LocalTransform",Bar="Components.BarFillPercent";

        // Share the exact Entity overload resolver with the scene loader,
        // without acquiring any loading state or creating a new entity.
        internal static N.Ref TransformSetter(){return DisplaySetter(Transform);}
        const string Health="Components.Health";
        internal static N.Ref HealthSetter(){return DisplaySetter(Health);}
        internal static void WriteHealth(N.Ref setter,P manager,P entity,P value,Action fence)
        {
            WriteDisplay(setter,manager,entity,value,Health,fence);
        }

        const string Facing=Raw+"Orientation";
        internal static N.Ref OrientationSetter(){return DisplaySetter(Facing);}
        internal static void WriteOrientation(N.Ref setter,P manager,P entity,P component,Action fence)
        {
            WriteDisplay(setter,manager,entity,component,Facing,fence);
        }

        internal static N.Ref BarSetter(){return DisplaySetter(Bar);}
        const string UnitFog=Raw+"HideUnitInFog";
        internal static N.Ref UnitFogSetter(){return DisplaySetter(UnitFog);}
        internal static void WriteUnitFog(N.Ref setter,P manager,P entity,P fog,Action fence)
        {
            WriteDisplay(setter,manager,entity,fog,UnitFog,fence);
        }
        const string Clock="Components.SingletonComponents.CurrentSessionTimeSingleton";
        internal static N.Ref TimeSetter(){return DisplaySetter(Clock);}

        internal static void WriteTime(N.Ref setter,P manager,P entity,P clock,Action fence)
        {
            WriteDisplay(setter,manager,entity,clock,Clock,fence);
        }

        static N.Ref DisplaySetter(string type)
        {
            N.ValueClass(N.Class(type));
            using(var methods=new N.Ref(N.Call(N.TypeOf(Manager),"GetMethods")))
            using(var setter=new N.Ref(Setter(methods.Value)))
                return new N.Ref(Close(setter.Value,type));
        }

        internal static void WriteTransform(N.Ref setter,P manager,P entity,P transform,Action fence)
        {
            WriteDisplay(setter,manager,entity,transform,Transform,fence);
        }

        internal static void WriteBar(N.Ref setter,P manager,P entity,P fill,Action fence)
        {
            WriteDisplay(setter,manager,entity,fill,Bar,fence);
        }

        static void WriteDisplay(N.Ref setter,P manager,P entity,P value,string type,Action fence)
        {
            N.ExactObject(manager,N.Class(Manager));
            N.ExactObject(entity,N.Class(Entity));
            N.ExactObject(value,N.Class(type));
            using(var args=N.PinnedArray("System.Object",new[]{entity,value}))
            {
                fence();
                N.Call(setter.Value,"Invoke",manager,args.Value);
                fence();
            }
        }

        // Entity existence and singleton counts alone cannot prove which
        // scene or save the game is about to consume. Read both components
        // back on the exact submitted entities before allowing dispatch.
        sealed class RequestReader
        {
            const string Debug=Manager+"/EntityManagerDebug";
            readonly P has,read;
            internal RequestReader()
            {
                P manager=N.Class(Manager);
                N.ExactMethod(manager,"get_Debug",false,Debug);
                N.ExactMethod(manager,"get_Version",false,"System.Int32");
                has=N.ExactMethod(manager,"HasComponent",false,"System.Boolean",Entity,Component);
                read=N.ExactMethod(N.Class(Debug),"GetComponentBoxed",false,"System.Object",Entity,Component);
            }

            internal void Verify(P manager,P entity,string type,P wrapper)
            {
                Require(type==Load || type==Scene,"unknown request");
                int version=N.Int(N.ValueCall(manager,"get_Version"));
                using(var component=new N.Ref(N.ExactObject(N.ReadOnlyComponent(type),N.Class(Component))))
                using(var debug=new N.Ref(N.ExactObject(N.ValueCall(manager,"get_Debug"),N.Class(Debug))))
                {
                    Require(N.Bool(N.ComponentCall(has,manager,entity,component.Value)),"request detached");
                    using(var value=new N.Ref(N.ExactObject(N.ComponentCall(read,debug.Value,entity,component.Value),N.Class(type))))
                    {
                        if(type==Load)
                        {
                            using(var data=new N.Ref(N.Field(value.Value,"Data")))
                                Require(wrapper!=P.Zero && N.ValueCall(data.Value,"get_Value")==wrapper,"foreign load request");
                        }
                        else
                        {
                            int index=N.Int(N.StaticField("Utility.Constants","GameWorldLoaderSceneIndex"));
                            Require(index>0 && N.Int(N.Field(value.Value,"sceneIndex"))==index &&
                                N.Int(N.Field(value.Value,"sceneLoadMode"))==N.Int(N.StaticField(Mode,"Single")),
                                "foreign scene request");
                        }
                    }
                }
                Require(version==N.Int(N.ValueCall(manager,"get_Version")),"request changed during readback");
            }
        }

        sealed class Contract : IDisposable
        {
            internal readonly N.SingletonReader Reader = new N.SingletonReader();
            internal readonly RequestReader Requests = new RequestReader();
            readonly P readWrite, create, destroy;
            readonly List<N.Ref> pins = new List<N.Ref>();
            readonly P loadSetter, sceneSetter;

            internal P Keep(P value)
            {
                pins.Add(new N.Ref(value));
                return value;
            }

            public void Dispose()
            {
                foreach (N.Ref item in pins) item.Dispose();
                pins.Clear();
            }

            internal Contract()
            {
                Field(Menu, "entityManager", Manager);
                Field(Load, "Data", "Unity.Entities.UnityObjectRef`1<" + Wrapper + ">");
                Field(Wrapper, "LoadedData", Save);
                Field(Loader, "_loadData", Wrapper);
                Field(Scene, "sceneIndex", "System.Int32");
                Field(Scene, "sceneLoadMode", Mode);
                Field("Utility.Constants", "GameWorldLoaderSceneIndex", "System.Int32");
                P unityScene=N.Class(SceneValue);
                N.ValueClass(unityScene);
                N.ExactMethod(N.Class(SceneManager),"GetSceneByBuildIndex",true,SceneValue,"System.Int32");
                N.ExactMethod(N.Class(SceneManager),"GetActiveScene",true,SceneValue);
                N.ExactMethod(unityScene,"IsValid",false,"System.Boolean");
                N.ExactMethod(unityScene,"get_isLoaded",false,"System.Boolean");
                N.ExactMethod(unityScene,"Equals",false,"System.Boolean","System.Object");
                Field(Options, "currentMissionOpenState", Open);
                Field(Common, "currentSavesVersion", "System.Int32");
                Field(Save, "serializedMissionConfig", "System.String");
                Field(Save, "sandboxOverrideSaveData",
                    "System.Nullable`1<ScriptableObjectDefinitions.ConfigOverrides.SandboxOverrideSaveData>");
                Field(Save, "endlessOverrideSaveData", "System.Nullable`1<" + Growth + ">");
                Field(Growth, "waveUnitsHealthIncrease", "System.Boolean");
                foreach (var member in new[] { "missionIndex", "difficultyIndex", "saveVersion", "mapSeed" })
                    Field(Save, member, "System.Int32");
                Field(Save, "fogMapStatic", "System.Int32[]");
                Field(Save, "activePerks", "System.Int32[]");
                foreach (var type in new[] { Load, Scene, Manager, Entity, Component }) N.ValueClass(N.Class(type));
                Require(N.Bool(N.Call(N.TypeOf(Wrapper), "IsSubclassOf", N.TypeOf("UnityEngine.ScriptableObject"))),
                    "invalid wrapper");
                P manager = N.Class(Manager);
                N.ExactMethod(manager, "get_World", false, World);
                N.ExactMethod(manager, "CompleteAllJobs", false, "System.Void");
                N.ExactMethod(manager, "Exists", false, "System.Boolean", Entity);
                N.ExactMethod(N.Class(World), "get_DefaultGameObjectInjectionWorld", true, World);
                N.ExactMethod(N.Class(World), "get_IsCreated", false, "System.Boolean");
                N.ExactMethod(N.Class(World), "get_SequenceNumber", false, "System.UInt64");
                N.ExactMethod(N.Class(Difficulty), "get_GlobalFieldSizeSqr", false, "System.Int32");
                readWrite = N.ExactMethod(N.Class(Component), "ReadWrite", true, Component, "System.Type");
                create = N.ExactMethod(manager, "CreateEntity", false, Entity, Component + "[]");
                destroy = N.ExactMethod(manager, "DestroyEntity", false, "System.Void", Entity);
                try
                {
                    P methods = Keep(N.Call(N.TypeOf(Manager), "GetMethods"));
                    P setter = Keep(Setter(methods));
                    loadSetter = Keep(Close(setter, Load));
                    sceneSetter = Keep(Close(setter, Scene));
                }
                catch { Dispose(); throw; }
            }

            internal void Submit(P manager, string type, P data, ref P entity, Action guard)
            {
                P component = N.ExactObject(N.LoadInvoke(readWrite, P.Zero, N.TypeOf(type)), N.Class(Component));
                P array = N.LoadArray(Component, component);
                guard();
                entity = N.LoadInvoke(create, N.Unbox(manager), array);
                Keep(N.ExactObject(entity, N.Class(Entity)));
                P args = N.LoadArray("System.Object", entity, N.ExactObject(data, N.Class(type)));
                guard();
                N.Call(type == Load ? loadSetter : sceneSetter, "Invoke", manager, args);
                guard();
                Require(N.Bool(N.ValueCall(manager, "Exists", N.Unbox(entity))) &&
                    Reader.Count(manager, type) == 1, "missing or duplicate " + type);
                Requests.Verify(manager,entity,type,owned.Value);
            }

            internal void Undo(P manager, P entity, Func<bool> sameWorld)
            {
                if (entity == P.Zero) return;
                Require(sameWorld(), "rollback world changed");
                if (!N.Bool(N.ValueCall(manager, "Exists", N.Unbox(entity)))) return;
                Require(sameWorld(), "rollback manager changed");
                N.LoadInvoke(destroy, N.Unbox(manager), N.Unbox(entity));
                Require(sameWorld() && !N.Bool(N.ValueCall(manager, "Exists", N.Unbox(entity))),
                    "incomplete load rollback");
            }
        }

        internal static void VerifyContract(){using(new Contract()) { }}

        internal static void Inspect(Action<string> log)
        {
            try
            {
                VerifyContract();
                log("Native replica load signatures matched. No entities created.");
            }
            catch (Exception ex) { log("Native replica load unavailable: " + ex.Message); }
        }

        static void ValidateSave(P menu, P save, LobbySelection selection)
        {
            N.ExactObject(save, N.Class(Save));
            P common = N.Field(N.Field(menu, "defaultSettings"), "\u0441ommonConfiguration");
            int version = N.Int(N.Field(common, "currentSavesVersion"));
            Require(version > 0 && N.Int(N.Field(save, "saveVersion")) == version &&
                N.Int(N.Field(save, "missionIndex")) == selection.Map &&
                N.Int(N.Field(save, "difficultyIndex")) == selection.Difficulty, "version or target mismatch");
            Require(string.IsNullOrEmpty(N.Text(N.Field(save, "serializedMissionConfig"))) &&
                N.Field(save, "sandboxOverrideSaveData") == P.Zero, "external map configuration");
            P missions = N.Field(common, "endlessMissions"), config = P.Zero;
            int count = Count(missions, 4096);
            for (int i = 0; i < count; ++i)
            {
                P item = At(missions, i);
                if (item == P.Zero || N.Int(N.Field(item, "missionId")) != selection.Map) continue;
                P choices = N.Field(item, "difficulties");
                Require(config == P.Zero && selection.Difficulty < Count(choices, 256), "missing or duplicate preset");
                config = N.ExactObject(At(choices, selection.Difficulty), N.Class(Difficulty));
            }
            Require(N.Alive(config), "preset unavailable");
            int cells = N.Int(N.Call(config, "get_GlobalFieldSizeSqr"));
            Require(cells > 0 && Count(N.Field(save, "fogMapStatic"), cells) == cells, "visibility grid mismatch");
            // Do not clear a shared generator's seed as the old Mono adapter did.
            int seed = N.Int(N.Field(save, "mapSeed"));
            int preset = N.Int(N.Field(N.Field(N.Field(config, "mapGenerator"), "data"), "seedOverride"));
            Require(preset == 0 || preset == seed, "conflicting local seed");
            P perks = N.Field(save, "activePerks"), rules = N.Field(save, "endlessOverrideSaveData");
            int[] active = new int[perks == P.Zero ? 0 : Count(perks, GameStartOptions.MaxPerks)];
            for (int i = 0; i < active.Length; ++i) active[i] = N.Int(At(perks, i));
            bool? growth = rules == P.Zero ? (bool?)null :
                N.Bool(N.Field(N.ExactObject(rules, N.Class(Growth)), "waveUnitsHealthIncrease"));
            selection.Options.ValidateObserved(seed, active, growth);
        }

        // Unity can assign zero to the first world. Only compare the raw
        // number alongside a strong reference to that exact live instance.
        // EntityManager is boxed by value, so compare the worlds it owns.
        static bool SameWorld(P menu, P manager, P world, ulong sequence)
        {
            return InMenu(menu) && world != P.Zero && N.Static(World, "get_DefaultGameObjectInjectionWorld") == world &&
                N.Bool(N.Call(world, "get_IsCreated")) && N.ReadUInt64(N.Call(world, "get_SequenceNumber")) == sequence &&
                N.ValueCall(manager, "get_World") == world &&
                N.ValueCall(N.Field(menu, "entityManager"), "get_World") == world;
        }

        internal static bool CanSubmit(P menu,P world,ulong sequence)
        {
            if(menu==P.Zero || !InMenu(menu))return false;
            using(var manager=new N.Ref(N.ExactObject(N.Field(menu,"entityManager"),N.Class(Manager))))
                return SameWorld(menu,manager.Value,world,sequence);
        }

        internal static P CurrentMenu()
        {
            if(!N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")))return P.Zero;
            P menu=N.Static(Menu,"get_Instance");
            return menu!=P.Zero && InMenu(menu)?menu:P.Zero;
        }

        // A menu can be visible while a transition still owns the ECS world.
        // A read-only check must never destroy the guest payload or settings.
        static bool StableMenu(P menu,P world,ulong sequence)
        {
            if(!CanSubmit(menu,world,sequence))return false;
            using(var manager=new N.Ref(N.ExactObject(N.Field(menu,"entityManager"),N.Class(Manager))))
            using(var options=new N.Ref(N.StaticField(Options,"Instance")))
            {
                P m=manager.Value;
                int idle=N.Int(N.StaticField(Open,"Menu"));
                if(!SameWorld(menu,m,world,sequence) ||
                    N.Int(N.Field(options.Value,"currentMissionOpenState"))!=idle)return false;
                int version=N.Int(N.ValueCall(m,"get_Version"));
                return Vacant(new N.SingletonReader(),m) && (owned==null || !LoaderUsesWrapper(world)) &&
                    SameWorld(menu,m,world,sequence) && N.Int(N.ValueCall(m,"get_Version"))==version &&
                    N.StaticField(Options,"Instance")==options.Value &&
                    N.Int(N.Field(options.Value,"currentMissionOpenState"))==idle;
            }
        }

        // The menu can return before a cancelled asynchronous scene has
        // retired. Its ECS request is already gone. Observe the original
        // boxed Scene, never a fresh lookup that could refer to a new map.
        static bool WaitingSceneRetired()
        {
            return waitingScene==null || !N.Bool(N.ValueCall(waitingScene.Value,"IsValid"));
        }

        internal static bool ReturnedMenu(P prior,ulong sequence)
        {
            if(starting || prior==P.Zero || (origin!=null &&
                (origin.Value!=prior || originSequence!=sequence)))return false;
            P menu=CurrentMenu();
            if(menu==P.Zero)return false;
            P world=N.Static(World,"get_DefaultGameObjectInjectionWorld");
            if(world==P.Zero || !N.Bool(N.Call(world,"get_IsCreated")))return false;
            ulong actual=N.ReadUInt64(N.Call(world,"get_SequenceNumber"));
            if(world==prior ? actual!=sequence : N.Bool(N.Call(prior,"get_IsCreated")))return false;
            return StableMenu(menu,world,actual) && WaitingSceneRetired() && !starting &&
                (world==prior || !N.Bool(N.Call(prior,"get_IsCreated")));
        }

        // A cancelled handshake has no scene to unload. An unchanged menu
        // alone is insufficient while another scene or game is transitioning.
        internal static bool IdleMenu(P menu,P world,ulong sequence)
        {
            return !PendingSubmission && !NativeStart.PendingStart && StableMenu(menu,world,sequence) &&
                !PendingSubmission && !NativeStart.PendingStart;
        }

        static bool InMenu(P menu)
        {
            return N.Bool(N.Static("UnityEngine.Object", "CurrentThreadIsMainThread")) &&
                N.Alive(menu) && N.Static(Menu, "get_Instance") == menu &&
                !N.Bool(N.Field(menu, "inGame")) && !N.Bool(N.Field(menu, "inMapEditor"));
        }

        static bool Vacant(N.SingletonReader reader, P manager)
        {
            foreach (string type in new[] { Load, Scene, Raw + "LoadSceneInProgress", Raw + "UnloadSceneData",
                Raw + "UnloadSceneInProgress", "Components.SingletonComponents.BeginGameWorldUnloadingSingleton",
                "Components.SingletonComponents.GameRunningSingleton" })
                if (reader.Count(manager, type) != 0) return false;
            return true;
        }

        static void ReleaseRequests()
        {
            if(waitingScene!=null){waitingScene.Dispose();waitingScene=null;}
            if(payloadRequest!=null){payloadRequest.Dispose();payloadRequest=null;}
            if(sceneRequest!=null){sceneRequest.Dispose();sceneRequest=null;}
            sceneReader=null;
            submittedRequests=null;
            progressing=false;
        }

        static bool SamePayload()
        {
            return owned!=null && submittedSave!=null && N.Alive(owned.Value) &&
                N.Field(owned.Value,"LoadedData")==submittedSave.Value;
        }

        // Require the loader to be consuming this exact save, even if the
        // request entity has already been retired by the time it calls us.
        internal static bool ReadingSubmission(P world,ulong sequence,P loader)
        {
            return !starting && origin!=null && world!=P.Zero && origin.Value==world &&
                originSequence==sequence && sceneReader==null && sceneRequest==null && payloadRequest==null &&
                loader!=P.Zero && N.Static(World,"get_DefaultGameObjectInjectionWorld")==world &&
                N.Bool(N.Call(world,"get_IsCreated")) && N.ReadUInt64(N.Call(world,"get_SequenceNumber"))==sequence &&
                N.Call(world,"GetExistingSystemManaged",N.TypeOf(Loader))==loader &&
                SamePayload() && N.Field(loader,"_loadData")==owned.Value;
        }

        // A missing request is not proof that Unity switched scenes. Scene
        // handles are opaque on this build. Compare boxed Scene values using
        // Unity's equality implementation, never a layout or a name string.
        static unsafe bool LoaderSceneReady()
        {
            int index=N.Int(N.StaticField("Utility.Constants","GameWorldLoaderSceneIndex"));
            Require(index>0,"missing loader scene");
            P type=N.Class(SceneValue);
            using(var target=new N.Ref(N.ExactObject(N.Static(SceneManager,"GetSceneByBuildIndex",(P)(&index)),type)))
            {
                Require(N.Bool(N.ValueCall(target.Value,"IsValid")),"game loader scene not active");
                if(waitingScene!=null)
                    Require(N.Bool(N.ValueCall(target.Value,"Equals",waitingScene.Value)),"game loader scene replaced");
                if(!N.Bool(N.ValueCall(target.Value,"get_isLoaded")))
                {
                    // Unity knows this exact scene, but has not completed its
                    // asynchronous load. No ECS scene request remains to run.
                    if(waitingScene==null)waitingScene=new N.Ref(target.Value);
                    return false;
                }
                using(var active=new N.Ref(N.ExactObject(N.Static(SceneManager,"GetActiveScene"),type)))
                    Require(N.Bool(N.ValueCall(active.Value,"IsValid")) && N.Bool(N.ValueCall(active.Value,"get_isLoaded")) &&
                        N.Bool(N.ValueCall(target.Value,"Equals",active.Value)),"game loader scene not active");
                return true;
            }
        }

        // true: run the scene system. null: wait for Unity without dispatch.
        // false: only the verified loader can proceed. Preserve all submitted
        // references through the wait, even if the menu has disappeared.
        internal static bool? ScenePending(P world,ulong sequence,bool dispatched,Action<P> verifyMap)
        {
            Require(!starting && owned!=null && origin!=null && world!=P.Zero && origin.Value==world &&
                originSequence==sequence && payloadRequest!=null && sceneRequest!=null && sceneReader!=null &&
                N.Static(World,"get_DefaultGameObjectInjectionWorld")==world && N.Bool(N.Call(world,"get_IsCreated")) &&
                N.ReadUInt64(N.Call(world,"get_SequenceNumber"))==sequence && SamePayload(),"lost scene submission");
            using(var manager=new N.Ref(N.ExactObject(N.Call(world,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value;
                int revision=N.Int(N.ValueCall(m,"get_Version"));
                Require(N.ValueCall(m,"get_World")==world &&
                    N.Bool(N.ValueCall(m,"Exists",N.Unbox(payloadRequest.Value))) &&
                    sceneReader.Count(m,Load)==1 && sceneReader.Count(m,Raw+"UnloadSceneData")==0 &&
                    sceneReader.Count(m,Raw+"UnloadSceneInProgress")==0 &&
                    sceneReader.Count(m,"Components.SingletonComponents.BeginGameWorldUnloadingSingleton")==0 &&
                    sceneReader.Count(m,"Components.SingletonComponents.GameRunningSingleton")==0,
                    "unexpected scene transition");
                Require(submittedRequests!=null,"missing request reader");
                submittedRequests.Verify(m,payloadRequest.Value,Load,owned.Value);
                int requests=sceneReader.Count(m,Scene);
                int active=sceneReader.Count(m,Raw+"LoadSceneInProgress");
                Require(requests>=0 && active>=0 && requests<=1 && active<=1 && requests+active<=1 &&
                    (waitingScene==null || requests+active==0) &&
                    (dispatched || requests==1) && (requests==0 || (!progressing &&
                    N.Bool(N.ValueCall(m,"Exists",N.Unbox(sceneRequest.Value))))),
                    "foreign or repeated scene request");
                if(requests==1)submittedRequests.Verify(m,sceneRequest.Value,Scene,owned.Value);
                Require(N.ValueCall(m,"get_World")==world && N.Static(World,"get_DefaultGameObjectInjectionWorld")==world &&
                    N.ReadUInt64(N.Call(world,"get_SequenceNumber"))==sequence && SamePayload() &&
                    N.Int(N.ValueCall(m,"get_Version"))==revision,"changed scene owner");
                if(active==1)progressing=true;
                if(requests+active!=0)return true;
                bool ready=LoaderSceneReady();
                Require(N.Static(World,"get_DefaultGameObjectInjectionWorld")==world &&
                    N.Bool(N.Call(world,"get_IsCreated")) && N.ReadUInt64(N.Call(world,"get_SequenceNumber"))==sequence &&
                    N.ValueCall(m,"get_World")==world && SamePayload() &&
                    N.Int(N.ValueCall(m,"get_Version"))==revision,"scene changed on activation");
                if(!ready)return null;
                // Validate in-place data as well as the request identity
                // before the first GameWorldLoaderSystem.Update can run.
                submittedRequests.Verify(m,payloadRequest.Value,Load,owned.Value);
                Require(verifyMap!=null && SamePayload(),"scene changed on activation");
                verifyMap(submittedSave.Value);
                Require(N.Static(World,"get_DefaultGameObjectInjectionWorld")==world &&
                    N.Bool(N.Call(world,"get_IsCreated")) && N.ReadUInt64(N.Call(world,"get_SequenceNumber"))==sequence &&
                    N.ValueCall(m,"get_World")==world && SamePayload() &&
                    N.Int(N.ValueCall(m,"get_Version"))==revision,"scene changed on activation");
                submittedRequests.Verify(m,payloadRequest.Value,Load,owned.Value);
                ReleaseRequests();
                return false;
            }
        }

        static void DestroyOwned()
        {
            ReleaseRequests();
            if(submittedSave!=null){submittedSave.Dispose();submittedSave=null;}
            if (owned == null) return;
            if (N.Alive(owned.Value)) N.Static("UnityEngine.Object", "Destroy", owned.Value);
            owned.Dispose();
            owned = null;
            if (origin != null) origin.Dispose();
            origin = null;
            originSequence = 0;
        }

        static bool LoaderUsesWrapper(P world)
        {
            P loader = N.Call(world, "GetExistingSystemManaged", N.TypeOf(Loader));
            return loader != P.Zero && N.Field(loader, "_loadData") == owned.Value;
        }

        internal static bool ReleaseAfterUnload(P menu)
        {
            if (starting) return false;
            if (owned == null) return true;
            if (!InMenu(menu)) return false;
            P world = N.Static(World, "get_DefaultGameObjectInjectionWorld");
            if (world == P.Zero || !N.Bool(N.Call(world, "get_IsCreated"))) return false;
            ulong sequence = N.ReadUInt64(N.Call(world, "get_SequenceNumber"));
            // An empty replacement menu says nothing about a still-live
            // world that may hold our LoadData or have passed it to a loader.
            if (origin != null && N.Bool(N.Call(origin.Value, "get_IsCreated")) &&
                (world != origin.Value || sequence != originSequence)) return false;
            P manager = N.Field(menu, "entityManager");
            if (!SameWorld(menu, manager, world, sequence) || !Vacant(new N.SingletonReader(), manager) ||
                LoaderUsesWrapper(world) || !WaitingSceneRetired() || !SameWorld(menu, manager, world, sequence))
                return false;
            DestroyOwned();
            return true;
        }

        internal static void Begin(P menu, P verifiedContainer, LobbySelection approved, Func<bool> guestIsolatedAndOwned)
        {
            Require(!starting && owned == null && approved != null && verifiedContainer != P.Zero &&
                guestIsolatedAndOwned != null, "missing or duplicate request");
            approved.Validate();
            var selection = approved.Freeze();
            Require(selection.Kind == LobbyEntryKind.Map && !selection.Rejoin && selection.Options.Sandbox == null &&
                selection.Options.EndlessHealth != EndlessHealthRule.NotApplicable, "expected a new endless map");
            starting = true;
            try
            {
                Require(InMenu(menu), "menu unavailable");
                using (var payload = new N.Ref(verifiedContainer))
                using (var contract = new Contract())
                {
                    P world = contract.Keep(N.Static(World, "get_DefaultGameObjectInjectionWorld"));
                    Require(N.Bool(N.Call(world, "get_IsCreated")), "inactive world");
                    ulong generation = N.ReadUInt64(N.Call(world, "get_SequenceNumber"));
                    P manager = contract.Keep(N.ExactObject(N.Field(menu, "entityManager"), N.Class(Manager)));
                    Func<bool> sameWorld = () => SameWorld(menu, manager, world, generation);
                    Action guard = () => Require(guestIsolatedAndOwned() && selection.Same(approved) && sameWorld(),
                        "guest, selection or menu world changed");
                    guard();
                    NativeStart.Preflight(menu, selection);
                    ValidateSave(menu, payload.Value, selection);
                    guard();
                    N.ValueCall(manager, "CompleteAllJobs");
                    guard();
                    Require(Vacant(contract.Reader, manager), "menu world busy");
                    P options = contract.Keep(N.StaticField(Options, "Instance")), previous = contract.Keep(N.Field(options, "currentMissionOpenState"));
                    P state = contract.Keep(N.StaticField(Open, "Load"));
                    Require(N.Int(previous) == N.Int(N.StaticField(Open, "Menu")) && N.Int(previous) != N.Int(state),
                        "unexpected menu state");
                    P scene = contract.Keep(N.EmptyBox(N.Class(Scene))), load = contract.Keep(N.EmptyBox(N.Class(Load)));
                    int index = N.Int(N.StaticField("Utility.Constants", "GameWorldLoaderSceneIndex"));
                    Require(index > 0, "missing loader scene");
                    N.PutInt(scene, "sceneIndex", index);
                    N.PutValue(scene, "sceneLoadMode", N.StaticField(Mode, "Single"));
                    P first = P.Zero, second = P.Zero;
                    bool changed = false;
                    try
                    {
                        P wrapper = N.Static("UnityEngine.ScriptableObject", "CreateInstance", N.TypeOf(Wrapper));
                        try { owned = new N.Ref(wrapper); }
                        catch { if (N.Alive(wrapper)) N.Static("UnityEngine.Object", "Destroy", wrapper); throw; }
                        Require(N.Alive(N.ExactObject(wrapper, N.Class(Wrapper))), "failed to create wrapper");
                        N.PutReference(wrapper, "LoadedData", payload.Value);
                        P reference = contract.Keep(N.Field(load, "Data"));
                        N.ValueCall(reference, "set_Value", wrapper);
                        N.PutValue(load, "Data", reference);
                        Require(N.ValueCall(N.Field(load, "Data"), "get_Value") == wrapper &&
                            N.Field(wrapper, "LoadedData") == payload.Value, "invalid Unity object reference");
                        guard();
                        Require(N.StaticField(Options, "Instance") == options &&
                            N.Int(N.Field(options, "currentMissionOpenState")) == N.Int(previous), "session changed");
                        Require(Vacant(contract.Reader, manager), "scene changed during preparation");
                        origin = new N.Ref(world);
                        originSequence = generation;
                        Action loading = () => {
                            guard();
                            Require(N.StaticField(Options, "Instance") == options &&
                                N.Int(N.Field(options, "currentMissionOpenState")) == N.Int(state), "load state changed");
                        };
                        changed = true;
                        N.PutValue(options, "currentMissionOpenState", state);
                        contract.Submit(manager, Load, load, ref first, loading);
                        loading();
                        Require(contract.Reader.Count(manager, Scene) == 0, "unexpected scene request");
                        contract.Submit(manager, Scene, scene, ref second, loading);
                        loading();
                        Require(N.Bool(N.ValueCall(manager, "Exists", N.Unbox(first))) &&
                            contract.Reader.Count(manager, Load) == 1, "load data lost during scene submission");
                        loading();
                        // Creating the second request must not replace the first.
                        contract.Requests.Verify(manager,first,Load,wrapper);
                        loading();
                        payloadRequest=new N.Ref(first);
                        sceneRequest=new N.Ref(second);
                        sceneReader=contract.Reader;
                        submittedRequests=contract.Requests;
                        submittedSave=new N.Ref(payload.Value);
                        Require(SamePayload(),"changed payload during submission");
                    }
                    catch
                    {
                        // No entity has seen this wrapper until submission.
                        // Once published, never undo via a replacement manager
                        // or release a wrapper borrowed by the native loader.
                        if (!changed) DestroyOwned();
                        else if (sameWorld())
                        {
                            contract.Undo(manager, second, sameWorld);
                            contract.Undo(manager, first, sameWorld);
                            if (sameWorld() && N.StaticField(Options, "Instance") == options &&
                                N.Int(N.Field(options, "currentMissionOpenState")) == N.Int(state))
                                N.PutValue(options, "currentMissionOpenState", previous);
                            if (sameWorld() && Vacant(contract.Reader,manager) &&
                                !LoaderUsesWrapper(world) && sameWorld()) DestroyOwned();
                        }
                        throw;
                    }
                }
            }
            finally { starting = false; }
        }
    }
}
