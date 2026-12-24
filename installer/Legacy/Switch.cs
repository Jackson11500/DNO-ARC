using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace DnoArc
{
    // 1.1 keeps the pinned build under Work. Only recovery of 1.0.x backups
    // may move anything in steamapps\common. No Steam metadata is written.
    sealed class Switch
    {
        public readonly Steam SteamLibrary;
        public readonly string Original, Legacy, Data, Download;
        readonly string owner, revision, pin, cacheReceipt;
        readonly Package package;
        readonly Action<string, int> report;
        public bool HasBackup { get { return Directory.Exists(Original); } }
        public bool Interrupted { get { return HasBackup && !Directory.Exists(SteamLibrary.Game); } }
        public bool Locked { get { return File.Exists(pin); } }
        public bool HasCopy { get { return Directory.Exists(Legacy); } }
        public bool CanRemove { get { return !HasBackup && (Locked || HasCopy || Directory.Exists(Download)); } }

        public Switch(Steam steam, Package package, Action<string, int> report)
        {
            SteamLibrary = steam;
            this.package = package;
            this.report = report;
            Original = Path.Combine(steam.Work, "original");
            Legacy = Path.Combine(steam.Work, "mono");
            Data = Path.Combine(steam.Work, "player-data");
            Download = Path.Combine(steam.Work, "download");
            owner = Path.Combine(steam.Work, "install.txt");
            revision = Path.Combine(steam.Work, "steam-build.txt");
            pin = Path.Combine(steam.Work, "locked-26811847.txt");
            cacheReceipt = Path.Combine(steam.Work, "downloaded-depot.txt");
            CheckOwner();
        }

        void CheckOwner()
        {
            Steam.CheckPaths(owner, Original, Legacy, Download, Data, revision, pin, cacheReceipt);
            if (Directory.Exists(SteamLibrary.Work) &&
                (!File.Exists(owner) || !String.Equals(File.ReadAllText(owner), SteamLibrary.Game, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("备份目录归属不明，已停止。\n" + SteamLibrary.Work);
            if (Locked && File.ReadAllText(pin) != Payload.Hash)
                throw new IOException("版本锁定记录不匹配，已停止。\n" + pin);
        }

        void GuardStandalone()
        {
            SteamLibrary.Guard();
            CheckOwner();
            if (HasBackup || Marker(SteamLibrary.Game) != "")
                throw new IOException("检测到旧安装器切换过的游戏。请先恢复原游戏目录。");
        }

        void RequireStageSpace()
        {
            var drive = new DriveInfo(Path.GetPathRoot(Download));
            long existing = package.Sizes.Sum(f => {
                var file = new FileInfo(Path.Combine(Download, f.Key));
                return file.Exists && file.Length == f.Value ? f.Value : 0L;
            });
            if (drive.AvailableFreeSpace < package.Total - existing + 512L * 1024 * 1024)
                throw new IOException("游戏所在磁盘空间不足。首次回退请预留至少 13 GB。");
        }

        string Marker(string dir)
        {
            string file = Path.Combine(dir, Package.Marker);
            Steam.CheckPaths(file);
            return File.Exists(file) ? File.ReadAllText(file) : "";
        }

        // Windows may briefly hold a just-written DLL open. Retry sharing
        // violations only while the source and destination are unchanged.
        internal static void MoveDirectory(string from, string to)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { Directory.Move(from, to); return; }
                catch (IOException ex)
                {
                    int code = ex.HResult & 0xffff;
                    if (attempt >= 14 || (code != 5 && code != 32 && code != 33) ||
                        !Directory.Exists(from) || Directory.Exists(to)) throw;
                    Thread.Sleep(100 * (attempt + 1));
                    Steam.CheckPaths(from, to);
                }
            }
        }

        public void Activate(Action<string> download)
        {
            var steam = SteamLibrary;
            GuardStandalone();
            if (Locked) throw new IOException("已经锁定旧版。");
            if (!Directory.Exists(steam.Work))
            {
                Directory.CreateDirectory(steam.Work);
                Package.NewFile(owner, Encoding.UTF8.GetBytes(steam.Game));
            }

            if (Directory.Exists(Legacy))
            {
                if (Marker(Legacy) != Payload.Hash) throw new IOException("旧版副本标识不匹配，已保留原文件。\n" + Legacy);
                package.Verify(Legacy, report);
                package.CheckMod(Legacy, true);
            }
            else
            {
                if (Marker(Download) == Payload.Hash)
                {
                    // An interruption after Install but before the final rename.
                    package.CheckStage(Download, Data);
                    package.Verify(Download, report);
                    package.CheckMod(Download, false);
                    package.CheckAppId(Download, false);
                }
                else
                {
                    package.CheckStage(Download);
                    RequireStageSpace();
                    foreach (string name in package.Sizes.Keys) Steam.CheckPaths(Path.Combine(Download, name));
                    Directory.CreateDirectory(Download);
                    if (!package.Verified(Download, report)) download(Download);

                    package.CheckStage(Download);
                    package.Verify(Download, report);
                    report("正在安装并核对联机 Mod 1.1.17", 100);
                    // Keep the downloader's resumable data separate from the game.
                    string metadata = Path.Combine(Download, ".DepotDownloader");
                    if (Directory.Exists(metadata))
                        MoveDirectory(metadata, Path.Combine(steam.Work, "cache-" + Guid.NewGuid().ToString("N")));
                    package.Install(Download, Data);
                }
                MoveDirectory(Download, Legacy);
            }
            GuardStandalone();
            package.CheckAppId(Legacy, true);
            report("正在锁定独立联机版", 100);
            Package.NewFile(pin, Encoding.ASCII.GetBytes(Payload.Hash));
        }

        public ProcessStartInfo LaunchInfo()
        {
            GuardStandalone();
            if (!Locked || Marker(Legacy) != Payload.Hash)
                throw new IOException("联机版未锁定或安装标识不匹配。");
            package.CheckLaunch(Legacy);
            var start = new ProcessStartInfo(Path.Combine(Legacy, Steam.Exe)) {
                WorkingDirectory = Legacy, UseShellExecute = false
            };
            start.EnvironmentVariables["SteamAppId"] = Steam.AppId;
            start.EnvironmentVariables["SteamGameId"] = Steam.AppId;
            return start;
        }

        public void Unlock()
        {
            GuardStandalone();
            if (!Locked) throw new IOException("当前未锁定旧版。");
            File.Delete(pin);
        }

        public void RecordCache(string path)
        {
            CheckOwner();
            if (!SteamLibrary.Caches.Contains(path, StringComparer.OrdinalIgnoreCase))
                throw new IOException("下载缓存不在已知的 Steam 库中。");
            if (!File.Exists(cacheReceipt)) Package.NewFile(cacheReceipt, Encoding.UTF8.GetBytes(path));
        }

        public string RecordedCache()
        {
            Steam.CheckPaths(cacheReceipt);
            if (!File.Exists(cacheReceipt)) return null;
            string path = File.ReadAllText(cacheReceipt);
            // Never interpret a receipt as an arbitrary path to delete.
            return SteamLibrary.Caches.FirstOrDefault(p => String.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        }

        void RemoveCopy(string dir)
        {
            if (!Directory.Exists(dir)) return;
            string mark = Marker(dir);
            if (mark != Payload.Hash && (dir == Legacy || File.Exists(Path.Combine(dir, Package.Marker))))
                throw new IOException("安装标识不匹配，已保留目录。\n" + dir);
            package.RemoveFiles(dir, Data, report);
            if (mark == Payload.Hash) File.Delete(Path.Combine(dir, Package.Marker));
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            else MoveDirectory(dir, Path.Combine(SteamLibrary.Work, "preserved-" + Guid.NewGuid().ToString("N")));
        }

        public void Uninstall() { Uninstall(false); }

        public void Uninstall(bool cleanCache)
        {
            GuardStandalone();
            if (!CanRemove) throw new IOException("没有可卸载的联机版文件。");
            if (HasCopy && Marker(Legacy) != Payload.Hash)
                throw new IOException("联机版安装标识不匹配，已保留目录。\n" + Legacy);
            string cache = RecordedCache();
            if (cleanCache)
            {
                if (cache == null || !Directory.Exists(cache))
                    throw new IOException("找不到本次下载的缓存，请选择保留缓存。");
                package.RemoveFiles(cache, Data, report, true);
                if (!Directory.EnumerateFileSystemEntries(cache).Any()) Directory.Delete(cache);
            }
            if (Locked) Unlock();
            RemoveCopy(Legacy);
            RemoveCopy(Download);
            if (cache != null) File.Delete(cacheReceipt);
            if (Directory.Exists(Data) && !Directory.EnumerateFileSystemEntries(Data).Any()) Directory.Delete(Data);
            string work = SteamLibrary.Work;
            if (Directory.EnumerateFileSystemEntries(work).All(p => String.Equals(p, owner, StringComparison.OrdinalIgnoreCase)))
            {
                File.Delete(owner);
                Directory.Delete(work);
            }
        }

        public bool Updated()
        {
            return HasBackup && !Interrupted && (SteamLibrary.ReadState(false) != File.ReadAllText(revision) ||
                File.Exists(Path.Combine(SteamLibrary.Game, "GameAssembly.dll")) || Marker(SteamLibrary.Game) != Payload.Hash);
        }

        public void Restore(bool allowUpdated = false)
        {
            var steam = SteamLibrary;
            steam.Guard();
            CheckOwner();
            if (!HasBackup || !File.Exists(Path.Combine(Original, Steam.Exe)) || !File.Exists(revision))
                throw new IOException("原游戏备份不完整，请检查目录。\n" + Original);
            if (Interrupted)
            {
                MoveDirectory(Original, steam.Game);
                return;
            }
            if (Directory.Exists(Legacy))
                throw new IOException("联机副本和原游戏备份同时存在，已保留两个目录。\n" + Original);

            // Steam can replace a rollback with a newer build. Preserve that
            // installation too, instead of labelling it as a reusable Mono copy.
            steam.ReadState(true, true);
            bool updated = Updated();
            if (updated && !allowUpdated)
                throw new IOException("Steam 已更新游戏。请重新运行安装器确认恢复。");
            string parked = updated ? Path.Combine(steam.Work, "changed-" + Guid.NewGuid().ToString("N")) : Legacy;
            report("正在恢复原游戏目录", 100);
            Exchange(steam.Game, parked, Original, MoveDirectory);
        }

        internal static void Exchange(string game, string parked, string incoming, Action<string, string> move)
        {
            move(game, parked);
            try { move(incoming, game); }
            catch
            {
                if (!Directory.Exists(game)) move(parked, game);
                throw;
            }
        }
    }
}
