using System;
using System.IO;
using System.Linq;

namespace DnoArc
{
    // All directories are in a single Steam library. No original file is
    // edited or removed. Directory names also record the intermediate state:
    // if common\<game> is missing, Original is always the safe recovery source.
    sealed class Switch
    {
        public readonly Steam SteamLibrary;
        public readonly string Original, Legacy, Data, Download;
        readonly string owner, revision;
        readonly Package package;
        readonly Action<string, int> report;
        public bool HasBackup { get { return Directory.Exists(Original); } }
        public bool Interrupted { get { return HasBackup && !Directory.Exists(SteamLibrary.Game); } }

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
            CheckOwner();
            if (!Interrupted && !File.Exists(Path.Combine(steam.Game, Steam.Exe)))
                throw new IOException("找不到游戏主程序，请先在 Steam 中完成安装。");
        }

        void CheckOwner()
        {
            Steam.CheckPaths(owner, Original, Legacy, Download, Data, revision);
            if (Directory.Exists(SteamLibrary.Work) &&
                (!File.Exists(owner) || !String.Equals(File.ReadAllText(owner), SteamLibrary.Game, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("备份目录归属不明，已停止。\n" + SteamLibrary.Work);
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

        public void Activate(Action<string> download)
        {
            var steam = SteamLibrary;
            steam.Guard();
            CheckOwner();
            string current = steam.ReadState(true);
            if (HasBackup || Marker(steam.Game) != "" || !File.Exists(Path.Combine(steam.Game, Steam.Exe)))
                throw new IOException("当前游戏或备份状态已改变，请重新运行安装器。");
            if (!Directory.Exists(steam.Work))
            {
                Directory.CreateDirectory(steam.Work);
                File.WriteAllText(owner, steam.Game);
            }

            if (Directory.Exists(Legacy))
            {
                if (Marker(Legacy) != Payload.Hash) throw new IOException("旧版副本标识不匹配，已保留原文件。\n" + Legacy);
                package.Verify(Legacy, report);
                package.CheckMod(Legacy, true);
            }
            else
            {
                package.CheckStage(Download);
                RequireStageSpace();
                foreach (string name in package.Sizes.Keys) Steam.CheckPaths(Path.Combine(Download, name));
                Directory.CreateDirectory(Download);
                var cache = steam.Caches.FirstOrDefault(package.Complete);
                if (cache != null) package.Import(cache, Download, report);
                else download(Download);

                package.CheckStage(Download);
                package.Verify(Download, report);
                report("正在安装并核对联机 Mod 1.1.17", 100);
                // Keep the downloader's resumable data separate from the game.
                string metadata = Path.Combine(Download, ".DepotDownloader");
                if (Directory.Exists(metadata))
                    Directory.Move(metadata, Path.Combine(steam.Work, "cache-" + Guid.NewGuid().ToString("N")));
                try
                {
                    package.Install(Download, Data);
                    Directory.Move(Download, Legacy);
                }
                catch
                {
                    // Never mix a partially written mod with a later download.
                    if (Directory.Exists(Download))
                        Directory.Move(Download, Path.Combine(steam.Work, "incomplete-" + Guid.NewGuid().ToString("N")));
                    throw;
                }
            }
            steam.Guard();
            CheckOwner();
            if (steam.ReadState(true) != current || !File.Exists(Path.Combine(steam.Game, Steam.Exe)))
                throw new IOException("准备期间 Steam 更新了游戏，请重新运行安装器。");
            File.WriteAllText(revision, current);
            report("正在备份原目录并切换版本", 100);
            Exchange(steam.Game, Original, Legacy, Directory.Move);
        }

        public bool Updated()
        {
            return HasBackup && !Interrupted && (SteamLibrary.ReadState(false) != File.ReadAllText(revision) ||
                File.Exists(Path.Combine(SteamLibrary.Game, "GameAssembly.dll")));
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
                Directory.Move(Original, steam.Game);
                return;
            }
            if (Directory.Exists(Legacy) || Marker(steam.Game) != Payload.Hash)
                throw new IOException("当前目录并非此安装器启用的联机版，已保留备份。\n" + Original);

            // Steam can replace a rollback with a newer build. Preserve that
            // installation too, instead of labelling it as a reusable Mono copy.
            steam.ReadState(true, true);
            bool updated = Updated();
            if (updated && !allowUpdated)
                throw new IOException("Steam 已更新游戏。请重新运行安装器确认恢复。");
            string parked = updated ? Path.Combine(steam.Work, "changed-" + Guid.NewGuid().ToString("N")) : Legacy;
            report("正在恢复原游戏目录", 100);
            Exchange(steam.Game, parked, Original, Directory.Move);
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
