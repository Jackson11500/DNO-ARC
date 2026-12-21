using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using DnoCoop.Core;

namespace DnoCoop.Il2Cpp
{
    // No paths, title, raw checkpoint data or authorization to load.
    // null means no independent comparison was supplied by the caller.
    public sealed class CheckpointSummary
    {
        public uint SavedEpoch { get; internal set; }
        public int Map { get; internal set; }
        public int Difficulty { get; internal set; }
        public int SaveVersion { get; internal set; }
        public byte Speed { get; internal set; }
        public byte LastSpeed { get; internal set; }
        public bool? SchemaAndContentMatch { get; internal set; }
        public bool? TargetMatch { get; internal set; }
        public bool? MapContentMatch { get; internal set; }
    }

    // Read-only p103 preflight. No recovery, writes, native decoder,
    // BinaryFormatter, dynamic type dispatch or staging into a running world.
    public static class CheckpointReader
    {
        static readonly string[] Files = { "world.json", "world.json.replica.json", "native.save", "native.save.dat" };
        const string Manifest = "checkpoint.json";

        // expected describes a proposed destination epoch (CheckpointStorage.Read),
        // not the source world. An old built-in map's optional MapContentHash
        // defaults to zeros; do not confuse it with a new lobby catalog hash.
        public static CheckpointSummary Inspect(string directory, SessionManifest expected = null,
            string mapContentHash = null)
        {
            if (string.IsNullOrEmpty(directory) || !Path.IsPathFullyQualified(directory))
                throw new InvalidDataException("Expected absolute checkpoint directory");
            directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            string name = Path.GetFileName(directory);
            if (!name.StartsWith("checkpoint-", StringComparison.Ordinal) || name.Length == "checkpoint-".Length)
                throw new InvalidDataException("Uncommitted checkpoint directory");
            RejectLink(directory);
            if (expected != null)
            {
                LobbyWire.CheckHash(expected.SchemaHash);
                LobbyWire.CheckHash(expected.ContentHash);
            }
            if (mapContentHash != null) LobbyWire.CheckHash(mapContentHash);
            try
            {
                using (var input = Open(directory, Manifest, 16384))
                using (var document = JsonDocument.Parse(input, new JsonDocumentOptions { MaxDepth = 5 }))
                {
                    var root = document.RootElement;
                    var saved = new SessionManifest();
                    var summary = Metadata(root, saved, expected, mapContentHash);
                    var files = Get(root, "Files");
                    if (files.GetArrayLength() != Files.Length) throw new InvalidDataException("Checkpoint file count");
                    var streams = new FileStream[Files.Length];
                    try
                    {
                        foreach (var record in files.EnumerateArray())
                        {
                            if (FieldCount(record) != 3) throw new InvalidDataException("Checkpoint file record");
                            int slot = Array.IndexOf(Files, Text(record, "Name"));
                            if (slot < 0 || streams[slot] != null)
                                throw new InvalidDataException("Unknown or duplicate checkpoint file");
                            int size = Get(record, "Bytes").GetInt32();
                            string hash = Hash(record, "Sha256");
                            // Use only our known local names, never a manifest path.
                            var stream = streams[slot] = Open(directory, Files[slot], BootstrapWire.MaxFileBytes);
                            if (stream.Length != size || BootstrapWire.Hash(stream) != hash)
                                throw new InvalidDataException("Checkpoint payload size or hash mismatch");
                            if (slot == 0) saved.BootstrapHash = hash;
                            if (slot == 1) saved.ReplicaHash = hash;
                        }
                        // Files 2 and 3 are opaque. Never parse their contents.
                        summary.SaveVersion = WorldFiles.InspectCheckpointPair(streams[0], streams[1], saved, InspectSections);
                        return summary;
                    }
                    finally
                    {
                        foreach (var stream in streams) if (stream != null) stream.Dispose();
                    }
                }
            }
            catch (JsonException ex) { throw new InvalidDataException("Malformed checkpoint JSON", ex); }
            catch (InvalidOperationException ex) { throw new InvalidDataException("Invalid checkpoint type", ex); }
            catch (FormatException ex) { throw new InvalidDataException("Invalid checkpoint value", ex); }
        }

        internal static CheckpointSummary Metadata(JsonElement root, SessionManifest saved, SessionManifest expected,
            string mapContentHash)
        {
            JsonElement map;
            bool hasMap = root.TryGetProperty("MapContentHash", out map);
            if (FieldCount(root) != (hasMap ? 18 : 17) || Get(root, "Format").GetInt32() != 1 ||
                Get(root, "Protocol").GetInt32() != 103) throw new InvalidDataException("Unknown checkpoint format");
            string title = Text(root, "Title");
            if (title.Length == 0 || title.Length > 64) throw new InvalidDataException("Invalid checkpoint title");
            foreach (char c in title) if (char.IsControl(c)) throw new InvalidDataException("Invalid checkpoint title");
            DateTimeOffset written;
            if (!DateTimeOffset.TryParseExact(Text(root, "CreatedUtc"), "o", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out written) || written.Offset != TimeSpan.Zero)
                throw new InvalidDataException("Invalid checkpoint timestamp");
            saved.Epoch = Get(root, "SavedEpoch").GetUInt32();
            saved.Map = Get(root, "Map").GetInt32();
            saved.Difficulty = Get(root, "Difficulty").GetInt32();
            float elapsed = Get(root, "Elapsed").GetSingle();
            if (saved.Epoch == 0 || saved.Difficulty < 0 || saved.Difficulty > 64 || !float.IsFinite(elapsed) ||
                elapsed < 0 || Get(root, "Population").GetInt32() < 0 || Get(root, "Army").GetInt32() < 0)
                throw new InvalidDataException("Invalid checkpoint metadata");
            var time = new SessionTimeState {
                Version = 1, Speed = Get(root, "Speed").GetByte(), LastSpeed = Get(root, "LastSpeed").GetByte()
            };
            time.Validate();
            // Compatibility since 1.1.4 checks the schema and content, not
            // equality with the currently installed game or adapter binary.
            Hash(root, "GameHash");
            Hash(root, "AdapterHash");
            saved.SchemaHash = Hash(root, "SchemaHash");
            saved.ContentHash = Hash(root, "ContentHash");
            string mapHash = hasMap ? Hash(root, "MapContentHash") : new string('0', 64);
            var summary = new CheckpointSummary {
                SavedEpoch = saved.Epoch, Map = saved.Map, Difficulty = saved.Difficulty,
                Speed = time.Speed, LastSpeed = time.LastSpeed
            };
            if (expected != null)
            {
                summary.SchemaAndContentMatch = saved.SchemaHash == expected.SchemaHash &&
                    saved.ContentHash == expected.ContentHash;
                summary.TargetMatch = saved.Map == expected.Map && saved.Difficulty == expected.Difficulty &&
                    expected.Epoch > saved.Epoch;
            }
            if (mapContentHash != null) summary.MapContentMatch = mapHash == mapContentHash;
            return summary;
        }

        static void RejectLink(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked checkpoint entry");
        }

        static FileStream Open(string directory, string name, int limit)
        {
            string path = Path.Combine(directory, name);
            RejectLink(path);
            var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                if (input.Length < 1 || input.Length > limit) throw new InvalidDataException("Checkpoint size limit");
                return input;
            }
            catch { input.Dispose(); throw; }
        }

        static int FieldCount(JsonElement obj)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in obj.EnumerateObject())
                if (!seen.Add(p.Name)) throw new InvalidDataException("Duplicate checkpoint field");
            return seen.Count;
        }

        static JsonElement Get(JsonElement obj, string key)
        {
            JsonElement value;
            if (!obj.TryGetProperty(key, out value)) throw new InvalidDataException("Missing checkpoint field");
            return value;
        }

        static string Text(JsonElement obj, string key)
        {
            string value = Get(obj, key).GetString();
            if (value == null) throw new InvalidDataException("Null checkpoint text");
            return value;
        }

        static string Hash(JsonElement obj, string key)
        {
            string value = Text(obj, key);
            if (value.Length != 64) throw new InvalidDataException("Checkpoint hash length");
            foreach (char c in value) if (!char.IsAsciiHexDigit(c)) throw new InvalidDataException("Invalid checkpoint hash");
            return value;
        }

        // Inspect only the bounded framing of the embedded p103 sections.
        // No spell, command, campaign or game objects are reconstructed.
        static byte[] Section(JsonElement root, string key, uint magic, int min, int max)
        {
            string text = Text(root, key);
            if (text.Length > 4 * ((max + 2) / 3)) throw new InvalidDataException("Section length limit");
            byte[] bytes = Convert.FromBase64String(text);
            if (bytes.Length < min || bytes.Length > max || BitConverter.ToUInt32(bytes, 0) != magic)
                throw new InvalidDataException("Unknown or truncated checkpoint section");
            return bytes;
        }

        static int Count(byte[] bytes, int offset, int limit)
        {
            if (offset > bytes.Length - 4) throw new InvalidDataException("Truncated section count");
            int count = BitConverter.ToInt32(bytes, offset);
            if (count < 0 || count > limit) throw new InvalidDataException("Section count limit");
            return count;
        }

        static void InspectSections(JsonElement root, int format, int pickables)
        {
            if (format >= 3)
            {
                // SPL1. One owner byte, four counts, variable object records,
                // followed by fixed-size summons, summon points and effects.
                var b = Section(root, "Spells", 827346003u, 21, SpellCheckpoint.MaxBytes);
                const int max = SpellCheckpoint.MaxRecords;
                int objects = Count(b, 5, max), summons = Count(b, 9, max);
                int points = Count(b, 13, max), effects = Count(b, 17, max);
                if (objects + summons + points + effects > max) throw new InvalidDataException("Spell count limit");
                int pos = 21;
                for (int i = 0; i < objects; ++i)
                {
                    if (pos > b.Length - 77) throw new InvalidDataException("Truncated spell record");
                    var flags = (SavedSpellFlags)b[pos + 4];
                    pos += 77;
                    if ((flags & SavedSpellFlags.Delay) != 0) pos += 16;
                    if ((flags & SavedSpellFlags.Ray) != 0) pos += 9;
                    if ((flags & SavedSpellFlags.Meteor) != 0) pos += 30;
                }
                if (pos + 24 * summons + 16 * points + 35 * effects != b.Length)
                    throw new InvalidDataException("Spell section length");
            }
            if (format >= 4)
            {
                // CMD1. Check the save-array relationship and bounded queue sizes.
                var b = Section(root, "Commands", 826559811u, 12, CommandCheckpoint.MaxBytes);
                if (Count(b, 4, CommandCheckpoint.MaxPickables) != pickables)
                    throw new InvalidDataException("Saved pickup count mismatch");
                int units = Count(b, 8, CommandCheckpoint.MaxUnits), pos = 12, orders = 0;
                for (int i = 0; i < units; ++i)
                {
                    int n = Count(b, pos + 5, CommandCheckpoint.MaxOrdersPerUnit);
                    if ((orders += n) > CommandCheckpoint.MaxOrders || b[pos + 4] > 1)
                        throw new InvalidDataException("Invalid command queue");
                    pos += 9 + 30 * n;
                }
                if (pos != b.Length) throw new InvalidDataException("Command section length");
            }
            if (format >= 5)
            {
                // CPG1. Version, 64 ASCII hash bytes and three counted arrays.
                var b = Section(root, "Campaign", 826757187u, 82, CampaignProgress.MaxBytes);
                if (BitConverter.ToUInt16(b, 4) != 1) throw new InvalidDataException("Campaign version");
                LobbyWire.CheckHash(Encoding.ASCII.GetString(b, 6, 64));
                int pos = 70;
                pos += 4 + 4 * Count(b, pos, CampaignProgress.MaxLinks);
                pos += 4 + 4 * Count(b, pos, CampaignProgress.MaxLinks);
                pos += 4 + 5 * Count(b, pos, CampaignProgress.MaxCompletions);
                if (pos != b.Length) throw new InvalidDataException("Campaign section length");
            }
        }
    }
}
