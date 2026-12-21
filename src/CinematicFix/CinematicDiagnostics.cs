using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using DnoCoop.Core;
using HarmonyLib;
using Systems.GameStateSystems;
using UI.New;
using Newtonsoft.Json;

namespace DnoCoop.GameAdapter
{
    // Passive diagnostics only. Playback, authority, callbacks and message order
    // remain owned by the existing cinematic implementation.
    public static class CinematicDiagnostics
    {
        public sealed class EventGate
        {
            sealed class Last { public string Fingerprint; public double Time; }
            readonly Dictionary<string, Last> previous = new Dictionary<string, Last>();
            public const int Limit = 2048;
            public int Count;
            public bool Admit(string channel, string fingerprint, double now, double heartbeat)
            {
                if (Count >= Limit) return false;
                Last last;
                if (previous.TryGetValue(channel, out last) && last.Fingerprint == fingerprint &&
                    (heartbeat <= 0 || now - last.Time < heartbeat)) return false;
                previous[channel] = new Last { Fingerprint = fingerprint, Time = now }; Count++; return true;
            }
        }

        // Scalar comparison happens before reflection, dictionary creation or
        // JSON. Hold only a weak owner reference so diagnostics cannot keep a
        // departed NetworkWorld/cinematic world alive.
        public sealed class StateSampler
        {
            WeakReference owner;
            ulong instance;
            int content, video;
            CinematicPhase phase;
            bool paused;
            byte speed;
            double next;
            public bool Inspect(object value, CinematicStateRecord state, double now)
            {
                bool changedOwner = owner == null || !Object.ReferenceEquals(owner.Target, value);
                bool changed = changedOwner || instance != state.Instance || content != state.Content || video != state.Video ||
                    phase != state.Phase || paused != state.Paused || speed != state.Speed;
                if (!changed && now < next) return false;
                if (changedOwner) owner = new WeakReference(value);
                instance = state.Instance; content = state.Content; video = state.Video;
                phase = state.Phase; paused = state.Paused; speed = state.Speed; next = now + 1;
                return true;
            }
        }

        static readonly EventGate gate = new EventGate();
        static readonly StateSampler captureSampler = new StateSampler();
        static readonly StateSampler applySampler = new StateSampler();
        static readonly Dictionary<string, FieldInfo> fields = new Dictionary<string, FieldInfo>();
        static string path;
        static bool hooked;
        static int failures;
        static double nextFrame;
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        static object Field(Type type, object owner, string name)
        {
            string key = type.FullName + ":" + name; FieldInfo field;
            if (!fields.TryGetValue(key, out field)) { field = type.GetField(name, Members); fields.Add(key, field); }
            return field == null ? null : field.GetValue(owner);
        }
        static object Field(object owner, string name) { return owner == null ? null : Field(owner.GetType(), owner, name); }
        static object Property(object owner, string name)
        {
            if (owner == null) return null;
            var property = owner.GetType().GetProperty(name, Members); return property == null ? null : property.GetValue(owner, null);
        }
        static Dictionary<string, object> Context()
        {
            var record = new Dictionary<string, object>();
            foreach (string name in new[] { "installed", "host", "applying", "allowed", "solo" })
                record[name] = Field(typeof(CinematicWorld), null, name);
            var current = Field(typeof(CinematicWorld), null, "current");
            record["worldBound"] = current != null; record["map"] = Field(current, "map");
            record["peerReady"] = Field(current, "peerReady"); record["readySent"] = Field(current, "readySent");
            var playback = Field(typeof(CinematicWorld), null, "playback");
            record["playback"] = playback != null;
            foreach (string name in new[] { "Id", "Map", "Phase", "Paused", "Speed", "SeekPending" }) record["playback" + name] = Field(playback, name);
            return record;
        }
        static void NativeContext(Dictionary<string, object> record)
        {
            try
            {
                var settings = GameState.Settings;
                record["nativeMap"] = settings.missionConfiguration.missionId;
                record["difficulty"] = settings.difficultyIndex;
                var scenes = settings.missionDifficultyConfiguration.cutScenesConfig;
                record["hasStartScene"] = scenes != null && scenes.startScene.Exist;
                record["hasEndScene"] = scenes != null && scenes.endScene.Exist;
                var mode = global::Options.Options.Instance.currentMissionOpenState;
                record["openState"] = mode.ToString();
                record["introEligibleByNativeMenuRule"] = mode == UI.MainMenuScripts.MissionOpenState.Menu ||
                    mode == UI.MainMenuScripts.MissionOpenState.Restart || mode == UI.MainMenuScripts.MissionOpenState.Trigger;
                record["nativeCutscenePlaying"] = GameState.UIState.cutsceneIsPlaying;
                record["nativeWinPanelOpen"] = GameState.UIState.winLosePanelOpened;
                record["viewActive"] = CutScene.InPlay;
            }
            catch (Exception error) { record["nativeStateUnavailable"] = error.GetType().Name; }
        }
        static void Write(string channel, Dictionary<string, object> record, double heartbeat)
        {
            if (String.IsNullOrEmpty(path) || failures >= 3 || gate.Count >= EventGate.Limit) return;
            string fingerprint = JsonConvert.SerializeObject(record);
            if (!gate.Admit(channel, fingerprint, DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerSecond, heartbeat)) return;
            record["action"] = channel; record["utc"] = DateTime.UtcNow;
            record["diagnosticRecord"] = gate.Count;
            if (gate.Count == EventGate.Limit) record["diagnosticLimitReached"] = true;
            try { File.AppendAllText(path, JsonConvert.SerializeObject(record) + Environment.NewLine, new UTF8Encoding(false)); }
            catch (Exception) { failures++; }
        }

        public static void Install(object plugin)
        {
            try
            {
                string directory = Field(plugin, "directory") as string;
                if (String.IsNullOrEmpty(directory)) return;
                path = Path.Combine(directory, "cinematic-diagnostics.jsonl");
                var harmony = Field(plugin, "harmony") as Harmony;
                if (hooked || harmony == null) return;
                // Reuse the existing owner, so the existing plugin shutdown also
                // removes these passive hooks. No independent Harmony lifecycle.
                harmony.Patch(AccessTools.DeclaredMethod(typeof(UIViewManager), "StartInit"),
                    new HarmonyMethod(typeof(CinematicDiagnostics), "UiStartBefore"), new HarmonyMethod(typeof(CinematicDiagnostics), "UiStartAfter"));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(UIViewManager), "ShowWinCutscene"),
                    new HarmonyMethod(typeof(CinematicDiagnostics), "WinBefore"), new HarmonyMethod(typeof(CinematicDiagnostics), "WinAfter"));
                hooked = true; Write("cinematicDiagnosticsInstalled", new Dictionary<string, object> { { "passive", true }, { "limit", EventGate.Limit } }, 0);
            }
            catch (Exception) { failures++; }
        }
        public static void UiStartBefore() { NativeEvent("nativeUiStartBefore"); }
        public static void UiStartAfter() { NativeEvent("nativeUiStartAfter"); }
        public static void WinBefore() { NativeEvent("nativeWinCutsceneBefore"); }
        public static void WinAfter() { NativeEvent("nativeWinCutsceneAfter"); }
        static void NativeEvent(string name)
        {
            try { var record = Context(); NativeContext(record); Write(name, record, 0); } catch (Exception) { failures++; }
        }
        public static bool Decision(bool result, string stage)
        {
            try { var record = Context(); record["permitted"] = result; NativeContext(record); Write(stage, record, 0); } catch (Exception) { failures++; }
            return result;
        }
        public static void Shown() { NativeEvent("cinematicShowCompleted"); }
        public static void Error(Exception error)
        {
            try { var record = Context(); record["error"] = error == null ? null : error.ToString(); Write("cinematicError", record, 0); } catch (Exception) { failures++; }
        }
        public static void Frame(object plugin, bool late)
        {
            if (late || String.IsNullOrEmpty(path) || failures >= 3 || gate.Count >= EventGate.Limit) return;
            try
            {
                double now = DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerSecond;
                if (now < nextFrame) return;
                nextFrame = now + 1;
                var record = Context(); object session = Field(plugin, "networkSession"); object menu = Field(plugin, "menuSession");
                record["networkSession"] = session != null; record["menuSession"] = menu != null;
                foreach (string name in new[] { "IsHost", "Running", "Failed", "PeerUnavailable", "WaitingForRecovery", "ClosingSession", "InCampaignNode" })
                    record[name] = Property(session, name);
                record["pendingFailure"] = Field(session, "pendingFailure"); record["menuCanPlay"] = Property(menu, "CanPlay");
                record["menuFailed"] = Property(menu, "Failed");
                Write("cinematicFrameGate", record, 0);
            }
            catch (Exception) { failures++; }
        }
        public static CinematicStateRecord Capture(CinematicStateRecord state, object owner)
        {
            State("cinematicHostCapture", state, owner); return state;
        }
        public static void Applied(object owner, CinematicStateRecord state) { State("cinematicGuestApplyReturned", state, owner); }
        static void State(string channel, CinematicStateRecord state, object owner)
        {
            try
            {
                if (state == null || String.IsNullOrEmpty(path) || failures >= 3 || gate.Count >= EventGate.Limit) return;
                double now = DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerSecond;
                var sampler = channel == "cinematicHostCapture" ? captureSampler : applySampler;
                if (!sampler.Inspect(owner, state, now)) return;
                var record = Context(); record["ownerMap"] = Field(owner, "map");
                record["instance"] = state.Instance; record["content"] = state.Content; record["phase"] = state.Phase.ToString();
                record["paused"] = state.Paused; record["speed"] = state.Speed; record["video"] = state.Video;
                // Preserve transitions without recording every 100ms revision/time.
                string fingerprint = JsonConvert.SerializeObject(record);
                double heartbeat = state.Phase == CinematicPhase.Hidden ? 0 : 10;
                if (!gate.Admit(channel, fingerprint, now, heartbeat)) return;
                record["version"] = state.Version; record["time"] = state.Time; record["duration"] = state.Duration;
                record["videoTime"] = state.VideoTime;
                var accepted = Property(Field(owner, "received"), "Current") as CinematicStateRecord;
                record["acceptedVersion"] = accepted == null ? (object)null : accepted.Version;
                record["action"] = channel; record["utc"] = DateTime.UtcNow; record["diagnosticRecord"] = gate.Count;
                if (gate.Count == EventGate.Limit) record["diagnosticLimitReached"] = true;
                try { File.AppendAllText(path, JsonConvert.SerializeObject(record) + Environment.NewLine, new UTF8Encoding(false)); } catch (Exception) { failures++; }
            }
            catch (Exception) { failures++; }
        }
    }
}
