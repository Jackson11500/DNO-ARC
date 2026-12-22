using System;
using System.Threading;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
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
        bool sceneDone,sceneDispatched;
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

        internal static void VerifyContract()
        {
            P type=N.Class(Type);
            N.ExactMethod(type,"LoadPickableResources",false,"System.Void","Unity.Entities.EntityCommandBuffer&");
            N.ExactMethod(type,"LoadNavigations",false,"System.Void",MapType);
            N.ExactMethod(type,"PrepareSystems",false,"System.Void");
            N.ExactMethod(type,"WorldLoadingFinished",false,"System.Void");
            N.ExactMethod(type,"RunGame",false,"System.Void");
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
            for(int i=0;i<length;++i)
            {
                int slot=i;
                P value=N.Call(values,"GetValueImpl",(P)(&slot));
                Require(N.Int(N.ExactObject(value,N.Class("System.Int32")))==perks[i],prefix+"perks");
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
            using(var container=new N.Ref(N.ExactObject(N.Field(wrapper,"LoadedData"),N.Class("Utility.SaveContainer"))))
            {
                P data=container.Value;
                Require(N.Int(N.Field(data,"saveVersion"))==version &&
                    N.Int(N.Field(data,"missionIndex"))==mission &&
                    N.Int(N.Field(data,"difficultyIndex"))==difficulty,"world-selection");
                Require(N.Int(N.Field(data,"mapSeed"))==seed,"world-seed");
                CheckRules(data,false);
                Require(N.Int(N.Call(N.Field(data,"fogMapStatic"),"get_Length"))==cells,"world-grid");
            }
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
                !finished && loader!=null && handle!=0 && handle==system.Handle &&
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
            if(!NativeLoad.ScenePending(world,binding.RawSequence,sceneDispatched))
            {
                CheckScene();
                Require(sceneDispatched,"scene-skipped");
                sceneDone=true;
                scene.Dispose();scene=null;
                report("scene-ready");
                return false;
            }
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
            CheckScene();
            Dispatch(system,null);
            CheckScene();
            sceneDispatched=true;
            return true;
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
            }
            catch {Fail(sceneDone?"update":"scene");throw;}
        }

        void Event(P sender,string name,Action action)
        {
            try
            {
                Require(calling && admitted && callbacks!=null && sender==target && !finished,"callback-"+name);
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
                startWorld=binding.Root.Value;
                startLoader=loader.Value;
                starting=true;
                try {N.Call(startLoader,"RunGame");}
                finally {starting=false;startWorld=startLoader=P.Zero;}
                Require(startAdmitted,"run-not-intercepted");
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
                callbacks.AfterWorldLoadingFinished(binding.Generation,StartGame);
                finished=true;
                report("loader-held");
            });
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
