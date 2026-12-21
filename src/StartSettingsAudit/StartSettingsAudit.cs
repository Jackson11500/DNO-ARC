using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using DnoCoop.Core;
using Components.SingletonComponents;
using Newtonsoft.Json;
using Utility;

namespace DnoCoop.GameAdapter
{
    // Passive, bounded startup evidence. Never changes settings or controls loading.
    public static class StartSettingsAudit
    {
        const int Limit = 256;
        const long ByteLimit = 2097152;
        static int count;
        static bool disabled, waitingForCapture;
        static uint epoch;
        static readonly BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        static object Field(object owner, string name) { return owner.GetType().GetField(name, Members).GetValue(owner); }
        static object Property(object owner, string name) { return owner.GetType().GetProperty(name, Members).GetValue(owner, null); }
        static void Write(string stage, Dictionary<string, object> values)
        {
            if (disabled || count >= Limit) return;
            try
            {
                string root = Environment.GetEnvironmentVariable("DNO_COOP_DIAGNOSTICS_ROOT");
                if (String.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
                string path = Path.Combine(root, "start-settings.jsonl");
                values["stage"] = stage; values["utc"] = DateTime.UtcNow; values["epoch"] = epoch;
                string line = JsonConvert.SerializeObject(values) + Environment.NewLine;
                long existing = File.Exists(path) ? new FileInfo(path).Length : 0;
                if (existing + System.Text.Encoding.UTF8.GetByteCount(line) > ByteLimit) return;
                File.AppendAllText(path, line, new System.Text.UTF8Encoding(false)); count++;
            }
            catch { disabled = true; } // A diagnostic failure must never prevent a game start.
        }
        public static void Selection(object plugin, string stage)
        {
            if (disabled || count >= Limit || plugin == null) return;
            try
            {
                bool host = (bool)Field(plugin, "interactiveHost");
                if (stage != "start" && !host) return;
                var selection = stage == "start" ? (LobbySelection)Field(plugin, "interactiveSelection") :
                    (LobbySelection)Property(Property(Field(plugin, "lobby"), "State"), "Selection");
                if (selection == null) return;
                epoch = selection.Epoch;
                if (stage == "start") waitingForCapture = false;
                Write(stage, new Dictionary<string, object> {
                    { "host", host }, { "revision", selection.Revision }, { "map", selection.Map },
                    { "difficultyIndex", selection.Difficulty }, { "kind", selection.Kind.ToString() },
                    { "options", selection.Options == null ? null : selection.Options.Freeze() }
                });
            }
            catch { } // Reflection is confined to optional diagnostics.
        }
        public static void Native(CurrentSettingsSingleton settings)
        {
            waitingForCapture = true;
            if (disabled || count >= Limit) return;
            try
            {
                var map = settings.missionConfiguration;
                var difficulty = settings.missionDifficultyConfiguration;
                Write("nativeStart", new Dictionary<string, object> {
                    { "map", map.missionId }, { "difficultyIndex", settings.difficultyIndex },
                    { "difficultyNameKey", difficulty.difficultyName }, { "difficultyOrder", map.orderOfDifficulties },
                    { "seedOverride", difficulty.mapGenerator.data.seedOverride }, { "activePerks", settings.activePerks },
                    { "endlessGrowth", settings.endlessOverride.HasValue ? (object)settings.endlessOverride.Value.waveUnitsHealthIncrease : null },
                    { "isNewGame", settings.isNewGame }
                });
            }
            catch { }
        }
        public static void Captured(SaveContainer payload)
        {
            if (!waitingForCapture) return;
            waitingForCapture = false;
            if (disabled || count >= Limit) return;
            try
            {
                Write("initialBootstrap", new Dictionary<string, object> {
                    { "map", payload.missionIndex }, { "difficultyIndex", payload.difficultyIndex },
                    { "mapSeed", payload.mapSeed }, { "activePerks", payload.activePerks },
                    { "freeBuildings", payload.freeBuildings },
                    { "endlessGrowth", payload.endlessOverrideSaveData.HasValue ? (object)payload.endlessOverrideSaveData.Value.waveUnitsHealthIncrease : null },
                    { "sandbox", payload.sandboxOverrideSaveData }
                });
            }
            catch { }
        }
    }
}
