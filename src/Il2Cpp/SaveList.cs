using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using DnoCoop.Core;

namespace DnoCoop.Il2Cpp
{
    // A local read-only index. Never read the payloads here and never use
    // these display strings to identify or authorize a checkpoint load.
    internal static class SaveList
    {
        const int Limit = 1024;
        static readonly string[] Payloads = { "world.json", "world.json.replica.json", "native.save", "native.save.dat" };

        internal static string[] Read(string gameDirectory)
        {
            var rows = new List<KeyValuePair<DateTimeOffset, string>>();
            try
            {
                if (string.IsNullOrWhiteSpace(gameDirectory) || !Path.IsPathFullyQualified(gameDirectory) ||
                    Linked(gameDirectory) || Linked(Path.Combine(gameDirectory, "DnoCoop.Steam.ini")))
                    return Array.Empty<string>();
                string root = Doorstop.Entrypoint.ReadDataRoot(gameDirectory);
                if (string.IsNullOrEmpty(root) || Linked(root)) return Array.Empty<string>();
                foreach (string part in new[] { "profiles", "cooperative", "coop-saves" })
                {
                    root = Path.Combine(root, part);
                    if (Linked(root)) return Array.Empty<string>();
                }

                // p103 commits use UTC-sortable directory names. Retain the
                // same bounded candidate window even in a very large profile.
                var candidates = new SortedSet<string>(StringComparer.Ordinal);
                foreach (string path in Directory.EnumerateDirectories(root, "checkpoint-*", SearchOption.TopDirectoryOnly))
                {
                    if (Path.GetFileName(path).Length <= "checkpoint-".Length) continue;
                    candidates.Add(path);
                    if (candidates.Count > Limit) candidates.Remove(candidates.Min);
                }
                foreach (string path in candidates)
                {
                    try { Add(rows, path); }
                    catch (Exception) { } // A locked or damaged entry cannot hide the others.
                }
            }
            catch (Exception) { } // Missing, disabled or inaccessible local profile.
            rows.Sort((a, b) => {
                int order = b.Key.CompareTo(a.Key);
                return order != 0 ? order : StringComparer.Ordinal.Compare(a.Value, b.Value);
            });
            return rows.ConvertAll(row => row.Value).ToArray();
        }

        static bool Linked(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }

        static void Add(List<KeyValuePair<DateTimeOffset, string>> rows, string directory)
        {
            string path = Path.Combine(directory, "checkpoint.json");
            if (Linked(directory) || Linked(path)) return;
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length <= 0 || stream.Length > 16384) return;
                using (var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 5 }))
                {
                    var root = doc.RootElement;
                    var meta = CheckpointReader.Metadata(root, new SessionManifest(), null, null);
                    var records = root.GetProperty("Files");
                    if (records.GetArrayLength() != Payloads.Length) return;
                    int seen = 0;
                    foreach (var record in records.EnumerateArray())
                    {
                        int fields = 0;
                        foreach (var field in record.EnumerateObject()) ++fields;
                        if (fields != 3) return;
                        int slot = Array.IndexOf(Payloads, record.GetProperty("Name").GetString());
                        if (slot < 0 || (seen & (1 << slot)) != 0) return;
                        seen |= 1 << slot;
                        string hash = record.GetProperty("Sha256").GetString();
                        if (hash == null || hash.Length != 64) return;
                        foreach (char c in hash) if (!char.IsAsciiHexDigit(c)) return;
                        int size = record.GetProperty("Bytes").GetInt32();
                        var file = new FileInfo(Path.Combine(directory, Payloads[slot]));
                        if (size <= 0 || size > BootstrapWire.MaxFileBytes || !file.Exists ||
                            (file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length != size) return;
                    }
                    var created = DateTimeOffset.ParseExact(root.GetProperty("CreatedUtc").GetString(), "o",
                        CultureInfo.InvariantCulture, DateTimeStyles.None);
                    string text = string.Format(CultureInfo.InvariantCulture,
                        "{0:yyyy-MM-dd HH:mm}   {1}   ·   关卡 {2}   ·   人口 {3}   军队 {4}",
                        created.ToLocalTime(), Title(root.GetProperty("Title").GetString()), meta.Map,
                        root.GetProperty("Population").GetInt32(), root.GetProperty("Army").GetInt32());
                    rows.Add(new KeyValuePair<DateTimeOffset, string>(created, text));
                }
            }
        }

        static string Title(string text)
        {
            text = text.Trim();
            if (text.Length == 0 || text.IndexOf('\\') >= 0 || text.IndexOf('/') >= 0) return "合作存档";
            foreach (char c in text)
                if (char.GetUnicodeCategory(c) == UnicodeCategory.Format || c == '\u2028' || c == '\u2029')
                    return "合作存档";
            text = text.Replace('<', '＜').Replace('>', '＞');
            if (text.Length <= 22) return text;
            return text.Substring(0, char.IsHighSurrogate(text[20]) ? 20 : 21) + "…";
        }
    }
}
