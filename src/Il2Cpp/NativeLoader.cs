using System;
using System.Threading;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // The loading screen can enqueue the human game scene and HUD.
    // Service only a request seen before its asynchronous operation. The
    // progress wrapper itself carries no destination. Never infer a target
    // from it, and never run the entire initialization group to make progress.
    internal sealed class NativeGameScenes
    {
        const string Raw="Components.RawComponents.",Load=Raw+"LoadSceneData",Unload=Raw+"UnloadSceneData";
        const string Mode="UnityEngine.SceneManagement.LoadSceneMode",Scene="UnityEngine.SceneManagement.Scene";
        const string Scenes="UnityEngine.SceneManagement.SceneManager",Manager="Unity.Entities.EntityManager";
        const string Entity="Unity.Entities.Entity",Constants="Utility.Constants";
        internal sealed class SceneFailure : InvalidOperationException
        {
            internal readonly string Reason;
            internal SceneFailure(string reason):base("Guest scene "+reason){Reason=reason;}
        }

        N.SingletonReader counts;
        // Loading the HUD and retiring the loader may overlap. They
        // use different ECS components and have separate completion tests.
        struct Transition
        {
            internal int Target,Step;
            internal bool Progress,Single;
            internal ulong Token;
        }
        Transition entering,leaving;
        int done;

        static void Require(bool ok,string reason)
        {
            if(!ok)throw new SceneFailure(reason);
        }

        static unsafe bool Loaded(int index,bool active)
        {
            using(var box=new N.Ref(N.ExactObject(N.Static(Scenes,"GetSceneByBuildIndex",(P)(&index)),N.Class(Scene))))
            {
                if(!N.Bool(N.ValueCall(box.Value,"IsValid")) || !N.Bool(N.ValueCall(box.Value,"get_isLoaded")))return false;
                if(!active)return true;
                using(var current=new N.Ref(N.ExactObject(N.Static(Scenes,"GetActiveScene"),N.Class(Scene))))
                    return N.Bool(N.ValueCall(box.Value,"Equals",current.Value));
            }
        }

        void Request(P manager,bool unload,Action<string> report,ref Transition item)
        {
            string kind=unload?Unload:Load;
            P query=counts.Open(manager,kind);
            N.Ref pin=null;
            try
            {
                pin=new N.Ref(query);
                Require(N.Int(N.ValueCall(query,"CalculateEntityCount"))==1,"changed");
                using(var entity=new N.Ref(N.ExactObject(N.ValueCall(query,"GetSingletonEntity"),N.Class(Entity))))
                using(var types=new NativeComponents(new[]{kind}))
                using(var debug=new N.Ref(N.ExactObject(N.ValueCall(manager,"get_Debug"),N.Class(Manager+"/EntityManagerDebug"))))
                {
                    P e=entity.Value;
                    ulong key=N.ReadUInt64(N.Field(e,"m_RawData"));
                    Require(key!=0 && N.Bool(N.ValueCall(manager,"Exists",N.Unbox(e))) && types.Has(manager,e,kind),"entity");
                    using(var data=types.Read(debug.Value,e,kind))
                    {
                        int game=N.Int(N.StaticField(Constants,"GameWorldSceneIndex"));
                        int ui=N.Int(N.StaticField(Constants,"GameUISceneIndex"));
                        int loader=N.Int(N.StaticField(Constants,"GameWorldLoaderSceneIndex"));
                        int index=N.Int(N.Field(data.Value,"sceneIndex"));
                        Require(game>0 && ui>0 && loader>0 && game!=ui && ui!=loader && loader!=game &&
                            (unload?index==loader:index==game || index==ui),"index");
                        int next=unload?4:index==game?1:2;
                        bool replace=false;
                        if(!unload)
                        {
                            int mode=N.Int(N.Field(data.Value,"sceneLoadMode"));
                            replace=mode==N.Int(N.StaticField(Mode,"Single"));
                            Require(replace?index==game:mode==N.Int(N.StaticField(Mode,"Additive")),"mode");
                        }
                        if(next!=1)Require(Loaded(game,false),"world");
                        if(item.Target==0)
                        {
                            Require((done&next)==0 && Loaded(index,false)==unload,"duplicate");
                            item=new Transition{Target=index,Step=next,Token=key,Single=replace};
                            report(next==1?"scene-world":next==2?"scene-ui":"scene-leave-loader");
                        }
                        else Require(!item.Progress && item.Token==key && item.Step==next &&
                            item.Target==index && item.Single==replace,"replaced");
                    }
                }
            }
            finally
            {
                try {N.ValueCall(query,"Dispose");}
                finally {if(pin!=null)pin.Dispose();}
            }
        }

        void Observe(P manager,int request,int active,bool unload,Action<string> report,ref Transition item)
        {
            if(request!=0)Request(manager,unload,report,ref item);
            else if(active!=0)
            {
                Require(item.Target!=0,"unowned");
                item.Progress=true;
            }
            else if(item.Target!=0)
            {
                Require(Loaded(item.Target,item.Single)!=unload,"activation");
                done|=item.Step;
                item=default(Transition);
                report("scene-transition-ready");
            }
        }

        // Waiting for an empty request queue is insufficient. A scene may
        // finish between polls, or the final HUD request may appear later.
        // Bind both actual Unity scene generations, never the peer's IDs.
        const string Handle="UnityEngine.SceneManagement.SceneHandle",Id="UnityEngine.EntityId";
        ulong gameId,hudId;
        int observed=-1,reports;
        bool verified;

        static unsafe ulong SceneId(int index)
        {
            using(var box=new N.Ref(N.ExactObject(N.Static(Scenes,"GetSceneByBuildIndex",(P)(&index)),N.Class(Scene))))
            {
                if(!N.Bool(N.ValueCall(box.Value,"IsValid")) || !N.Bool(N.ValueCall(box.Value,"get_isLoaded")))return 0;
                using(var handle=new N.Ref(N.ExactObject(N.ValueCall(box.Value,"get_handle"),N.Class(Handle))))
                using(var id=new N.Ref(N.ExactObject(N.Field(handle.Value,"m_Value"),N.Class(Id))))
                {
                    ulong key=N.ReadUInt64(N.Field(id.Value,"m_rawData"));
                    Require(key!=0 && N.Bool(N.ValueCall(id.Value,"IsValid")),"handle");
                    return key;
                }
            }
        }

        internal bool Playable(NativeWorldBinding binding,Action<string> report)
        {
            Require(binding.Matches(),"binding");
            if(!verified)
            {
                N.ExactMethod(N.Class(Scenes),"GetSceneByBuildIndex",true,Scene,"System.Int32");
                N.ExactMethod(N.Class(Scene),"IsValid",false,"System.Boolean");
                N.ExactMethod(N.Class(Scene),"get_isLoaded",false,"System.Boolean");
                N.ExactMethod(N.Class(Scene),"get_handle",false,Handle);
                N.ExactMethod(N.Class(Id),"IsValid",false,"System.Boolean");
                Require(N.FieldShape(Handle,"m_Value")==Id && N.FieldShape(Id,"m_rawData")=="System.UInt64","identity");
                verified=true;
            }
            int game=N.Int(N.StaticField(Constants,"GameWorldSceneIndex"));
            int ui=N.Int(N.StaticField(Constants,"GameUISceneIndex"));
            int loader=N.Int(N.StaticField(Constants,"GameWorldLoaderSceneIndex"));
            Require(game>0 && ui>0 && loader>0 && game!=ui && loader!=game && loader!=ui,"indices");
            ulong current=SceneId(game),hud=SceneId(ui);
            bool loading=Loaded(loader,false);
            Require(binding.Matches(),"binding");
            if(gameId!=0)
            {
                Require(gameId==current && hudId==hud && !loading,"replaced");
                return true;
            }
            int state=current==0?1:hud==0?2:loading?3:0;
            if(state!=0)
            {
                if(observed!=state && reports++<6)
                    report(state==1?"scene-wait-world":state==2?"scene-wait-ui":"scene-wait-loader");
                observed=state;
                return false;
            }
            Require(current!=hud,"alias");
            gameId=current;
            hudId=hud;
            report("scenes-bound");
            return true;
        }

        // On the host, Unity owns scene dispatch. Only start tracking when
        // we see an unload at the end of this submitted game. Keep watching
        // through the last completion even after both ECS requests disappear.
        internal bool HostPending(bool unloading,NativeWorldBinding binding,Action<string> report)
        {
            if((unloading || entering.Target!=0 || leaving.Target!=0 || done!=0) && Pending(binding,report))
                return true;
            return !Playable(binding,report);
        }

        internal bool Pending(NativeWorldBinding binding,Action<string> report)
        {
            Require(binding.Matches(),"binding");
            if(counts==null)
            {
                N.ExactMethod(N.Class("Unity.Entities.EntityQuery"),"GetSingletonEntity",false,Entity);
                counts=new N.SingletonReader();
            }
            P world=binding.Root.Value;
            using(var manager=new N.Ref(N.ExactObject(N.Call(world,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value;
                Require(N.ValueCall(m,"get_World")==world,"manager");
                int version=N.Int(N.ValueCall(m,"get_Version"));
                int load=counts.Count(m,Load),unload=counts.Count(m,Unload);
                int loading=counts.Count(m,Raw+"LoadSceneInProgress"),unloading=counts.Count(m,Raw+"UnloadSceneInProgress");
                Require(load>=0 && unload>=0 && loading>=0 && unloading>=0 &&
                    (long)load+loading<=1 && (long)unload+unloading<=1,"concurrent");
                Observe(m,load,loading,false,report,ref entering);
                Observe(m,unload,unloading,true,report,ref leaving);
                if(entering.Target!=0 && leaving.Target!=0)
                {
                    Require(entering.Step==2 && !entering.Single && leaving.Step==4 &&
                        entering.Token!=leaving.Token,"concurrent");
                }
                if(((done|entering.Step|leaving.Step)&6)!=0)
                    Require(Loaded(N.Int(N.StaticField(Constants,"GameWorldSceneIndex")),false),"world");
                Require(binding.Matches() && N.ValueCall(m,"get_World")==world &&
                    N.Int(N.ValueCall(m,"get_Version"))==version,"drift");
                return entering.Target!=0 || leaving.Target!=0;
            }
        }
    }

    // Only the existing loader can advance in a replica's initialization
    // window. Calling Update must pass through the independent managed
    // interceptor. Never grant a group, a nested call or a later frame.
    internal sealed class NativeLoader : IDisposable
    {
        const string Type="Systems.GameWorldLoaderSystem",SceneType="Systems.SceneLoadingSystem";
        const string LoadState="Utility.EnumsStorage.WorldLoadState";
        const string MapType="Unity.Collections.NativeParallelHashMap`2<System.Int32,Unity.Entities.Entity>";
        const string Current="Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper";
        const string Mission="ScriptableObjectDefinitions.MissionConfiguration";
        const string Rules="ScriptableObjectDefinitions.ConfigOverrides.EndlessOverride";
        int version,mission,difficulty,seed,cells;
        bool? growth;
        System.Collections.Generic.IReadOnlyList<int> perks;
        N.Ref settings;
        readonly int owner=Thread.CurrentThread.ManagedThreadId;
        readonly NativeWorldBinding binding;
        readonly Func<RootBoundary,bool> allowed;
        readonly Action<string> report;
        N.Ref loader,scene;
        bool sceneDone,sceneDispatched,waitingActivation,worldFinished;
        ulong sceneHandle;
        readonly NativeGameScenes scenes=new NativeGameScenes();
        ReplicaLifecycle callbacks;
        P origin,target;
        ulong handle;
        bool calling,admitted,failed,closed,stepped,finished,reported;
        bool starting,startAdmitted,startHeld,mapped;
        internal bool Mapped
        {
            get { return owner==Thread.CurrentThread.ManagedThreadId && mapped && !failed && !closed; }
        }
        P startWorld,startLoader;

        internal NativeLoader(NativeWorldBinding binding,Func<RootBoundary,bool> allowed,Action<string> report)
        {
            this.binding=binding;
            this.allowed=allowed;
            this.report=report;
        }

        internal static void ResolveSites(ref NativeSites sites)
        {
            P type=N.Class(Type);
            sites.Pickables=N.ExactMethod(type,"LoadPickableResources",false,"System.Void","Unity.Entities.EntityCommandBuffer&");
            sites.Mapped=N.ExactMethod(type,"LoadNavigations",false,"System.Void",MapType);
            sites.Prepared=N.ExactMethod(type,"PrepareSystems",false,"System.Void");
            sites.Finished=N.ExactMethod(type,"WorldLoadingFinished",false,"System.Void");
            sites.RunGame=N.ExactMethod(type,"RunGame",false,"System.Void");
        }

        internal void Expect(NativeSaveFacts facts)
        {
            Require(owner==Thread.CurrentThread.ManagedThreadId && !failed && !closed && !stepped &&
                !sceneDispatched && version==0 && binding.Matches() && facts!=null &&
                facts.SaveVersion>0 && facts.FogCells>0,"world-contract");
            version=facts.SaveVersion;
            mission=facts.Map;
            difficulty=facts.Difficulty;
            seed=facts.Seed;
            cells=facts.FogCells;
            perks=facts.Perks;
            growth=facts.Growth;
        }

        // Only retain managed values from the sealed pair. A loaded map
        // uses a different native rule struct from the transfer container.
        unsafe void CheckRules(P data,bool active)
        {
            P values=N.Field(data,"activePerks");
            int length=values==P.Zero?0:N.Int(N.Call(values,"get_Length"));
            string prefix=active?"settings-":"world-";
            Require(length==perks.Count,prefix+"perks");
            // The transfer is sealed in array order. The live settings can
            // enumerate the same distinct IDs in a different order, just as
            // on the host. Consume each match once, including on rechecks.
            var remaining=active?new System.Collections.Generic.HashSet<int>(perks):null;
            for(int i=0;i<length;++i)
            {
                int slot=i;
                P value=N.Call(values,"GetValueImpl",(P)(&slot));
                int id=N.Int(N.ExactObject(value,N.Class("System.Int32")));
                Require(active?remaining.Remove(id):id==perks[i],prefix+"perks");
            }
            P rule=N.Field(data,active?"endlessOverride":"endlessOverrideSaveData");
            bool? current=rule==P.Zero?(bool?)null:
                N.Bool(N.Field(N.ExactObject(rule,N.Class(active?Rules:Rules+"SaveData")),"waveUnitsHealthIncrease"));
            Require(current==growth,prefix+"growth");
        }

        void CheckSettings()
        {
            P current=N.ExactObject(N.Field(loader.Value,"_currentSettings"),N.Class(Current));
            Require(N.Alive(current) && (settings==null || settings.Value==current),"settings-owner");
            if(settings==null)settings=new N.Ref(current);
            P preset=N.ExactObject(N.Field(current,"missionConfiguration"),N.Class(Mission));
            Require(N.Alive(preset) && N.Int(N.Field(preset,"missionId"))==mission &&
                N.Int(N.Field(current,"difficultyIndex"))==difficulty,"settings-selection");
            CheckRules(current,true);
            Require(N.Field(loader.Value,"_currentSettings")==current && N.Alive(current),"settings-changed");
        }

        // Read the actual generated seed, including random-seed lobbies.
        // A pinned wrapper alone cannot detect an in-place edit during load.
        void VerifyMap()
        {
            Require(version!=0 && callbacks!=null && calling && admitted,"world-window");
            P wrapper=N.Field(loader.Value,"_loadData");
            using(var container=new N.Ref(N.Field(wrapper,"LoadedData")))
                VerifyPayload(container.Value);
        }

        // Called at the scene handoff, then again in the loader's callbacks.
        // Compare the host-generated seed even when the lobby chose random.
        void VerifyPayload(P data)
        {
            Require(version!=0 && data!=P.Zero && N.ExactObject(data,N.Class("Utility.SaveContainer"))==data &&
                N.Int(N.Field(data,"saveVersion"))==version &&
                N.Int(N.Field(data,"missionIndex"))==mission &&
                N.Int(N.Field(data,"difficultyIndex"))==difficulty,"world-selection");
            Require(N.Int(N.Field(data,"mapSeed"))==seed,"world-seed");
            CheckRules(data,false);
            Require(N.Int(N.Call(N.Field(data,"fogMapStatic"),"get_Length"))==cells,"world-grid");
        }

        void Fail(string reason)
        {
            failed=true;
            if(reported || owner!=Thread.CurrentThread.ManagedThreadId)return;
            reported=true;
            try {report("loader-failed-"+reason);}catch { }
        }

        void Require(bool ok,string reason)
        {
            if(ok)return;
            Fail(reason);
            throw new InvalidOperationException("Invalid replica loader window");
        }

        void Check(RootBoundary phase)
        {
            Require(owner==Thread.CurrentThread.ManagedThreadId && !failed && !closed &&
                allowed(phase) && binding.Matches(),"boundary");
            P world=binding.Root.Value;
            P system=N.Call(world,"GetExistingSystemManaged",N.TypeOf(Type));
            Require(system!=P.Zero && N.ExactObject(system,N.Class(Type))==system &&
                N.Call(system,"get_World")==world,"system");
            if(loader==null)loader=new N.Ref(system);
            Require(loader.Value==system && binding.Matches() && allowed(phase),"replaced");
            using(var id=new N.Ref(N.Call(system,"get_SystemHandle")))
            {
                ulong current=N.ReadUInt64(N.ValueCall(id.Value,"ToUlong"));
                Require(current!=0 && (handle==0 || current==handle),"handle");
                handle=current;
            }
        }

        internal bool Awaiting(ReplicaSystem system)
        {
            return owner==Thread.CurrentThread.ManagedThreadId && stepped && !closed && !failed &&
                !finished && loader!=null && system.Handle!=0 &&
                (system.FullName==Type && handle==system.Handle || system.FullName==SceneType && sceneHandle==system.Handle) &&
                system.World==binding.Generation && binding.Matches();
        }

        internal bool Admit(P world,P component)
        {
            // A nested update may not consume another grant. Do not call
            // Unity from this filter, especially on a foreign thread.
            if(owner!=Thread.CurrentThread.ManagedThreadId || !calling || failed ||
                closed || component==P.Zero || target!=component)return false;
            if(admitted || world!=origin){Fail(admitted?"nested":"origin");return false;}
            admitted=true;
            return true;
        }

        void CheckScene()
        {
            Require(owner==Thread.CurrentThread.ManagedThreadId && !failed && !closed &&
                allowed(RootBoundary.Initialization) && binding.Matches(),"scene-boundary");
        }

        // The replica never runs InitializationSystemGroup. Dispatch the
        // game's scene request on its own, before looking up the world loader.
        bool ProcessScene()
        {
            CheckScene();
            P world=binding.Root.Value;
            bool? pending=NativeLoad.ScenePending(world,binding.RawSequence,sceneDispatched,VerifyPayload);
            CheckScene();
            if(!pending.HasValue)
            {
                Require(sceneDispatched,"scene-skipped");
                if(!waitingActivation)report("scene-wait-activation");
                waitingActivation=true;
                return true;
            }
            if(!pending.Value)
            {
                Require(sceneDispatched,"scene-skipped");
                sceneDone=true;
                report("scene-ready");
                return false;
            }
            Require(!waitingActivation,"scene-repeated");
            AdvanceScene(world);
            sceneDispatched=true;
            return true;
        }

        void AdvanceScene(P world)
        {
            CheckScene();
            P system=N.Call(world,"GetExistingSystemManaged",N.TypeOf(SceneType));
            Require(system!=P.Zero && N.ExactObject(system,N.Class(SceneType))==system &&
                N.Call(system,"get_World")==world && N.Bool(N.Call(system,"get_Enabled")),"scene-system");
            if(scene==null)
            {
                N.ExactMethod(N.Class("Unity.Entities.SystemBase"),"Update",false,"System.Void");
                scene=new N.Ref(system);
                report("scene-enter");
            }
            Require(scene.Value==system,"scene-replaced");
            using(var id=new N.Ref(N.Call(system,"get_SystemHandle")))
            {
                ulong current=N.ReadUInt64(N.ValueCall(id.Value,"ToUlong"));
                Require(current!=0 && (sceneHandle==0 || sceneHandle==current),"scene-handle");
                sceneHandle=current;
            }
            CheckScene();
            Dispatch(system,null);
            CheckScene();
        }

        void Dispatch(P system,ReplicaLifecycle lifecycle)
        {
            callbacks=lifecycle;
            origin=binding.Root.Value;
            target=system;
            admitted=false;
            calling=true;
            try { N.Call(target,"Update"); }
            finally { calling=false;target=origin=P.Zero;callbacks=null; }
            Require(admitted,lifecycle==null?"scene-not-intercepted":"not-intercepted");
        }

        internal void Step(ReplicaLifecycle lifecycle)
        {
            Require(!calling && !finished && lifecycle!=null && lifecycle.Sequence==binding.Generation,"sequence");
            try
            {
                if(!sceneDone && ProcessScene())return;
                Check(RootBoundary.Initialization);
                if(stepped && scenes.Pending(binding,report))
                {
                    AdvanceScene(binding.Root.Value);
                    return;
                }
                if(worldFinished){Finish(lifecycle);return;}
                Require(N.Bool(N.Call(loader.Value,"get_Enabled")),"disabled");
                if(!stepped)
                {
                    N.ExactMethod(N.Class("Unity.Entities.SystemBase"),"Update",false,"System.Void");
                    N.ExactMethod(N.Class(Type),"RunGame",false,"System.Void");
                    Require(N.FieldShape(Type,"_worldLoadState")==LoadState &&
                        N.FieldShape(LoadState,"value__")=="System.Int32" &&
                        N.FieldShape(LoadState,"ReadyToRun")==LoadState,"run-contract");
                    stepped=true;
                    report("loader-enter");
                }
                Check(RootBoundary.Initialization);
                Dispatch(loader.Value,lifecycle);
                Check(RootBoundary.Initialization);
                if(worldFinished && !scenes.Pending(binding,report))Finish(lifecycle);
            }
            catch(NativeGameScenes.SceneFailure error){Fail("game-scene-"+error.Reason);throw;}
            catch {Fail(sceneDone?"update":"scene");throw;}
        }

        void Event(P sender,string name,Action action)
        {
            try
            {
                Require(calling && admitted && callbacks!=null && sender==target && !worldFinished,"callback-"+name);
                Check(RootBoundary.Initialization);
                bool readsSave=name=="pickables" || name=="mapping";
                if(readsSave)Require(NativeLoad.ReadingSubmission(origin,binding.RawSequence,sender),name+"-payload");
                action();
                Check(RootBoundary.Initialization);
                if(readsSave)Require(NativeLoad.ReadingSubmission(origin,binding.RawSequence,sender),name+"-changed");
            }
            catch {Fail(name);throw;}
        }

        internal void BeforeLoadPickableResources(P sender)
        {
            Event(sender,"pickables",()=>callbacks.BeforeLoadPickableResources(binding.Generation,VerifyMap));
        }

        internal void AfterLoadNavigations(P sender,P mapping)
        {
            Event(sender,"mapping",()=>{
                Require(mapping!=P.Zero && N.BoxShape(mapping)==MapType,"invalid-mapping");
                VerifyMap();
                callbacks.AfterLoadNavigations(binding.Generation,mapping,VerifyMap);
            });
            mapped=true;
            report("loader-mapped");
        }

        internal void AfterPrepareSystems(P sender)
        {
            Event(sender,"prepare",()=>callbacks.AfterPrepareSystems(binding.Generation));
        }

        // Called by the independent RunGame interceptor. A normal loader
        // update may try to start too early. Suppress the original invocation,
        // and grant only our one explicit call after the party barrier.
        internal bool AdmitStart(P world,P sender)
        {
            if(owner!=Thread.CurrentThread.ManagedThreadId || closed || failed || sender==P.Zero)return false;
            if(!starting)
            {
                if(calling && admitted && callbacks!=null && sender==target && world==origin && !startHeld)
                {
                    startHeld=true;
                    report("run-game-held");
                }
                return false;
            }
            if(world!=startWorld || sender!=startLoader || startAdmitted)
            {
                Fail(startAdmitted?"run-reentered":"run-origin");
                return false;
            }
            startAdmitted=true;
            return true;
        }

        const string Running="Components.SingletonComponents.GameRunningSingleton";
        int markerBefore,markerAfter;
        bool markerAdded;

        // RunGame may publish the running marker itself. A world revision
        // alone cannot distinguish that from an unrelated structural edit.
        // Measure the order version of this specific component on both sides
        // of the one intercepted call. No other boundary can issue a receipt.
        struct Marker
        {
            internal int Version,Order,Count;
        }

        Marker ReadMarker()
        {
            const string manager="Unity.Entities.EntityManager";
            P world=binding.Root.Value;
            P method=N.ExactMethod(N.Class(manager),"GetComponentOrderVersion",false,"System.Int32",
                "Unity.Entities.ComponentType");
            using(var held=new N.Ref(N.ExactObject(N.Call(world,"get_EntityManager"),N.Class(manager))))
            using(var component=new N.Ref(N.ExactObject(N.ReadOnlyComponent(Running),N.Class("Unity.Entities.ComponentType"))))
            {
                P m=held.Value;
                Require(N.ValueCall(m,"get_World")==world,"marker-owner");
                int revision=N.Int(N.ValueCall(m,"get_Version"));
                int order=N.Int(N.LoadInvoke(method,N.Unbox(m),N.Unbox(component.Value)));
                int count=new N.SingletonReader().Count(m,Running);
                Require(count>=0 && count<=1 && revision==N.Int(N.ValueCall(m,"get_Version")) &&
                    N.ValueCall(m,"get_World")==world && binding.Matches(),"marker-changed");
                return new Marker{Version=revision,Order=order,Count=count};
            }
        }

        internal bool ConsumeRunMarker(int before,int after)
        {
            if(owner!=Thread.CurrentThread.ManagedThreadId || failed || closed || starting ||
                !startAdmitted || !markerAdded || before!=markerBefore || after!=markerAfter)return false;
            markerAdded=false;
            return true;
        }

        internal void VerifyScenes()
        {
            try {Require(finished && scenes.Playable(binding,report),"unbound-scenes");}
            catch(NativeGameScenes.SceneFailure error){Fail("game-scene-"+error.Reason);throw;}
        }

        void StartGame()
        {
            try
            {
                Require(!calling && finished && !starting && !startAdmitted,"start-order");
                Check(RootBoundary.Simulation);
                int expected=N.Int(N.StaticField(LoadState,"ReadyToRun"));
                int actual=N.Int(N.Field(loader.Value,"_worldLoadState"));
                Require(actual==expected,"run-state-"+actual);
                CheckSettings();
                Check(RootBoundary.Simulation);
                VerifyScenes();
                var before=ReadMarker();
                startWorld=binding.Root.Value;
                startLoader=loader.Value;
                starting=true;
                try {N.Call(startLoader,"RunGame");}
                finally {starting=false;startWorld=startLoader=P.Zero;}
                Require(startAdmitted,"run-not-intercepted");
                Require(binding.Matches(),"marker-owner");
                VerifyScenes();
                var after=ReadMarker();
                if(before.Version!=after.Version)
                {
                    Require(before.Count==0 && after.Count==1 && after.Version==unchecked(before.Version+1) &&
                        after.Order==unchecked(before.Order+1),"run-structural-change");
                    markerBefore=before.Version;
                    markerAfter=after.Version;
                    markerAdded=true;
                }
                else Require(before.Order==after.Order && before.Count==after.Count,"run-marker-drift");
                Check(RootBoundary.Simulation);
                CheckSettings();
                Check(RootBoundary.Simulation);
                settings.Dispose();settings=null;
                report("loader-started");
            }
            catch {Fail("start");throw;}
        }

        internal void AfterWorldLoadingFinished(P sender)
        {
            Event(sender,"finished",()=>{
                CheckSettings();
                worldFinished=true;
            });
        }

        // The game's completion callback can itself queue the final UI scene.
        // Give the party a deferred start only after that request has drained.
        void Finish(ReplicaLifecycle lifecycle)
        {
            Check(RootBoundary.Initialization);
            if(!scenes.Playable(binding,report))return;
            CheckSettings();
            Check(RootBoundary.Initialization);
            lifecycle.AfterWorldLoadingFinished(binding.Generation,StartGame);
            finished=true;
            scene.Dispose();scene=null;
            report("loader-held");
        }

        public void Dispose()
        {
            Require(owner==Thread.CurrentThread.ManagedThreadId && !calling && !starting,"dispose");
            closed=true;
            if(scene!=null){scene.Dispose();scene=null;}
            if(settings!=null){settings.Dispose();settings=null;}
            if(loader!=null){loader.Dispose();loader=null;}
        }
    }
}
