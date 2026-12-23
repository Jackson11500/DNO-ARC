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
        {
            using (var canvas = Graphics.FromImage(bitmap)) canvas.Clear(form.BackColor);
            foreach (Control item in form.Controls)
            {
                if (item is LinkLabel && form.Controls.OfType<Button>().First().Text == "恢复原游戏") continue;
                item.DrawToBitmap(bitmap, item.Bounds);
            }
            bitmap.Save(path);
        }
    }
    [STAThread]
    static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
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
        Reject(() => job.Activate(Depot), "Steam updating");
        Check(!Directory.Exists(steam.Work), "No writes during Steam update");
        Manifest(apps, 4);
        Reject(() => job.Activate(t => { Write(t, Steam.Exe, "exe"); throw new IOException(); }), "Cancelled download");
        Reject(() => job.Activate(t => { Depot(t); Write(t, MainDll, "bad"); }), "Same-length corruption");
        checkCurrent();
        Reject(() => job.Activate(t => { Depot(t); Manifest(apps, 4, "1272320", 701); }), "Build changed mid-download");
        checkCurrent();
        Manifest(apps, 4);
        job.Activate(t => { throw new Exception("Should reuse verified files"); });
        if (args.Contains("draw")) Draw(steam, tiny, Path.Combine(root, "restore.png"));
        Check(job.HasBackup && !File.Exists(Path.Combine(steam.Game, "GameAssembly.dll")), "Clean directory switch");
        Check(File.ReadAllText(Path.Combine(job.Original, @"saves\a.sav")) == "save", "Backup contains original files");
        string ini = File.ReadAllText(Path.Combine(steam.Game, "DnoCoop.Steam.ini"));
        Check(ini.Contains("Enabled=true") && ini.Contains("DataRoot=" + job.Data), "Independent Mod data");
        Check(File.Exists(Path.Combine(steam.Game, @"BepInEx\plugins\DnoCoop\DnoCoop.Runtime.dll")) &&
            File.Exists(Path.Combine(steam.Game, @"BepInEx\patchers\DnoCoop\DnoCoop.Preloader.dll")) &&
            File.ReadAllText(Path.Combine(steam.Game, "doorstop_config.ini")).Contains("BepInEx.Preloader.dll"),
            "Real public Mono mod and loader installed");
        Check(!Directory.GetFiles(steam.Game, "*", SearchOption.AllDirectories).Any(p =>
            p.EndsWith(".toml") || p.EndsWith(".sha256") || p.EndsWith(".ps1") || p.EndsWith("frpc.exe")), "No private relay or support scripts");
        Reject(() => job.Activate(Depot), "Cannot overwrite backup");
        Write(job.Data, "keep", "yes");
        Write(steam.Game, @"BepInEx\config\DnoCoop.Room.cfg", "my-config");
        job.Restore();
        checkCurrent();
        job.Activate(Depot);
        Check(File.ReadAllText(Path.Combine(job.Data, "keep")) == "yes" &&
            File.ReadAllText(Path.Combine(steam.Game, @"BepInEx\config\DnoCoop.Room.cfg")) == "my-config", "Legacy settings survive repeated switches");
        Directory.Move(steam.Game, job.Legacy);
        var recovery = new Switch(steam, tiny, delegate {});
        Check(recovery.Interrupted, "Recognize interrupted rename");
        recovery.Restore();
        checkCurrent();
        Reject(() => Switch.Exchange(steam.Game, job.Original, job.Legacy, (from, to) => {
            if (from == job.Legacy) throw new IOException("locked");
            Directory.Move(from, to);
        }), "Second rename failed");
        checkCurrent();
        Write(job.Legacy, MainDll, "bad");
        Reject(() => job.Activate(Depot), "No reuse of corrupted legacy copy");
        checkCurrent();
        Depot(job.Legacy);
        job.Activate(Depot);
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
        Reject(() => Steam.Find(steamHome, vdf), "Ambiguous installations");
        Console.WriteLine("PASS " + count + " rollback checks");
    }
}
