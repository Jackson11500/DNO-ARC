using System;
using System.IO;
using System.Text.Json;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;

static class TestCheckpointReader
{
    const string Suffix = ".replica.json";
    static readonly string[] Names = { "native.save", "world.json", "native.save.dat", "world.json.replica.json" };
    static readonly string Root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Guid.NewGuid().ToString("N"));
    static readonly string Zero = new string('0', 64);
    static int checks;

    static void Check(bool ok, string description)
    {
        if (!ok) throw new Exception(description);
        ++checks;
        Console.WriteLine("PASS " + description);
    }

    static void Invalid(string dir, string description)
    {
        try { CheckpointReader.Inspect(dir); }
        catch (InvalidDataException) { Check(true, description); return; }
        throw new Exception("Expected rejection: " + description);
    }

    static SessionManifest Expected()
    {
        return new SessionManifest {
            GameHash = new string('A', 64), AdapterHash = new string('B', 64),
            SchemaHash = new string('C', 64), ContentHash = new string('D', 64),
            Epoch = 12, Map = -231, Difficulty = 4
        };
    }

    static string Commit(string dir)
    {
        return Path.Combine(dir, "checkpoint.json");
    }

    static void WriteManifest(string dir)
    {
        var expected = Expected();
        var files = Array.ConvertAll(Names, n => {
            var file = Path.Combine(dir, n);
            return new { Name = n, Sha256 = WorldFixture.Hash(file), Bytes = new FileInfo(file).Length };
        });
        var manifest = new {
            Format = 1, Protocol = 103, Title = "Local fixture", CreatedUtc = "2026-01-03T16:46:52.1428200+00:00",
            GameHash = expected.GameHash, AdapterHash = expected.AdapterHash,
            SchemaHash = expected.SchemaHash, ContentHash = expected.ContentHash,
            MapContentHash = Zero, SavedEpoch = 11, Map = expected.Map, Difficulty = expected.Difficulty,
            Population = 40, Army = 15, Elapsed = 0.5, Speed = 0, LastSpeed = 4, Files = files
        };
        // A literal UTC offset keeps the synthetic timestamp easy to perturb.
        File.WriteAllText(Commit(dir), JsonSerializer.Serialize(manifest, (JsonSerializerOptions)null).Replace("\\u002B", "+"));
    }

    static string Generate()
    {
        string dir = Path.Combine(Root, "checkpoint-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var selection = new LobbySelection {
            Revision = 1, Epoch = 11, Map = -231, Difficulty = 4, Kind = LobbyEntryKind.Map,
            MapContentHash = new string('E', 64), Options = new GameStartOptions()
        };
        WorldFixture.Write(Path.Combine(dir, "world.json"), selection, Expected(), 31, 8);
        // Both intentionally meaningless binaries must remain opaque.
        File.WriteAllBytes(Path.Combine(dir, "native.save"), new byte[] { 9, 0, 255, 0, 12 });
        File.WriteAllBytes(Path.Combine(dir, "native.save.dat"), new byte[] { 4, 255, 1 });
        WriteManifest(dir);
        return dir;
    }

    static void Replace(string file, string old, string edit)
    {
        string text = File.ReadAllText(file);
        if (!text.Contains(old)) throw new Exception("Fixture mismatch: " + old);
        File.WriteAllText(file, text.Replace(old, edit));
    }

    static void RejectManifest(string old, string edit, string label)
    {
        string dir = Generate();
        Replace(Commit(dir), old, edit);
        Invalid(dir, label);
    }

    static void Compatibility()
    {
        string dir = Generate();
        string before = WorldFixture.Hash(Commit(dir));
        var target = Expected();
        var value = CheckpointReader.Inspect(dir);
        Check(!value.TargetMatch.HasValue && !value.SchemaAndContentMatch.HasValue && !value.MapContentMatch.HasValue,
            "absent local data means unassessed");
        Check(value.Map == -231 && value.Difficulty == 4 && value.SavedEpoch == 11 && value.Speed == 0 &&
            value.LastSpeed == 4 && value.SaveVersion == 31, "bounded read-only metadata and world schema");
        target.GameHash = new string('F', 64);
        target.AdapterHash = new string('9', 64);
        value = CheckpointReader.Inspect(dir, target, Zero);
        Check(value.SchemaAndContentMatch == true && value.TargetMatch == true && value.MapContentMatch == true,
            "compatible checkpoint ignores current game and adapter hash differences");
        string[] payloads = Array.ConvertAll(Names, n => WorldFixture.Hash(Path.Combine(dir, n)));
        target.SchemaHash = new string('E', 64);
        Check(CheckpointReader.Inspect(dir, target).SchemaAndContentMatch == false, "schema mismatch retained");
        target = Expected();
        target.ContentHash = new string('4', 64);
        Check(CheckpointReader.Inspect(dir, target).SchemaAndContentMatch == false, "content mismatch retained");
        target = Expected();
        target.Map++;
        Check(CheckpointReader.Inspect(dir, target).TargetMatch == false, "wrong destination map");
        target = Expected();
        target.Difficulty++;
        Check(CheckpointReader.Inspect(dir, target).TargetMatch == false, "wrong destination difficulty");
        target = Expected();
        target.Epoch = 11;
        Check(CheckpointReader.Inspect(dir, target).TargetMatch == false, "destination epoch must advance");
        Check(CheckpointReader.Inspect(dir, Expected(), new string('1', 64)).MapContentMatch == false,
            "local custom-map content mismatch");
        Check(Directory.GetFiles(dir).Length == 5 && Directory.GetDirectories(dir).Length == 0 &&
            WorldFixture.Hash(Commit(dir)) == before &&
            Array.TrueForAll(Names, n => WorldFixture.Hash(Path.Combine(dir, n)) == payloads[Array.IndexOf(Names, n)]),
            "all files unchanged, no staging directories");
        Replace(Commit(dir), "\"MapContentHash\":\"" + Zero + "\",", "");
        Check(CheckpointReader.Inspect(dir, Expected(), Zero).MapContentMatch == true,
            "original 17-field manifest uses absent built-in map hash");
    }

    static void Boundaries()
    {
        Invalid(Path.Combine(Root, ".staging-test"), "uncommitted directory");
        Invalid("checkpoint-test", "relative path");
        RejectManifest("\"Format\":1", "\"Format\":2", "unsupported format");
        RejectManifest("\"Protocol\":103", "\"Protocol\":102", "older protocol blocked");
        RejectManifest("\"Protocol\":103", "\"Protocol\":\"103\"", "no type coercion");
        RejectManifest("\"Protocol\":103", "\"Protocol\":103,\"P\\u0072otocol\":103", "duplicate property");
        RejectManifest("\"Format\":1", "\"Format\":1,\"$type\":\"Unknown\"", "unknown property");
        RejectManifest("\"SavedEpoch\":11", "\"SavedEpoch\":0", "zero epoch");
        RejectManifest("\"Map\":-231", "\"Map\":-232", "world identity mismatch");
        RejectManifest("\"Difficulty\":4", "\"Difficulty\":2", "world difficulty mismatch");
        RejectManifest("\"Difficulty\":4", "\"Difficulty\":65", "difficulty bound");
        RejectManifest("\"Population\":40", "\"Population\":-1", "negative population");
        RejectManifest("\"Army\":15", "\"Army\":-1", "negative army");
        RejectManifest("\"Elapsed\":0.5", "\"Elapsed\":1e180", "nonfinite elapsed");
        RejectManifest("\"Speed\":0", "\"Speed\":3", "unsupported speed");
        RejectManifest("\"LastSpeed\":4", "\"LastSpeed\":0", "cannot resume at zero speed");
        RejectManifest("\"Title\":\"Local fixture\"", "\"Title\":\"\\u0000\"", "control in title");
        RejectManifest("Local fixture", new string('x', 65), "oversized title");
        RejectManifest("1428200+00:00", "1428200+01:00", "non-UTC timestamp");
        RejectManifest(new string('B', 64), new string('Z', 64), "adapter field still structurally checked");
        RejectManifest(new string('C', 64), new string('8', 64), "manifest and world schema disagree");
        RejectManifest("\"Name\":\"native.save\"", "\"Name\":\"../native.save\"", "manifest paths have no authority");
        RejectManifest("\"Name\":\"native.save.dat\"", "\"Name\":\"native.save\"", "duplicate file");
        RejectManifest("\"Bytes\":5", "\"Bytes\":6", "file size mismatch");
        RejectManifest("\"Bytes\":5", "\"Bytes\":5,\"Extra\":0", "unexpected file property");
        RejectManifest("\"Bytes\":5", "\"Bytes\":5,\"Bytes\":5", "duplicate file property");
        string dir = Generate();
        File.AppendAllText(Commit(dir), "{}");
        Invalid(dir, "trailing content");
        dir = Generate();
        File.WriteAllBytes(Commit(dir), new byte[16385]);
        Invalid(dir, "manifest size limit");
        dir = Generate();
        File.WriteAllBytes(Commit(dir), new byte[] { 0xff, 0xfe, 0 });
        Invalid(dir, "malformed manifest");
        foreach (string name in Names)
        {
            dir = Generate();
            string path = Path.Combine(dir, name);
            byte[] bytes = File.ReadAllBytes(path);
            bytes[0] ^= 1;
            File.WriteAllBytes(path, bytes);
            Invalid(dir, "digest mismatch " + name);
        }
        dir = Generate();
        string world = Path.Combine(dir, "world.json");
        Replace(world + Suffix, WorldFixture.Hash(world), new string('A', 64));
        WriteManifest(dir);
        Invalid(dir, "rehashed but unpaired replica");
        dir = Generate();
        Replace(Path.Combine(dir, "world.json" + Suffix), "\"Commands\":\"", "\"Commands\":\"?");
        WriteManifest(dir);
        Invalid(dir, "invalid command block framing");
        dir = Generate();
        world = Path.Combine(dir, "world.json");
        string oldHash = WorldFixture.Hash(world);
        Replace(world, "\"buildingQueue\":[]", "\"buildingQueue\":[378]");
        Replace(world + Suffix, oldHash, WorldFixture.Hash(world));
        WriteManifest(dir);
        Invalid(dir, "rehashed world and replica retain save reference checks");
    }

    static string Section(byte[] bytes, bool append)
    {
        if (append) Array.Resize(ref bytes, bytes.Length + 1);
        return Convert.ToBase64String(bytes);
    }

    static void Framing()
    {
        var meteor = new SavedSpellObject {
            Flags = SavedSpellFlags.Meteor | SavedSpellFlags.Delay,
            Visual = new SpellVisualRecord { ObjectId = 42, Id = 1, Version = 1, Qw = 1 }
        };
        var ray = new SavedSpellObject {
            Flags = SavedSpellFlags.Ray, RayFixed = true,
            Visual = new SpellVisualRecord { ObjectId = 45, Id = 2, Version = 1, Qw = 1 }
        };
        var spells = new SpellCheckpoint {
            Objects = new[] { meteor, ray }, Summons = new[] { new SavedSummon { Count = 1 } },
            Points = new[] { new SavedSummonPoint() }, Effects = new[] { new SavedSpellEffect { Spell = 1 } }
        };
        var commands = new CommandCheckpoint {
            Units = new[] { new SavedUnitQueue { UnitReference = 73, Orders = new[] { new SavedOrder { Type = 2 } } } }
        };
        var campaign = new CampaignProgress {
            CatalogHash = Expected().ContentHash, Route = new[] { 5 }, Unlocked = new[] { 5, 6 },
            Completed = new[] { new CampaignCompletion { Map = 5, Difficulty = 4 } }
        };
        foreach (string corrupt in new[] { "", "Spells", "Commands", "Campaign" })
        {
            string dir = Generate();
            string world = Path.Combine(dir, "world.json");
            Replace(world, "\"units\":[]", "\"units\":[{\"referenceId\":73,\"objectId\":11," +
                "\"parentReferenceId\":0,\"placeReferenceId\":0,\"waveReferenceId\":0}]");
            var replica = new {
                Format = 5, BootstrapHash = WorldFixture.Hash(world), Explored = new int[8], Visible = new int[8],
                Objects = new int[0], Spells = Section(spells.Encode(), corrupt == "Spells"),
                Commands = Section(commands.Encode(), corrupt == "Commands"),
                Campaign = Section(campaign.Encode(), corrupt == "Campaign")
            };
            File.WriteAllText(world + Suffix, JsonSerializer.Serialize(replica, (JsonSerializerOptions)null));
            WriteManifest(dir);
            if (corrupt == "") Check(CheckpointReader.Inspect(dir, Expected()).TargetMatch == true,
                "original Core nonempty section framing");
            else Invalid(dir, "rehashed trailing byte in " + corrupt);
        }
    }

    // Optional manual, read-only audit. No path discovery in the test, no
    // game saves in automated runs and no identifying output in either case.
    static void Aggregate()
    {
        int total = 0, valid = 0, crew = 0, invalid = 0, inaccessible = 0;
        string directory;
        while ((directory = Console.ReadLine()) != null)
        {
            if (directory.Length == 0) continue;
            ++total;
            try
            {
                CheckpointReader.Inspect(directory);
                ++valid;
            }
            catch (InvalidDataException ex)
            {
                if (ex.Message == "Inconsistent saved crew ownership") ++crew;
                else ++invalid;
            }
            catch (IOException) { ++inaccessible; }
            catch (UnauthorizedAccessException) { ++inaccessible; }
            catch (Exception) { ++invalid; }
        }
        Console.WriteLine("Checked {0}, structural pass {1}, inconsistent crew {2}, other invalid {3}, inaccessible {4}",
            total, valid, crew, invalid, inaccessible);
    }

    static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--aggregate") { Aggregate(); return; }
        if (args.Length != 0) throw new ArgumentException("Unexpected arguments");
        Console.WriteLine("Runtime " + Environment.Version);
        Compatibility();
        Boundaries();
        Framing();
        Console.WriteLine("Checks passed " + checks);
    }
}
