using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using DnoCoop.Core;

namespace DnoCoop.Il2Cpp
{
    // No free-form payloads, player names, endpoint strings, exception text,
    // native addresses or paths. Each session owns one new bounded file.
    internal sealed class SessionTrace : IDisposable
    {
        const int MaxBytes=512*1024, Reserve=8192;
        readonly Stopwatch watch=Stopwatch.StartNew();
        readonly bool host;
        readonly uint epoch, revision;
        readonly int map, difficulty;
        int lines, bytes, skipped;
        // Denied UI gestures must not consume the allowance for valid
        // confirmations and receipts during the same ten-second window.
        readonly int[] samples=new int[47];
        long nextWindow=10000, phaseStart;
        FileStream stream;
        string stage="open";
        internal string Stage
        {
            get { return stage; }
            set { if(stage!=value) { stage=value; phaseStart=watch.ElapsedMilliseconds; } }
        }
        internal int Slot=-1;
        internal ulong? FrozenTick, World;
        internal ulong? PauseTick;
        internal ulong Steps;
        internal string Pair;
        internal long Commands, Rejected, Results, StatePackets, StateRecords;
        internal long TownBatches,TownRecords;
        internal long FogRegions,SkippedFog;
        internal string FileName { get; private set; }

        internal SessionTrace(string root,bool host,LobbySelection selection)
        {
            this.host=host;
            epoch=selection.Epoch;
            revision=selection.Revision;
            map=selection.Map;
            difficulty=selection.Difficulty;
            if(host) Slot=0;
            try
            {
                if(!Path.IsPathFullyQualified(root)) return;
                string dir=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
                if(dir==Path.GetPathRoot(dir) || !Directory.Exists(dir) || Linked(dir)) return;
                foreach(string part in new[]{"artifacts","il2cpp","sessions"})
                {
                    dir=Path.Combine(dir,part);
                    Directory.CreateDirectory(dir);
                    if(Linked(dir)) return;
                }
                FileName=Path.Combine(dir,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",
                    System.Globalization.CultureInfo.InvariantCulture)+"-"+(host?"host":"guest")+"-"+
                    Guid.NewGuid().ToString("N")+".jsonl");
                stream=new FileStream(FileName,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
                Mark("opening",new { map,difficulty });
            }
            catch { Dispose(); }
        }

        static bool Linked(string path)
        {
            return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;
        }

        internal void Mark(string name,object data=null)
        {
            Write(name,data,false);
            phaseStart=watch.ElapsedMilliseconds;
            Stage=name;
        }

        // Reserve independent budgets for clock and lifetime events. A burst
        // of command fragments cannot obscure a pause or a reliable deletion.
        // Keep health samples (7) separate from cast receipts (8) and births.
        internal bool Sample(int group=0)
        {
            if(stream==null) return false;
            if(watch.ElapsedMilliseconds>=nextWindow)
            {
                nextWindow=watch.ElapsedMilliseconds+10000;
                Array.Clear(samples,0,samples.Length);
            }
            if(samples[group]<12) { ++samples[group]; return true; }
            ++skipped;
            return false;
        }

        internal void Event(string name,object data)
        {
            Write(name,data,false);
        }

        internal void Failure(Exception error)
        {
            if(stream==null) return;
            try
            {
                string reason;
                switch(error.Message)
                {
                    case "对局交接中断，队伍连接已变化。":
                    case "Lobby closed or changed before world transfer":
                    case "Host changed during capture": reason="launch-party-lost";break;
                    case "对局交接中断，联机后端不可用。": reason="launch-backend-lost";break;
                    case "Native command ray changed": reason="order-ray-drift";break;
                    case "Native command ray restoration failed": reason="order-ray-restore";break;
                    case "Native order group mismatch": reason="order-group-drift";break;
                    case "Formation world changed": reason="formation-world";break;
                    case "Missing native formation":
                    case "Missing formation environment": reason="formation-missing";break;
                    case "Native enqueue construction failed": reason="order-mode-create";break;
                    case "Native enqueue readback mismatch": reason="order-mode-readback";break;
                    case "Guest actor binding changed": reason="guest-actors-drift";break;
                    case "Outside guest actor binding": reason="guest-actors-window";break;
                    case "Guest advanced before launch": reason="guest-early-step";break;
                    case "Guest launch schema mismatch": reason="guest-schema-mismatch";break;
                    case "Conflicting guest frame": reason="guest-frame-conflict";break;
                    case "Guest frame timeout": reason="guest-frame-timeout";break;
                    case "World driver unavailable": reason="guard-lost";break;
                    case "World changed while waiting for the party": reason="frozen-drift";break;
                    case "Host revision changed after generation": reason="host-revision-drift";break;
                    case "Invalid world or frozen tick": reason="wrong-frame";break;
                    case "Lost world ownership": reason="world-or-step-changed";break;
                    case "Captured actor changed during encoding": reason="capture-encoded-drift";break;
                    case "Frozen host capture: invalid opening reference":
                    case "Frozen host capture: missing opening entity": reason="capture-directory";break;
                    case "Frozen host capture: invalid or duplicate local entity":
                    case "Frozen host capture: invalid or duplicate save reference":
                    case "Frozen host capture: mapping changed during capture": reason="capture-mapping";break;
                    case "Frozen host capture: opening actor changed after capture": reason="capture-generation";break;
                    case "Frozen host capture: not at a frozen job boundary": reason="capture-unfrozen";break;
                    case "Capture contract unavailable": reason="capture-disabled";break;
                    case "Replica fence lost": reason="replica-fence-lost";break;
                    case "Unverified ECS state pointer": reason="replica-state-type";break;
                    case "Unmanaged ECS identity changed": reason="replica-state-identity";break;
                    case "Unmanaged ECS access failed": reason="replica-state-call";break;
                    case "Unmanaged ECS write ignored": reason="replica-state-write";break;
                    case "Replica access changed during handoff": reason="replica-access";break;
                    case "Invalid native launch transition": reason="launch-transition";break;
                    case "Native world replaced": reason="world-replaced";break;
                    case "Foreign entity manager": reason="foreign-manager";break;
                    case "Native launch schema changed": reason="schema-drift";break;
                    case "Incomplete verified map construction": reason="incomplete-map";break;
                    case "Missing or mistyped binary world reference": reason="map-link-type";break;
                    case "Invalid binary world reference": reason="map-link";break;
                    case "Frozen explored grid differs from world": reason="map-fog";break;
                    case "Frozen unit differs from world": reason="map-unit-state";break;
                    case "Invalid frozen unit roster": reason="map-unit-roster";break;
                    case "Invalid opening entity binding": reason="opening-binding";break;
                    case "Outside replica mapping window": reason="opening-window";break;
                    case "Missing loaded entity": reason="opening-missing";break;
                    case "Missing opening component": reason="opening-component";break;
                    case "ECS component invocation failed": reason=stage=="ui-input"?"input-read":
                        stage=="motion" || stage=="unit-lifecycle" || stage=="orders" || stage=="pause-frame"?
                            "combat-read":"opening-read";break;
                    case "Disbanded unit still bound": reason="disband-binding";break;
                    case "Missing disband resident": reason="disband-resident";break;
                    case "Disband population mismatch": reason="disband-population";break;
                    case "Unknown native defense state": reason="defense-state";break;
                    case "Invalid defense revision": reason="defense-revision";break;
                    case "Defense readback mismatch": reason="defense-readback";break;
                    case "Replica transform readback mismatch": reason="transform-readback";break;
                    case "Invalid combat unit root": reason="combat-root";break;
                    case "Unexpected command component type":
                    case "Unexpected command target type": reason="input-component-type";break;
                    case "Conflicting local entity token": reason="local-entity-conflict";break;
                    case "Command world changed": reason="input-world-drift";break;
                    case "Invalid resource display": reason="stock-display";break;
                    case "Missing native stock": reason="stock-component";break;
                    case "Invalid population display": reason="population-display";break;
                    case "Native population binding changed": reason="population-binding";break;
                    case "Native stock binding changed": reason="stock-binding";break;
                    case "Invalid frozen order": reason="map-order";break;
                    case "Opening queue target changed": reason="opening-queue-target";break;
                    case "Missing crew holder birth": reason="crew-birth";break;
                    case "Crew birth timeout": reason="crew-birth-timeout";break;
                    case "Incomplete crew outcome": reason="crew-outcome";break;
                    case "Native crew changed": reason="crew-native";break;
                    case "Unreleased unit crew": reason="crew-retirement";break;
                    case "Invalid town crew": reason="town-crew";break;
                    case "Invalid frozen crew": reason="map-crew";break;
                    case "Opening crew mismatch": reason="opening-crew";break;
                    case "Opening queue mismatch": reason="opening-queue";break;
                    case "Opening display changed": reason="opening-display";break;
                    case "Invalid native health bar": reason=stage=="copy-baseline"?"opening-bar":"unit-bar";break;
                    case "Lost replica retirement boundary": reason="unit-retire-boundary";break;
                    case "Invalid replica retirement root": reason="unit-retire-root";break;
                    case "Invalid replica retirement group": reason="unit-retire-group";break;
                    case "Replica health bar still live": reason="unit-retire-bar-live";break;
                    case "Replica retirement not confirmed": reason="unit-retire-live";break;
                    case "Retired unit still bound": reason="unit-retire-bound";break;
                    case "Unstable unit discovery": reason="unit-query-changed";break;
                    case "Invalid host retirement": reason="unit-retirement-stale";break;
                    case "Invalid host unit registration": reason="unit-registration";break;
                    case "Incomplete host unit": reason="unit-incomplete";break;
                    case "Retired unit reappeared": reason="unit-reused";break;
                    case "Unit discovery backlog": reason="unit-query-limit";break;
                    case "Invalid local construction": reason="construction-root";break;
                    case "Invalid construction display": reason="construction-display";break;
                    case "Invalid construction registration": reason="construction-registration";break;
                    case "Invalid replica unit index": reason="unit-index";break;
                    case "Missing replica unit health": reason="unit-health-missing";break;
                    case "Invalid replica unit health": reason="unit-health-invalid";break;
                    case "Replica unit health readback mismatch": reason="unit-health-readback";break;
                    case "Replica health bar readback mismatch": reason="bar-readback";break;
                    case "Missing opening building view": reason="opening-building-view";break;
                    case "Unexpected new map spells": reason="opening-spells";break;
                    case "Opening registration mismatch": reason="opening-registration";break;
                    case "Opening index mismatch": reason="opening-index";break;
                    case "Opening entity kind changed": reason="opening-kind";break;
                    case "Parented opening entity": reason="opening-parent";break;
                    case "Opening entity faction changed": reason="opening-faction";break;
                    case "Opening entity prefab changed": reason="opening-prefab";break;
                    case "Invalid frozen building": reason="map-building";break;
                    case "Missing frozen buildings": reason="map-building-directory";break;
                    case "Unknown opening building": reason="building-catalog";break;
                    case "Unsupported or out-of-order infantry spawn": reason="infantry-spawn";break;
                    case "Frozen building differs from world": reason="map-building-state";break;
                    case "Opening building changed": reason="building-drift";break;
                    case "Frozen unit position changed": reason="unit-position-drift";break;
                    case "Frozen unit health changed": reason="unit-health-drift";break;
                    case "Rebuilt map differs from verified world": reason="map-writeback";break;
                    case "Unsupported world override": reason="map-override";break;
                    case "Unsupported world text": reason="map-text";break;
                    case "Native grid copy failed": reason="map-grid-copy";break;
                    case "Inconsistent map grid dimensions": reason="map-grid-size";break;
                    case "Missing native loader array": reason="map-loader-array";break;
                    case "Invalid typed world record": reason="map-record";break;
                    case "Native scheduling fence unavailable": reason="scheduler-unavailable";break;
                    case "Stale combat component": reason="stale-combat-entity";break;
                    case "Missing combat component": reason="missing-combat-component";break;
                    case "Non-finite combat value": reason="invalid-combat-number";break;
                    case "Native attack construction failed": reason="native-attack-failed";break;
                    case "Native movement readback mismatch": reason="movement-readback";break;
                    case "Native movement construction failed": reason="movement-create";break;
                    case "Native attack readback mismatch": reason="attack-readback";break;
                    case "Native point construction failed": reason="ground-construction";break;
                    case "Native point readback mismatch": reason="ground-readback";break;
                    case "Unit changed without reliable retirement": reason="unit-replaced";break;
                    case "Unregistered unit capture": reason="unknown-actor";break;
                    case "Construction preview changed": reason="placement-changed";break;
                    case "Construction preview contract": reason="placement-contract";break;
                    case "Unbound actor clock": reason="actor-clock";break;
                    case "Invalid actor presentation": reason="actor-presentation";break;
                    case "Invalid unit fog": reason="unit-fog";break;
                    case "Unit fog readback mismatch": reason="unit-fog-readback";break;
                    case "Missing enemy visibility": reason="missing-fog";break;
                    case "Pause frame mismatch": reason="pause-mismatch";break;
                    case "Invalid pause envelope": reason="pause-envelope";break;
                    case "Invalid pause receipt": reason="pause-receipt";break;
                    case "Incomplete pause roster": reason="pause-roster";break;
                    case "Invalid paused actor": reason="pause-actor";break;
                    case "Pause acknowledgement timeout": reason="pause-timeout";break;
                    case "Construction quote changed stock": reason="site-quote";break;
                    case "Town balance mismatch": reason="stock-mismatch";break;
                    case "Unknown opening farm": reason="farm-catalog";break;
                    case "Invalid farm field": reason="farm-record";break;
                    case "Farm entity mismatch": reason="farm-entity";break;
                    case "Farm layout mismatch": reason="farm-layout";break;
                    case "Tower entity mismatch": reason="tower-entity";break;
                    case "Wall entity mismatch": reason="wall-entity";break;
                    case "Native buffer mismatch": reason="native-buffer";break;
                    case "Invalid frozen wall":
                    case "Missing frozen walls": reason="map-wall";break;
                    case "Wall link mismatch": reason="wall-link";break;
                    case "Upgrade replacement mismatch": reason="upgrade-replacement";break;
                    case "Upgrade settlement mismatch": reason="upgrade-settlement";break;
                    case "Building entity mismatch": reason="building-entity";break;
                    case "Building control mismatch": reason="building-control-mismatch";break;
                    case "Invalid town revision": reason="town-revision";break;
                    case "Construction still alive": reason="construction-live";break;
                    case "Construction index missing":
                    case "Construction index changed":
                    case "Invalid construction index":
                    case "Invalid construction page": reason="construction-index";break;
                    case "Changed construction retirement": reason="construction-retire";break;
                    case "Construction pause lost": reason="construction-pause";break;
                    case "Ambiguous town settlement": reason="town-settlement";break;
                    case "Town delivery timeout": reason="town-timeout";break;
                    case "Host fog system changed": reason="host-fog-system";break;
                    case "Invalid native fog buffer": reason="fog-buffer";break;
                    case "Replica fog system changed": reason="fog-system";break;
                    case "Native fog upload failed": reason="fog-upload";break;
                    case "Invalid native fog grid": reason="fog-grid";break;
                    case "Invalid native fog dependency": reason="fog-dependency";break;
                    case "Native fog copy failed": reason="fog-copy";break;
                    case "Duplicate opening fog source": reason="fog-source";break;
                    case "Frozen visibility changed": reason="fog-drift";break;
                    case "Visibility display mismatch": reason="fog-display";break;
                    case "Invalid visibility update": reason="fog-update";break;
                    case "Unbound construction": reason="construction-unbound";break;
                    case "Removal not confirmed": reason="removal-unconfirmed";break;
                    case "Unit binding changed during handoff": reason="unit-binding-changed";break;
                    case "Missing party infantry acknowledgement": reason="spawn-ack-timeout";break;
                    case "Missing or stale world receipt": reason="receipt-mismatch";break;
                    case "Invalid replica lifecycle transition": reason="replica-transition";break;
                    case "Selection changed": reason="selection-drift";break;
                    case "Pickup queue mismatch": reason="pickup-queue";break;
                    case "Ray entity mismatch": reason="ray-entity";break;
                    case "Invalid spell visual": reason="spell-visual";break;
                    case "Spell settlement mismatch": reason="spell-settle";break;
                    case "Market quote mismatch": reason="market-quote";break;
                    case "Market settlement mismatch": reason="market-settle";break;
                    case "Invalid skill receipt": reason="skill-receipt";break;
                    case "Invalid skill revision": reason="skill-revision";break;
                    case "Invalid session time": reason="map-time";break;
                    case "Unexpected guest running entity":
                    case "Unexpected guest structural change": reason="guest-run-drift";break;
                    case "Guest scene activation": reason="game-scene-inactive";break;
                    case "Guest scene index": case "Guest scene mode": case "Guest scene world":
                    case "Guest scene duplicate": reason="game-scene-target";break;
                    case "Guest scene concurrent": case "Guest scene unowned": case "Guest scene replaced":
                    case "Guest scene entity": case "Guest scene changed": reason="game-scene-request";break;
                    case "Guest scene manager": case "Guest scene binding": case "Guest scene drift":
                        reason="game-scene-owner";break;
                    case "Invalid replica loader window": reason="loader-window";break;
                    case "Native replica load: request detached": reason="loader-request-detached";break;
                    case "Native replica load: foreign load request": reason="loader-request-payload";break;
                    case "Native replica load: foreign scene request": reason="loader-request-scene";break;
                    case "Native replica load: request changed during readback": reason="loader-request-drift";break;
                    case "Native replica load: game loader scene replaced": reason="loader-scene-replaced";break;
                    case "Native replica load: foreign or repeated scene request": reason="loader-scene-repeated";break;
                    case "Native replica load: game loader scene not active": reason="loader-scene-inactive";break;
                    case "Native replica load: scene changed on activation":
                    case "Native replica load: changed scene owner": reason="loader-scene-owner";break;
                    case "Selected must be an enableable tag":
                    case "Missing Selected tag": reason="unit-selection-contract";break;
                    case "Host command selection changed":
                    case "Native queue selection mismatch":
                    case "Native queue selection changed": reason="unit-selection-drift";break;
                    case "Host selection restore failed": reason="unit-selection-restore";break;
                    case "Native queue scope changed": reason="unit-job-scope";break;
                    case "Native queue result mismatch": reason="unit-job-result";break;
                    case "Native clock binding changed": reason="native-clock-binding";break;
                    case "Skill clock drift": reason="skill-clock";break;
                    case "Auto heal readback mismatch": reason="skill-readback";break;
                    case "Invalid native skill bit": reason="skill-mask";break;
                    case "Invalid heal receipt": reason="heal-receipt";break;
                    case "Native heal readback mismatch": reason="heal-readback";break;
                    case "Native heal construction failed": reason="heal-create";break;
                    case "World generation changed": reason="file-changed";break;
                    default:
                        reason=error is TimeoutException ? "timeout" : error is InvalidDataException ?
                            "invalid-data" : error is IOException ? "io" : "operation-failed";
                        if(error is InvalidDataException)
                            foreach(string name in NativeSaveFacts.RequiredArrays)
                                if(error.Message=="Frozen host capture: missing loader array "+name)
                                {reason="capture-missing-"+name;break;}
                        break;
                }
                var method=error.TargetSite;
                string site=method!=null && method.DeclaringType!=null &&
                    method.DeclaringType.Assembly==typeof(SessionTrace).Assembly ?
                    method.DeclaringType.Name+"."+method.Name : null;
                Write("failure",new { reason, type=error.GetType().Name, hr=error.HResult, site,
                    inner=error.InnerException==null ? null : error.InnerException.GetType().Name },true);
            }
            catch { }
        }

        void Write(string name,object data,bool terminal)
        {
            if(stream==null || (!terminal && bytes>=MaxBytes-Reserve)) return;
            try
            {
                long elapsed=watch.ElapsedMilliseconds;
                string json=JsonSerializer.Serialize(new {
                    utc=DateTime.UtcNow, line=lines+1, elapsedMs=elapsed, stageMs=elapsed-phaseStart,
                    role=host?"host":"guest", slot=Slot, epoch, revision, pair=Pair,
                    world=World, frozenTick=FrozenTick, pauseTick=PauseTick, localSteps=Steps, stage=Stage, action=name, data
                },(JsonSerializerOptions)null);
                byte[] line=Encoding.UTF8.GetBytes(json+"\n");
                if(line.Length>2048 || bytes+line.Length>MaxBytes-(terminal?0:Reserve)) return;
                stream.Write(line,0,line.Length);
                stream.Flush();
                bytes+=line.Length;
                ++lines;
            }
            catch { Dispose(); }
        }

        internal void Summary(BattleUnits units,bool final)
        {
            Write(final?"closed":"battle-summary",new {
                commands=Commands, rejected=Rejected, results=Results, incomingStatePackets=StatePackets,
                incomingStates=StateRecords, sampledOut=skipped, births=units==null?0:units.Births,
                retirements=units==null?0:units.Retirements, spawnAcks=units==null?0:units.Acks,
                captured=units==null?0:units.Captured, displayed=units==null?0:units.Displayed,
                barUpdates=units==null?0:units.BarUpdates,
                healthDrops=units==null?0:units.HealthDrops, healthGains=units==null?0:units.HealthGains,
                townBatches=TownBatches, townRecords=TownRecords,
                fogRegions=FogRegions, skippedFog=SkippedFog
            },final);
        }

        public void Dispose()
        {
            var file=stream;
            stream=null;
            if(file!=null) try { file.Dispose(); } catch { }
        }
    }
}
