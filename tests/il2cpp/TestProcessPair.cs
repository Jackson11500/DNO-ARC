using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;

// No shared static driver or exchange directory. Only the endpoint and the
// child exit status cross the process boundary outside the real UDP stack.
// Native game calls and the map content use the existing synthetic fixture.
static class TestProcessPair
{
    public static int Main(string[] args)
    {
        try { TestCoopSession.ProcessPair(args); return 0; }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}

static partial class TestCoopSession
{
    // Each peer uses only its own UI, state and receipts. The second
    // guest quote lets the host know that revision two has been displayed.
    static void SharedTown(Driver d,Action tick)
    {
        d.TownTest=true;
        if(d.Host)
        {
            Wait(()=>d.Quotes>=2,tick);
            Check(d.TownWrites==1 && d.Buildings[151].Orientation==2 && d.Stock[1]==20 && d.Stock[2]==6,
                "guest built once, second quote refused at insufficient stock");
            // A plain single-unit click carries no dragged formation.
            Click(d,d.Input("UnitCommands.UnitMoveCommand",42,0,13,4),tick);
            d.CountOnDemolition=19;
            var undo=d.Input("BuildingDestroyCommand",151);
            undo.TownRevision=ulong.MaxValue; // Not available to a real native producer.
            Click(d,undo,tick);
            NoClick(d,undo,tick,"replayed host demolition cannot refund twice");
            var input=d.Input("ConstructionCommands.ConstructionBuildCommand",0,0,9,3);
            d.PreviewFacing=3;
            Click(d,input,tick);
        }
        else
        {
            var input=d.Input("ConstructionCommands.ConstructionBuildCommand",0,0,7,3);
            input.TownRevision=ulong.MaxValue;
            d.PreviewFacing=2;
            Click(d,input,tick);
            NoClick(d,input,tick,"replayed guest construction cannot spend twice");
            Wait(()=>d.UiRevision==2,tick);
            if(d.Stock[1]!=20 || d.Stock[2]!=6 || d.Buildings[151].Orientation!=2 ||
                d.SiteHp!=43 || d.Buildings[151].State.Y!=2.75f || d.Buildings[151].State.RotationY!=1 ||
                d.Buildings[151].State.RotationW!=0)
                throw new Exception("guest price mismatch");
            var extra=d.Input("ConstructionCommands.ConstructionBuildCommand",0,0,9,3);
            d.PreviewFacing=3;
            Click(d,extra,tick,ResultCode.InsufficientResources);
            Wait(()=>d.UiRevision==4,tick);
            Check(!d.Buildings.ContainsKey(151) && d.Buildings[152].Orientation==3 && d.SiteHp==43 &&
                d.Buildings[152].State.Y==2.75f && d.Buildings[152].State.RotationY==-.70710677f &&
                d.Stock[1]==20 && d.Stock[2]==6,"host replaced cancelled guest building using returned stock");
            Click(d,d.Input("BuildingDestroyCommand",152),tick);
        }
        d.PreviewFacing=0;
        Wait(()=>d.UiRevision==5,tick);
        Check(d.NativeConfirms==4 && d.RetireCalls==4 && d.CommandRetired,
            "three confirmed actions and one refused replay consumed");
        Check(d.Paused && d.LocalSteps==0 && d.Buildings.Count==1 && d.Buildings.ContainsKey(57) &&
            d.SiteReuses==1 &&
            (d.Host?d.SiteInstances==0 && d.SiteDrains==4 && d.SiteIndexReads==2:d.SiteInstances==2 && d.SiteBindings==2 && d.SiteHpWrites==2 &&
                d.SiteTurns==2 && d.SiteSetters==1 && d.SiteDetaches==2 && d.SiteDeletes==2 && d.SiteReads==2 &&
                d.ReplicaSites.Count==0 && d.MatrixCount==d.TransformWrites) &&
            d.Stock[1]==50 && d.Stock[2]==8 && d.Spent[1]==60 && d.Income[1]==60 &&
            d.Spent[2]==4 && d.Income[2]==4 && d.TownWrites==(d.Host?4:0) &&
            (d.Host?d.CountWrites==0:d.CountWrites==2 && d.Census.SequenceEqual(new[]{19,14,4,88})) &&
            (d.Host?d.HudWrites==0:d.HudWrites==5 && d.Hud.Take(6).SequenceEqual(d.Stock) &&
                d.Hud.Skip(6).SequenceEqual(new[]{100,150,2,3,4,5,6,7})) &&
            d.Results.Count==3 && d.Results.TrueForAll(r=>r.Player==(d.Host?0:1)),
            "both builders share two charges and refunds without advancing tick zero");
        if(!d.Host)
        {
            Wait(()=>d.Preferences==1,tick);
            Click(d,d.Input("UnitCommands.UnitSwitchStateCommand",42,11),tick);
        }
        Wait(()=>d.Primary==2,tick);
        Check(d.Paused && d.LocalSteps==0 && (d.Host?d.PreferenceWrites==1 && d.Preferences==0:
            d.PreferenceWrites==0 && d.Preferences==2),"guest sets strongest on shared unit while paused");
        // The two runs distinguish replacing a teammate's destination
        // from appending to it. Both end at 83 after the guest resumes.
        bool append=Driver.UseLocalHooks;
        if(d.Host)Wait(()=>d.FormationOrders==2,tick);
        else Click(d,d.Input("UnitCommands.UnitMoveCommand",42,append?1:0,83,4),tick);
        if(!d.Paused || d.Position!=3 || d.LocalSteps!=0 ||
            d.CursorRay!=192 || d.RayWrites!=(d.Host?4:0) ||
            d.Host && !d.MoveRows(d.Friendly).Select(r=>r.X).SequenceEqual(append?new[]{13f,83f}:new[]{83f}) ||
            (d.Host?d.OrderReads!=6 || d.OrderAccess || d.MoveCopies!=2 || d.MovePoint[0]!=83 || d.OrderJobs!=2 || d.OrderGroup!=53:
                d.MoveCopies!=0 || d.OrderJobs!=0 || d.OrderGroup!=51))
            throw new Exception("wrong path or movement while paused");
        d.TownTest=false;
    }

    static bool Dispatch(Driver d,Action tick,NativeInput input)
    {
        if(d.Host || d.ProducerEvent.HasValue)throw new Exception("unexpected guest producer");
        int before=d.InputCalls;
        d.ProducerEvent=input;
        tick();
        if(d.ProducerEvent.HasValue || d.InputCalls!=before+3 || d.Launch.InsideGuestInput)
            throw new Exception("guest action not consumed inside original input update");
        return d.Accepted;
    }

    static void PairPlay(bool host, Room room, Driver d, string path, Process guest=null)
    {
        Action lobby=()=>{room.Tick();if(!room.Active)throw new IOException(room.Status());};
        Wait(()=>room.Joined && room.Selection!=null,lobby);
        // The host only polls. Both the new revision and Start originate
        // from the guest over UDP with the normal roster and revision gates.
        if(!host)room.Select(-119,5,room.Selection.Revision);
        Wait(()=>room.Selection.Revision==2 && !room.PendingEdit,lobby);
        var selection=room.Selection;
        Check(selection.Map==-119 && selection.Difficulty==5 && selection.Options.Seed==381,
            "guest map and difficulty reach both processes with the expected seed");
        if(!host)
        {
            room.SetReady(selection.Revision,true);
            Wait(()=>room.CanStart,lobby);
            room.Start(selection.Revision);
        }
        Wait(()=>room.Started,lobby);
        d.OpeningCrew=d.OpeningBuilding=d.OpeningOrders=d.LiveBars=true;
        if(!host){d.Friendly=(1UL<<42)+9;d.Primary=0;d.OpeningTimer=d.OpeningBar=0;}
        var match=d.Match;
        match.Claim(ref room,0);
        if(room!=null || !match.Poll(0,false,false) || match.Launch!=null || RootDispatch.Active!=null)
            throw new Exception("observation was not detached");
        if(!match.Poll(0,true,false) || match.Launch==null || match.Launch.ReadyToAttach ||
            match.Launch.Session!=null || !match.Poll(0,true,false) || match.Launch.Session==null)
            throw new Exception("missing controlled loop readback");
        var launch=match.Launch;
        var confirm=d.ReadHook(NativeHookPoint.Confirm);
        if(confirm.Empty || confirm.Generation!=d.Generation || confirm.World!=d.Pointer ||
            confirm.ArgumentBytes!=sizeof(long) || confirm.Method!=(IntPtr)972 ||
            confirm.Address==IntPtr.Zero || confirm.Address==launch.Callbacks.Table.Confirm)
            throw new Exception("missing game command listener");
        var session=launch.Session;
        string worlds=Path.Combine(path,"artifacts","il2cpp","worlds");
        string transfer=Directory.GetDirectories(worlds).Single();
        string payload=Path.Combine(transfer,"world.json");
        Action tick=d.Frame;
        Exception original=null;
        try
        {
            // Force a collection before either peer enters the simulated game.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            if(host)
            {
                // The game marker is present before the last scene completes.
                // Let the guest keep polling while the host drains scene work.
                Wait(()=>d.Started==1,tick);
                tick();
                d.GameScene=d.LeftLoader=d.Released=true;
                tick();
                Check(d.Captures==0 && d.Validated==0 && !session.Running && launch.CompletedTick==0 &&
                    d.LocalSteps==0 && RootDispatch.Active.Simulations==0,"no hidden host step while scene is pending");
            }
            if(host)d.HudScene=true;
            else if(Driver.UseLocalHooks)d.ActivationWait=3;
            d.Released=true;
            if(!host && Driver.UseLocalHooks)
            {
                Wait(()=>d.SceneUpdates==2,tick);
                for(int i=2;i>=0;--i)
                {
                    tick();
                    if(d.ActivationWait!=i || session.Running || d.SceneUpdates!=2 || d.LoaderUpdates!=0 ||
                        d.World.Starts!=0 || d.LocalSteps!=0 || launch.CompletedTick!=0 || RootDispatch.Active.Simulations!=0)
                        throw new Exception("guest left the frozen opening before scene activation");
                }
            }
            Wait(()=>session.Running,tick);
            Check(d.SourceCount==(host?1:8) && d.OrderReads==2 && !d.OrderAccess && d.PreparedOrders==0 && d.Applied==0 &&
                d.CrewReads==2 && !d.CrewAccess && (host || d.CrewShown==42 && d.Residents==1) &&
                (host || launch.Game.ReplicaHooks.BoundActors==d.OpeningActors &&
                    d.World.BoundActors==null && d.World.Baselines==0 && d.BindingReads==3) &&
                d.IndexItems!=null && d.IndexItems.Length==3 && d.FrozenReads==4 &&
                d.OpeningTimerWrites==(host?0:1) && d.OpeningBarWrites==(host?0:1) &&
                d.OpeningTimer==7.25f && d.OpeningBar==.8f && d.BarReads==(host?3:5) && d.Buildings[57].Orientation==1 && d.Buildings[57].State.Health==250 &&
                d.Buildings[57].State.Y==(host?0:2) &&
                d.ActorRegistrations==1 && d.UnitLookups>0 && d.BuildingLookups>0 &&
                d.OpeningActors.UnitToken(42)==(host?9UL:(1UL<<42)+9) && d.OpeningActors.BuildingToken(57,330)==(host?1057UL:2057UL) &&
                d.Menu==IntPtr.Zero && d.Validated==0 && File.Exists(payload) && File.Exists(payload+".replica.json") &&
                (host || File.Exists(payload+".received")) && d.Jobs==(host?2:1) && d.TimeChanges==1 && session.TimeState.Paused &&
                launch.CompletedTick==0 && d.LocalSteps==0 && RootDispatch.Active.Simulations==0 &&
                (host ? d.Started==1 && d.Captures==1 && d.Loads==0 && d.Readbacks==0 :
                d.Started==0 && d.Captures==0 && d.Loads==1 && d.Readbacks==1 && d.Received==null && d.World.Starts==1),
                "one frozen world transfer and party start");
            Check(host?d.FogFences>=3 && d.FogUploads==0:d.FogFences==0 && d.FogReads==2 &&
                d.FogRefresh==1 && d.FogUploads==2 && d.RenderVisible[2]==1 && d.RenderExplored[0]==1,
                "both frozen fog layers confirmed before first shared operation");
            if(host)
            {
                int calls=d.InputCalls;
                int views=d.UiRefreshes;
                d.NoRawInput=true;
                tick();
                Check(d.UiRefreshes==views+1 && d.InputCalls==calls && d.Paused && d.LocalSteps==0,
                    "paused host respects disabled raw input");
                d.NoRawInput=false;
                d.NoHud=true;
                tick();
                Check(d.UiRefreshes==views+1 && d.LocalSteps==0,"host leaves disabled HUD untouched");
                d.NoHud=false;
                tick();
                Check(d.UiRefreshes==views+2 && !launch.InsideHostInput,"host HUD refreshes outside input");
            }
            else
            {
                int calls=d.InputCalls;
                int views=d.UiRefreshes;
                d.World.State[11]=false;
                tick();
                Check(d.UiRefreshes==views+1 && d.InputCalls==calls && !d.World.State[11] && !launch.InsideGuestInput &&
                    d.Paused && d.LocalSteps==0,"disabled raw input stops the whole local input chain");
                d.World.State[11]=true;
                d.World.State[16]=false;
                tick();
                Check(d.UiRefreshes==views+1 && !d.World.State[16] && d.LocalSteps==0,
                    "disabled HUD never forced on");
                d.World.State[16]=true;
                tick();
                Check(d.UiRefreshes==views+2 && !launch.InsideGuestInput,"HUD resumes without opening input");
            }
            SharedTown(d,tick);
            if(!host)
            {
                // The host already removed this building. The stale local
                // selection must not strand the party at tick zero.
                int queries=d.Queries;
                Check(Dispatch(d,tick,d.Input("TimeControlCommand",151,104)) && d.Queries==queries,
                    "guest can resume after selected building has been removed");
            }
            Wait(()=>session.TimeState.Version==2 && !d.Paused,tick);
            Check(session.TimeState.Speed==2 && d.SavedSpeed==953 && d.SavedLast==953,"authoritative speed reached peer");
            if(host)
            {
                d.TownTest=true;
                d.ProducerEvent=d.Input("UnitCommands.UnitSwitchStateCommand",42,10);
                Wait(()=>d.Results.Count==4,tick);
                Check(d.Primary==1 && d.PreferenceWrites==2 && d.Results[3].Code==ResultCode.Committed &&
                    !d.ProducerEvent.HasValue,"host retargets the guest-controlled unit after the original step");
                d.TownTest=false;
                d.UnitFog=.25f;d.Born=true;d.Hp=40;d.Sample+=2;
            }
            else
            {
                Wait(()=>d.EnemySamples>0 && d.Position==83 && d.Hp==40 && d.Primary==1,tick);
                Check(d.Instances==1 && d.LinkedReads==1 && d.Births==1 && d.BirthPoses==1 && d.WaitingForPose==0 && d.UnitFog==.25f && d.UnitFogWrites==1 && d.LocalSteps==0 && Dispatch(d,tick,d.Input("TimeControlCommand",0,101)),
                    "spawn and movement received before guest pause");
            }
            Wait(()=>session.TimeState.Version==3 && d.Paused && !session.AligningPause,tick);
            ulong stopped=launch.CompletedTick;
            Check(stopped>0 && d.SavedSpeed==951 && d.SavedLast==953 && d.Enemy && d.EnemyHp==100 &&
                d.Position==83 && (host?d.MarchSteps==(Driver.UseLocalHooks?6:5) &&
                    d.Reached.SequenceEqual(Driver.UseLocalHooks?new[]{13f,83f}:new[]{83f}):
                    d.MarchSteps==0 && d.Reached.Count==0),"paused at host tick "+stopped);
            if(!host)
            {
                var attack=d.Input("UnitCommands.UnitAttackCommand",42,1);
                attack.Target=71;
                Check(Dispatch(d,tick,attack),"guest attacks while paused through native command");
                Wait(()=>d.Seen==1,tick);
                Check(launch.CompletedTick==stopped && d.EnemyHp==100 && d.Applied==0 &&
                    Dispatch(d,tick,d.Input("TimeControlCommand",0,102)),"receipt precedes damage, then guest resumes");
            }
            Wait(()=>session.TimeState.Version==4 && !d.Paused && d.EnemyHp==75,tick);
            if(!host)Check(Dispatch(d,tick,d.Input("TimeControlCommand",0,101)),"guest acknowledges damage through second pause");
            Wait(()=>session.TimeState.Version==5 && d.Paused && !session.AligningPause,tick);
            Check(host?d.Discovered==1 && d.UnitScans==2 && d.SpawnReads>1 && d.OrderReadsUnits>d.UnitScans:
                d.Discovered==0 && d.UnitScans==0 && d.OrderReadsUnits==0,"persistent enemy discovered only from the host unit query");
            Check((host?d.UnitFogWrites==0 && d.TransformWrites==0 && d.BarWrites==0 && d.HealthWrites==0 && d.MatrixCount==0:
                d.UnitFogWrites==1 && d.UnitFogSetters==1 && d.TransformSetters==1 && d.TransformWrites>0 && d.MatrixCount==d.TransformWrites &&
                d.SpawnReads>1 && d.SpawnItems[0]==d.EnemyToken &&
                d.HealthSetters==1 && d.HealthWrites==3 && d.OpeningTimer==7.25f && d.Hp==40 &&
                !d.TransformReady && d.BarSetters==1 && d.BarWrites>0 && d.BarValues[71]==.6f && d.BarValues[42]==.32f) &&
                d.TimeChanges==5 && d.TimeSetters==1 && d.SavedSpeed==951 && d.SavedLast==953 &&
                launch.CompletedTick>stopped && d.EnemyHp==75 && RootDispatch.Active.Presentations>0 &&
                RootDispatch.Active.Simulations==(int)d.LocalSteps && (host? d.Applied==1 && d.LocalSteps==launch.CompletedTick :
                d.Applied==0 && d.LocalSteps==0),"host applied damage once at tick "+launch.CompletedTick);
            if(host)
            {
                d.Dead=true;
                Wait(()=>d.Applied==2,tick);
                Check(!d.Enemy && d.EnemyHp==75 && d.UnitScans==3 && d.GoneChecks==1,
                    "guest command after reliable death from the host query");
                // Keep the transport alive through the guest's last receipt.
                // A local commit alone cannot prove delivery to another process.
                Check(guest.WaitForExit(8000) && guest.ExitCode==0,"guest verified the final receipt before host exit");
            }
            else
            {
                Wait(()=>d.Removals==1,tick);
                var stale=d.Input("UnitCommands.UnitAttackCommand",42);
                stale.Target=71;
                Check(!Dispatch(d,tick,stale) && d.Seen==1,"retired entity cannot be targeted through the original UI");
                Check(!d.Enemy && d.LocalSteps==0 && d.LinkedReads==3 && !d.LinkedRead && d.VisualDeletes==1 &&
                    d.VisualDestroyed && d.BarDestroyed && Dispatch(d,tick,d.Input("UnitCommands.UnitSwitchStateCommand",42,2)),
                    "guest retires replica with its original bar without simulation");
                Wait(()=>d.Seen==2,tick);
            }
        }
        catch(Exception failure){original=failure;throw;}
        finally
        {
            try
            {
                Check(d.ReleaseSchedule() && match.Closed && d.OpeningActors==null && d.IndexItems==null &&
                    d.ReadHook(NativeHookPoint.Confirm).Empty && d.DrainBlocked && d.CheckAfterHooks() &&
                    d.IndexReads>0 && Native.Pins==0 && SessionCapture.Open==0 && !Directory.Exists(transfer),
                    "released private transfer and all world handles");
            }
            catch(Exception cleanup)
            {
                if(original!=null)throw new AggregateException(original,cleanup);
                throw;
            }
        }
        // Identify just this run's generated trace. Do not scan previous
        // test directories or print the machine's full working path.
        Console.WriteLine("Fixture trace "+(host?"host":"guest")+" "+Path.GetFileName(path)+" "+
            Path.GetFileName(session.TracePath));
    }

    static void CheckUnusedLocal(bool host,string path,NativeBuild build)
    {
        // Cancel before Start. No frame hook or generation has been handed
        // to the game. The inspector and input filter still need to drain.
        var abandoned=NativeMapWorld.Prepare(host,Native.Active.Menu,path,build,null);
        var d=Native.Active;
        d.Match=abandoned;
        d.HoldDrain=true;
        if(!abandoned.Poll(0,false,true) || d.WorldBinding.Root.Value!=d.Pointer || d.Stopped!=1 ||
            !d.DrainBlocked || d.DrainAttempts!=1 || abandoned.Poll(1,false,true) || !abandoned.Closed ||
            d.StopRequests!=1 || d.DrainAttempts!=2 || Native.Pins!=0 || d.Started!=0 || d.Loads!=0)
            throw new Exception("unclaimed room released before hooks");

        // Failure after acquisition but before a match exists. A second
        // open must not overlap the first unacknowledged detach.
        Driver.FailLocalSetup=true;
        try
        {
            DeniedSchedule(()=>NativeMapWorld.Prepare(host,Native.Active.Menu,path,build,null),
                "no launch with an unfiltered local installer");
            d=Native.Active;
            if(d.DrainAttempts!=1 || d.Stopped!=1 || !d.DrainBlocked || d.WorldBinding.Root.Value!=d.Pointer)
                throw new Exception("failed setup lost world");
            d.HoldDrain=true;
            DeniedSchedule(()=>NativeMapWorld.Prepare(host,d.Menu,path,build,null),"no overlap during local release");
            if(Native.Active!=d || d.DrainAttempts!=2 || !NativeMapWorld.DrainFailedPreparation(null) ||
                d.DrainAttempts!=3 || d.StopRequests!=1 || Native.Pins!=0 || !NativeMapWorld.DrainFailedPreparation(null))
                throw new Exception("unexpected failed setup retry");
        }
        finally {Driver.FailLocalSetup=false;}
    }

    internal static void ProcessPair(string[] args)
    {
        Console.WriteLine("Runtime "+Environment.Version);
#if LOCAL_HOOKS
        Driver.UseLocalHooks=true;
#endif
        bool host=args.Length==0;
        int port=0;
        if(host)
        {
            using(var endpoint=new UdpClient(new IPEndPoint(IPAddress.Loopback,0)))
                port=((IPEndPoint)endpoint.Client.LocalEndPoint).Port;
        }
        else if(args.Length!=2 || args[0]!="guest" || !int.TryParse(args[1],out port) || port<1024 || port>65535)
            throw new ArgumentException("Expected local guest endpoint");
        string path=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            Guid.NewGuid().ToString("N"))).FullName;
        var id=TestCoopSession.FixtureBuild(path);
        using(var room=new Room(path,host?"host":"guest",id.Fingerprint))
        {
            var driver=Native.Active=new Driver(host,false,host?0UL:1UL<<40);
            if(NativeMapWorld.Prepare(host,driver.Menu,path,id,null)!=null)throw new Exception("missing port");
            driver.ParallelHud=!host;
            if(Driver.UseLocalHooks)NativeMapWorld.RegisterLocal(AcquireLocalGame);
            else NativeMapWorld.Register(AcquireGame);
            DeniedSchedule(()=>NativeMapWorld.Register(AcquireGame),"one local game integration per process");
            if(Driver.UseLocalHooks)
            {
                Driver.CheckLocalOwnership(host);
                Native.Active=driver;
                CheckUnusedLocal(host,path,id);
                driver=Native.Active=new Driver(host,false,host?0UL:1UL<<40){ParallelHud=!host};
            }
            var prepared=NativeMapWorld.Prepare(host,driver.Menu,path,id,Console.WriteLine);
            driver=Native.Active;
            driver.Match=prepared;
            driver.CheckBeforeHooks();
            if(driver.CodecChecks!=1 || driver.LoadChecks!=(host?0:1) || driver.CaptureChecks!=(host?1:0))
                throw new Exception("missing role-specific contract verification");
            driver.Match.Configure(room,(map,d)=>new LobbySelection{Map=map,Difficulty=d,Kind=LobbyEntryKind.Map,
                MapContentHash=new string(map==-119?'F':'E',64),Options=new GameStartOptions{Seed=381,EndlessHealth=EndlessHealthRule.Fixed}});
            if(host)
            {
                room.HostOnAddress(port,"127.0.0.1");
                room.Select(-117,4,0);
                var start=new ProcessStartInfo { FileName=Environment.ProcessPath,UseShellExecute=false,
                    CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true };
                start.ArgumentList.Add(typeof(TestProcessPair).Assembly.Location);
                start.ArgumentList.Add("guest");
                start.ArgumentList.Add(port.ToString());
                using(var child=Process.Start(start))
                {
                    var output=child.StandardOutput.ReadToEndAsync();
                    var errors=child.StandardError.ReadToEndAsync();
                    Exception hostError=null;
                    try { PairPlay(true,room,driver,path,child); }
                    catch(Exception e){hostError=e;}
                    // Preserve the host's original error if the guest then
                    // reports a disconnect. Only wait for this child.
                    if(!child.WaitForExit(16000))throw new TimeoutException("guest exit",hostError);
                    Console.Write(output.Result);
                    if(child.ExitCode!=0)throw new Exception("Guest failure: "+errors.Result,hostError);
                    if(hostError!=null)throw new Exception("Host failure",hostError);
                    Check(child.Id!=Environment.ProcessId,"separate local processes");
                }
                Console.WriteLine("Checks passed "+checks);
            }
            else
            {
                room.Join("127.0.0.1",port,"");
                PairPlay(false,room,driver,path);
                Console.WriteLine("Guest checks passed "+checks);
            }
        }
    }
}
