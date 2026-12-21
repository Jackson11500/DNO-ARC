using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using DnoCoop.Il2Cpp;

static class TestSaveList
{
    static readonly string Hash = new string('A', 64);
    static string game, data, config, saves, enabled;
    static int checks;

    static void Check(bool success, string name)
    {
        if (!success) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        ++checks;
    }

    static string Fixture(string path, string title, int day)
    {
        Directory.CreateDirectory(path);
        var names = new[] { "native.save", "world.json.replica.json", "native.save.dat", "world.json" };
        var files = Array.ConvertAll(names, file => {
            // Deliberately not valid game data. The page may only stat it.
            File.WriteAllBytes(Path.Combine(path, file), new byte[] { 1, 2, 3 });
            return new { Name = file, Sha256 = Hash, Bytes = 3 };
        });
        var payload = new {
            Format = 1, Protocol = 103, Title = title,
            CreatedUtc = new DateTimeOffset(2026, 12, day, 12, 0, 0, TimeSpan.Zero).ToString("o", CultureInfo.InvariantCulture),
            GameHash = Hash, AdapterHash = Hash, SchemaHash = Hash, ContentHash = Hash,
            SavedEpoch = 12, Map = -829, Difficulty = 5, Population = 42, Army = 16, Elapsed = 88, Speed = 0, LastSpeed = 2,
            Files = files
        };
        string manifest = Path.Combine(path, "checkpoint.json");
        File.WriteAllText(manifest, JsonSerializer.Serialize(payload, (JsonSerializerOptions)null));
        return manifest;
    }

    static string Add(string name, string title, int day)
    {
        return Fixture(Path.Combine(saves, "checkpoint-" + name), title, day);
    }

    static void Bad(string key, string changed)
    {
        string path = Add(Guid.NewGuid().ToString("N"), "bad", 28);
        string text = File.ReadAllText(path);
        if (!text.Contains(key)) throw new Exception("Bad fixture");
        File.WriteAllText(path, text.Replace(key, changed));
    }

    static string[] Read() { return SaveList.Read(game); }

    static void Main(string[] args)
    {
        Console.WriteLine("Runtime " + Environment.Version);
        Guid run;
        if (args.Length != 2 || !Guid.TryParseExact(args[0], "N", out run)) throw new Exception("Fixture only");
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, run.ToString("N"));
        game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        data = Path.Combine(root, "data");
        config = Path.Combine(game, "DnoCoop.Steam.ini");
        enabled = "Format=1\nEnabled=true\nDataRoot=" + data;
        saves = Path.Combine(data, "profiles", "cooperative", "coop-saves");

        Check(SaveList.Read(null).Length == 0 && SaveList.Read("relative").Length == 0, "invalid roots");
        Check(Read().Length == 0 && !File.Exists(config), "missing config is never created");
        File.WriteAllText(config, enabled + "-absent");
        Check(Read().Length == 0 && !Directory.Exists(data + "-absent"), "no profile creation on enumeration");
        string old = Add("zzz", "older", 2);
        string latest = Add("aaa", "newer", 9);
        string original = File.ReadAllText(old);
        File.WriteAllText(config, enabled.Replace("true", "false"));
        Check(Read().Length == 0, "disabled profile");
        File.WriteAllText(config, enabled + "\nEnabled=true");
        Check(Read().Length == 0, "ambiguous profile");
        File.WriteAllText(config, enabled);
        var rows = Read();
        Check(rows.Length == 2 && rows[0].Contains("newer") && rows[1].Contains("older"),
            "newest manifest first independently of folder name");
        string localCreated = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero).ToLocalTime()
            .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        Check(rows[0].Contains(localCreated) && rows[0].Contains("关卡 -829") &&
            rows[0].Contains("人口 42") && rows[0].Contains("军队 16"), "local time, map, population and army");
        Check(!rows[0].Contains(root) && !rows[0].Contains("checkpoint-"), "no checkpoint paths in display");
        using (File.Open(Path.Combine(saves, "checkpoint-aaa", "world.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Check(Read().Length == 2, "world is never opened");
        using (File.Open(latest, FileMode.Open, FileAccess.Read, FileShare.None))
            Check(Read().Length == 1, "locked manifest doesn't hide neighbors");
        using (File.Open(config, FileMode.Open, FileAccess.Read, FileShare.None))
            Check(Read().Length == 0, "locked config cannot break the UI");
        Fixture(Path.Combine(saves, ".staging-xyz"), "incomplete", 15);
        Check(Read().Length == 2, "ignore uncommitted staging saves");
        if (args[1] == "junction")
        {
            Fixture(Path.Combine(root, "link-target"), "linked", 16);
            string link = Path.Combine(saves, "checkpoint-link");
            Check((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0 && Read().Length == 2,
                "ignore linked saves");
        }
        File.WriteAllText(Add("invalid", "bad", 29), "{");
        File.WriteAllText(Add("oversized", "bad", 29), new string(' ', 16385));
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Add("short", "bad", 29)), "native.save"), new byte[] { 0 });
        Directory.CreateDirectory(Path.Combine(saves, "checkpoint-missing"));
        Bad("\"Protocol\":103", "\"Protocol\":102");
        Bad("\"Protocol\":103", "\"Protocol\":103,\"Protocol\":103");
        Bad("\"Name\":\"native.save\"", "\"Name\":\"../native.save\"");
        Bad("\"Name\":\"native.save\"", "\"Name\":\"native.save.dat\"");
        Bad("\"Bytes\":3", "\"Bytes\":3,\"extra\":4");
        Bad("\"Sha256\":\"" + Hash + "\"", "\"Sha256\":\"bad\"");
        Check(Read().Length == 2, "invalid, incomplete, oversized or truncated candidates are skipped");
        Add("safe", "<size=400>view", 23);
        Add("path", @"D:\private\work", 24);
        Add("long", new string('a', 20) + "📌abc", 25);
        rows = Read();
        Check(rows.Length == 5 && rows[0].Contains("…") && !rows[0].Contains("\ud83d") && rows[0].Length < 90,
            "safe title truncation at UTF-16 boundary");
        Check(!rows[1].Contains("private") && !rows[2].Contains("<"), "path and rich text suppressed");
        Check(File.ReadAllText(old) == original && File.ReadAllText(config) == enabled, "source and config unchanged");

        // One thousand empty candidates bound the number of opened manifests.
        for (int i = 0; i < 1024; ++i)
            Directory.CreateDirectory(Path.Combine(saves, "checkpoint-zzzz" + i.ToString("D4", CultureInfo.InvariantCulture)));
        Add("zzzz9999", "last", 30);
        rows = Read();
        Check(rows.Length == 1 && rows[0].Contains("last"), "bounded p103 candidate window");
        Console.WriteLine("Checks passed " + checks);
    }
}
