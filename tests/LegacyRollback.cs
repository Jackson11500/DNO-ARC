using System;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using DnoArc;

static class LegacyRollback
{
    static int count;
    static void Check(bool value, string name)
    {
        if (!value) throw new Exception(name);
        count++;
        Console.WriteLine("PASS " + name);
    }
    static void Reject(Action run, string name)
    {
        try { run(); }
        catch (IOException) { Check(true, name); return; }
        catch (InvalidDataException) { Check(true, name); return; }
        throw new Exception("Expected rejection: " + name);
    }
    static void Write(string root, string file, string value)
    {
        string path = Path.Combine(root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, value);
    }
    static void Manifest(string apps, int flags, string id = "1272320", int build = 700)
    {
        Write(apps, "appmanifest_1272320.acf", "\"appid\" \"" + id + "\"\n\"installdir\" \"" + Steam.GameName +
            "\"\n\"StateFlags\" \"" + flags + "\"\n\"buildid\" \"" + build + "\"");
    }
    const string MainDll = @"Diplomacy is Not an Option_Data\Managed\DNO.Main.dll";
    static void Depot(string target)
    {
        Write(target, Steam.Exe, "exe");
        Write(target, MainDll, "dll");
    }
    static string Entry(string name, string content)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        return Package.Digest(new MemoryStream(bytes), SHA1.Create()) + "\t" + bytes.Length + "\t" + name + "\n";
    }
    static void Draw(Steam steam, Package package, string path)
    {
        using (var form = new InstallerForm(steam, package))
        using (var bitmap = new Bitmap(form.ClientSize.Width, form.ClientSize.Height))
        using (var preview = new Panel { Font = form.Font, ForeColor = form.ForeColor, BackColor = form.BackColor, Size = form.ClientSize })
        {
            // Do not show the real form: Shown is the auto-install trigger.
            preview.Controls.AddRange(form.Controls.Cast<Control>().ToArray());
            using (var canvas = Graphics.FromImage(bitmap)) canvas.Clear(form.BackColor);
            foreach (Control item in preview.Controls)
                if (item.Visible) item.DrawToBitmap(bitmap, item.Bounds);
            bitmap.Save(path);
        }
    }
    [STAThread]
    static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch (Exception ex) { Console.Error.WriteLine("0x{0:X8} {1}", ex.HResult, ex); return 1; }
    }
    static void Run(string[] args)
    {
        string root = Path.GetFullPath(args[0]);
        string apps = Path.Combine(root, @"库 A\steamapps");
        string steamHome = Path.Combine(root, @"Steam\steamapps");
        string vdf = "\"path\" \"" + Path.GetDirectoryName(apps).Replace(@"\", @"\\") + "\"";
        Manifest(apps, 4, "123");
        Reject(() => Steam.Find(steamHome, vdf), "Wrong app ID");
        Manifest(apps, 4);
        var steam = Steam.Find(steamHome, vdf);
        Check(steam.Apps == apps, "Secondary library with spaces and Unicode");
        Check(steam.ClientRoot == Path.GetDirectoryName(steamHome), "Client directory independent of game library");
        Check(Downloader.Arguments == "+download_depot 1272320 1272321 4341634184111553815", "Fixed command for the desktop client");
        Check(Downloader.SpaceNeeded(1000, 125, 150, true) - Downloader.SpaceNeeded(1000, 125, 150, false) == 875,
            "Allow for download cache and game staging on one disk");
        var real = Package.Load();
        Check(real.Sizes.Count == 272 && real.Total == 12062475322L && real.Sizes[MainDll] == 4562944,
            "Build 26811847 complete inventory");
        string mod = Path.Combine(root, "mod");
        string list = Entry(Steam.Exe, "exe") + Entry(MainDll, "dll");
        var stream = typeof(Package).Assembly.GetManifestResourceStream("mod");
        var tiny = new Package(new StringReader(list), stream);
        using (var bad = new MemoryStream())
        {
            using (var zip = new ZipArchive(bad, ZipArchiveMode.Create, true)) zip.CreateEntry("../out");
            bad.Position = 0;
            Reject(() => new Package(new StringReader(list), bad), "Mod zip traversal");
        }
        string log = Path.Combine(steam.ClientRoot, @"logs\console_log.txt");
        Write(steam.ClientRoot, @"logs\console_log.txt", "Depot download failed : historical error\n");
        var tail = new Downloader.ConsoleTail(steam.ClientRoot);
        File.AppendAllText(log, "Downloading depot 1272321 (272 files) ...\nDepot download complete : depot_1111\n");
        tail.Poll();
        Check(tail.Started && !tail.Finished, "Ignore historical errors and unrelated completion");
        File.AppendAllText(log, "Depot download complete : depot_127");
        tail.Poll();
        Check(!tail.Finished, "Wait for partial log lines");
        File.AppendAllText(log, "2321 (manifest 4341634184111553815)\n");
        tail.Poll();
        Check(tail.Finished, "Recognize completed Steam depot");
        File.AppendAllText(log, "Depot download failed : Manifest not available\n");
        Reject(tail.Poll, "Fail promptly when Steam refuses the depot");
        Write(steam.Game, Steam.Exe, "current");
        Write(steam.Game, "GameAssembly.dll", "IL2CPP");
        Write(steam.Game, "user.ini", "custom");
        Write(steam.Game, @"saves\a.sav", "save");
        var job = new Switch(steam, tiny, delegate {});
        if (args.Contains("draw")) Draw(steam, tiny, Path.Combine(root, "ready.png"));
        Action checkCurrent = () => Check(File.ReadAllText(Path.Combine(steam.Game, "user.ini")) == "custom" &&
            File.ReadAllText(Path.Combine(steam.Game, @"saves\a.sav")) == "save" &&
            File.ReadAllText(Path.Combine(steam.Game, Steam.Exe)) == "current", "Original, config and save intact");
        Manifest(apps, 1030);
        Reject(() => job.Activate(t => { Write(t, Steam.Exe, "exe"); throw new IOException(); }), "Cancelled download");
        Check(!job.Locked && job.CanRemove, "A partial download can be removed and cannot launch");
        Reject(() => job.LaunchInfo(), "No launch of incomplete download");
        Reject(() => job.Activate(t => { Depot(t); Write(t, MainDll, "bad"); }), "Same-length corruption");
        checkCurrent();
        job.Activate(t => { Depot(t); Manifest(apps, 4, "1272320", 701); });
        Check(steam.ReadState(true) == "701" && job.Locked && !job.HasBackup, "An update during setup is independent");
        checkCurrent();
        if (args.Contains("draw")) Draw(steam, tiny, Path.Combine(root, "locked.png"));
        string ini = File.ReadAllText(Path.Combine(job.Legacy, "DnoCoop.Steam.ini"));
        Check(ini.Contains("Enabled=true") && ini.Contains("DataRoot=" + job.Data), "Independent Mod data");
        Check(File.Exists(Path.Combine(job.Legacy, @"BepInEx\plugins\DnoCoop\DnoCoop.Runtime.dll")) &&
            File.Exists(Path.Combine(job.Legacy, @"BepInEx\patchers\DnoCoop\DnoCoop.Preloader.dll")) &&
            File.ReadAllText(Path.Combine(job.Legacy, "doorstop_config.ini")).Contains("BepInEx.Preloader.dll"),
            "Real public Mono mod and loader installed");
        Check(!Directory.GetFiles(job.Legacy, "*", SearchOption.AllDirectories).Any(p =>
            p.EndsWith(".toml") || p.EndsWith(".sha256") || p.EndsWith(".ps1") || p.EndsWith("frpc.exe")), "No private relay or support scripts");
        Reject(() => job.Activate(Depot), "Cannot overwrite active pin");
        Write(job.Data, "keep", "yes");
        Write(job.Legacy, @"BepInEx\config\DnoCoop.Room.cfg", "my-config");
        var launch = new Switch(Steam.Find(steamHome, vdf), tiny, delegate {}).LaunchInfo();
        Check(launch.FileName == Path.Combine(job.Legacy, Steam.Exe) && launch.WorkingDirectory == job.Legacy &&
            !launch.UseShellExecute && launch.EnvironmentVariables["SteamAppId"] == "1272320" &&
            launch.EnvironmentVariables["SteamGameId"] == "1272320", "Persistent pin launches private executable with Steam context");
        Manifest(apps, 4, "1272320", 702);
        Write(steam.Game, Steam.Exe, "patched");
        Check(job.LaunchInfo().FileName == launch.FileName &&
            File.ReadAllText(launch.FileName) == "exe", "Steam update never replaces the standalone build");
        job.Unlock();
        if (args.Contains("draw")) Draw(steam, tiny, Path.Combine(root, "unlocked.png"));
        Check(!job.Locked && steam.OriginalUri == "steam://run/1272320" &&
            File.ReadAllText(Path.Combine(steam.Game, Steam.Exe)) == "patched", "Unlock returns launch control to Steam");
        Reject(() => job.LaunchInfo(), "No standalone launch while unlocked");
        Write(job.Legacy, MainDll, "bad");
        Reject(() => job.Activate(Depot), "No reuse of corrupted legacy copy");
        Depot(job.Legacy);
        job.Activate(t => { throw new Exception("Should reuse verified files"); });
        Check(File.ReadAllText(Path.Combine(job.Data, "keep")) == "yes" &&
            File.ReadAllText(Path.Combine(job.Legacy, @"BepInEx\config\DnoCoop.Room.cfg")) == "my-config",
            "Legacy settings survive unlock and relock");
        Write(job.Legacy, MainDll, "bad");
        Reject(() => job.LaunchInfo(), "Detect modified code on launch");
        Depot(job.Legacy);
        Write(job.Legacy, "steam_appid.txt", "7");
        Reject(() => job.LaunchInfo(), "Reject wrong Steam application on launch");
        Write(job.Legacy, "steam_appid.txt", "1272320");

        // Reconstruct the pre-1.1 directory layout, including the old marker
        // and a missing app ID file, without ever touching a real Steam library.
        job.Unlock();
        File.Delete(Path.Combine(job.Legacy, "steam_appid.txt"));
        Manifest(apps, 4);
        Write(steam.Game, Steam.Exe, "current");
        Write(steam.Work, "steam-build.txt", "700");
        Switch.Exchange(steam.Game, job.Original, job.Legacy, Switch.MoveDirectory);
        if (args.Contains("draw")) Draw(steam, tiny, Path.Combine(root, "restore.png"));
        Check(job.HasBackup && !File.Exists(Path.Combine(steam.Game, "GameAssembly.dll")), "Detect old in-place rollback");
        Check(File.ReadAllText(Path.Combine(job.Original, @"saves\a.sav")) == "save", "Backup contains original files");
        Reject(() => job.Activate(Depot), "Cannot install over 1.0.x backup");
        Reject(job.Uninstall, "Cannot uninstall over 1.0.x backup");
        job.Restore();
        checkCurrent();
        job.Activate(t => { throw new Exception("Do not redownload migrated 1.0.x"); });
        Check(File.ReadAllText(Path.Combine(job.Legacy, "steam_appid.txt")) == "1272320" && job.LaunchInfo() != null,
            "Migrate old Mono copy to independent Steam launch");
        job.Unlock();
        Switch.MoveDirectory(steam.Game, job.Original);
        var recovery = new Switch(steam, tiny, delegate {});
        Check(recovery.Interrupted, "Recognize interrupted rename");
        recovery.Restore();
        checkCurrent();
        Reject(() => Switch.Exchange(steam.Game, job.Original, job.Legacy, (from, to) => {
            if (from == job.Legacy) throw new IOException("locked");
            Switch.MoveDirectory(from, to);
        }), "Second rename failed");
        checkCurrent();
        Switch.Exchange(steam.Game, job.Original, job.Legacy, Switch.MoveDirectory);
        File.Delete(Path.Combine(steam.Game, Package.Marker));
        Check(job.Updated(), "Recognize lost marker after a full replacement");
        Reject(() => job.Restore(), "Unknown current folder requires explicit confirmation");
        Manifest(apps, 4, "1272320", 702);
        Write(steam.Game, "GameAssembly.dll", "updated");
        Reject(() => job.Restore(), "Steam update requires explicit confirmation");
        job.Restore(true);
        checkCurrent();
        string changed = Directory.GetDirectories(steam.Work, "changed-*").Single();
        Check(File.ReadAllText(Path.Combine(changed, "GameAssembly.dll")) == "updated" &&
            !Directory.Exists(job.Legacy), "Steam-updated directory retained separately");
        string cached = Path.Combine(steamHome, Steam.DepotPath);
        string newStage = Path.Combine(root, "native");
        int requests = 0;
        using (var stop = new CancellationTokenSource())
        {
            try
            {
                Downloader.Run(steam, tiny, newStage, delegate {}, stop.Token, () => {
                    requests++;
                    Depot(cached);
                    Write(cached, MainDll, "bad");
                    stop.Cancel();
                }, 1);
                throw new Exception("Expected cancellation");
            }
            catch (OperationCanceledException) { Check(!Directory.Exists(newStage), "Cancel waiting without importing anything"); }
        }
        Check(tiny.Complete(cached) && !tiny.Verified(cached, delegate {}), "Preallocated cache is not ready");
        Reject(() => Downloader.Run(steam, tiny, newStage, delegate {}, CancellationToken.None, () => {
            File.AppendAllText(log, "Depot download complete : depot_1272321\n");
        }, 1), "Incorrect hash overrides a Steam completion message");
        Downloader.Run(steam, tiny, newStage, delegate {}, CancellationToken.None, () => {
            requests++;
            Depot(cached);
        }, 1);
        Check(requests == 2 && tiny.Verified(newStage, delegate {}), "Wait for and import verified files without requiring a log");
        Depot(cached);
        Write(cached, "GameAssembly.dll", "stray");
        Check(tiny.Complete(cached), "Steam console cache found");
        Downloader.Run(steam, tiny, mod, delegate {}, CancellationToken.None, () => { throw new Exception("Unexpected request"); }, 1);
        tiny.Verify(mod, delegate {});
        Check(!File.Exists(Path.Combine(mod, "GameAssembly.dll")), "Import only known Steam files");
        Write(mod, "extra.dll", "unexpected");
        Reject(() => tiny.CheckStage(mod), "Mixed downloads blocked");
        Manifest(steamHome, 4);
        Check(Steam.Find(steamHome, vdf).Apps == apps, "Existing work directory takes priority over new game library");
        string cleanHome = Path.Combine(root, @"未安装 Steam\steamapps");
        string second = Path.Combine(root, @"第二个库\steamapps");
        string secondVdf = "\"path\" \"" + Path.GetDirectoryName(second).Replace(@"\", @"\\") + "\"";
        Directory.CreateDirectory(cleanHome);
        var clean = Steam.Find(cleanHome, secondVdf);
        var fresh = new Switch(clean, tiny, delegate {});
        Check(!clean.HasGame && clean.Apps == cleanHome && !Directory.Exists(clean.Game), "No base game or manifest required");
        string cleanCache = Path.Combine(cleanHome, Steam.DepotPath);
        int commands = 0;
        fresh.Activate(t => Downloader.Run(clean, tiny, t, delegate {}, CancellationToken.None, () => {
            commands++;
            Depot(cleanCache);
        }, 1, fresh.RecordCache));
        Check(fresh.RecordedCache() == cleanCache, "Only newly downloaded cache offered for cleanup");
        Check(commands == 1 && fresh.Locked && fresh.LaunchInfo().WorkingDirectory == fresh.Legacy &&
            !Directory.Exists(Path.Combine(cleanHome, "common")) && !File.Exists(Path.Combine(cleanHome, "appmanifest_1272320.acf")),
            "Direct depot installation writes no Steam game or manifest");
        fresh.Unlock();
        Check(clean.OriginalUri == "steam://install/1272320", "Unlock without original hands installation to Steam");
        fresh.Activate(t => { throw new Exception("Should not redownload"); });
        Manifest(second, 4);
        string later = Path.Combine(second, "common", Steam.GameName);
        Write(later, Steam.Exe, "later");
        var moved = Steam.Find(cleanHome, secondVdf);
        Check(moved.Apps == cleanHome && moved.HasGame && new Switch(moved, tiny, delegate {}).Locked,
            "Rediscover pin after installing Steam game on a different drive");
        Directory.CreateDirectory(Path.Combine(second, Path.GetFileName(clean.Work)));
        Reject(() => Steam.Find(cleanHome, secondVdf), "Conflicting work directories blocked");
        Directory.Delete(Path.Combine(second, Path.GetFileName(clean.Work)));
        Write(fresh.Legacy, Package.Marker, "foreign");
        Reject(fresh.Uninstall, "Do not remove unrecognized installation");
        Check(fresh.Locked && File.Exists(Path.Combine(fresh.Legacy, Steam.Exe)), "Refusal keeps lock and game");
        Write(fresh.Legacy, Package.Marker, Payload.Hash);
        Write(clean.Work, "install.txt", "foreign");
        Reject(fresh.Uninstall, "Do not remove a foreign work folder");
        Write(clean.Work, "install.txt", clean.Game);
        Write(fresh.Data, "my.sav", "saved");
        Write(fresh.Legacy, @"BepInEx\config\DnoCoop.Room.cfg", "custom room");
        Write(fresh.Legacy, "notes.txt", "mine");
        Write(fresh.Legacy, MainDll, "modded");
        fresh.Uninstall();
        string kept = Directory.GetDirectories(clean.Work, "preserved-*").Single();
        Check(!fresh.Locked && !fresh.HasCopy && !fresh.CanRemove &&
            !File.Exists(Path.Combine(kept, Steam.Exe)) && !File.Exists(Path.Combine(kept, "winhttp.dll")) &&
            !File.Exists(Path.Combine(kept, "steam_appid.txt")) && !File.Exists(Path.Combine(kept, Package.Marker)),
            "Uninstall removes game, loader, mod, app ID and lock");
        Check(File.ReadAllText(Path.Combine(fresh.Data, "my.sav")) == "saved" &&
            File.ReadAllText(Path.Combine(kept, @"BepInEx\config\DnoCoop.Room.cfg")) == "custom room" &&
            File.ReadAllText(Path.Combine(kept, "notes.txt")) == "mine" &&
            File.ReadAllText(Path.Combine(kept, MainDll)) == "modded", "Uninstall preserves saves, settings and unknown or modified files");
        Check(tiny.Verified(cleanCache, delegate {}) && File.ReadAllText(Path.Combine(later, Steam.Exe)) == "later",
            "Uninstall leaves Steam cache and original game untouched");
        fresh.Activate(Depot);
        fresh.Unlock();
        fresh.Uninstall();
        Check(!fresh.HasCopy && Directory.Exists(kept), "Reinstall and remove unlocked copy without losing preserved files");
        job.Activate(Depot);
        job.Uninstall();
        Check(Directory.Exists(changed) && File.ReadAllText(Path.Combine(job.Data, "keep")) == "yes", "Retain old backups and user data");
        checkCurrent();
        string empty = Path.Combine(root, @"Empty\steamapps");
        var emptySteam = Steam.Find(empty, "");
        var temporary = new Switch(emptySteam, tiny, delegate {});
        Reject(() => temporary.Activate(t => { Write(t, Steam.Exe, "exe"); throw new IOException(); }), "Aborted first setup");
        temporary.Uninstall();
        Check(!Directory.Exists(emptySteam.Work), "Clean up partial setup");
        temporary.Activate(Depot);
        temporary.Unlock();
        Switch.MoveDirectory(temporary.Legacy, temporary.Download);
        Write(temporary.Download, "foreign.dll", "bad");
        Reject(() => temporary.Activate(Depot), "Never resume a staged install with extra files");
        File.Delete(Path.Combine(temporary.Download, "foreign.dll"));
        temporary.Activate(t => { throw new Exception("No new download after a failed rename"); });
        Check(temporary.Locked && temporary.LaunchInfo() != null, "Resume completed install after interrupted rename");
        temporary.Uninstall();
        Check(!Directory.Exists(emptySteam.Work), "Clean uninstall leaves no private directory when there is no player data");
        string testCache = Path.Combine(empty, Steam.DepotPath);
        Action installAndRecord = () => temporary.Activate(t =>
            Downloader.Run(emptySteam, tiny, t, delegate {}, CancellationToken.None, () => Depot(testCache), 1, temporary.RecordCache));
        installAndRecord();
        Write(testCache, MainDll, "bad");
        Reject(() => temporary.Uninstall(true), "Changed Steam cache cannot be removed");
        Check(temporary.Locked && File.Exists(Path.Combine(testCache, Steam.Exe)), "No partial deletion on cache mismatch");
        Depot(testCache);
        Write(emptySteam.Work, "downloaded-depot.txt", later);
        Reject(() => temporary.Uninstall(true), "Cache receipt cannot redirect cleanup outside Steam depot");
        Check(temporary.Locked && File.ReadAllText(Path.Combine(later, Steam.Exe)) == "later", "Redirected target untouched");
        Write(emptySteam.Work, "downloaded-depot.txt", testCache);
        temporary.Uninstall(true);
        Check(!Directory.Exists(emptySteam.Work) && !Directory.Exists(testCache), "Explicit cleanup removes verified new depot");
        Depot(testCache);
        installAndRecord();
        Check(temporary.RecordedCache() == null, "Reused cache has no cleanup receipt");
        Reject(() => temporary.Uninstall(true), "Pre-existing Steam cache protected");
        temporary.Uninstall();
        Check(tiny.Verified(testCache, delegate {}), "Pre-existing cache preserved");
        Write(testCache, MainDll, "bad");
        installAndRecord();
        Check(temporary.RecordedCache() == null, "Pre-existing partial cache protected after download");
        temporary.Uninstall();
        Manifest(empty, 4);
        Reject(() => Steam.Find(empty, secondVdf), "Ambiguous fresh installations");
        Console.WriteLine("PASS " + count + " rollback checks");
    }
}
