using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DnoArc
{
    sealed class Steam
    {
        public const string AppId = "1272320";
        public const string GameName = "Diplomacy is Not an Option";
        const string WorkName = "DNO-ARC-26811847";
        const string Manifest = "appmanifest_" + AppId + ".acf";
        public const string Exe = GameName + ".exe";
        public const string DepotPath = @"content\app_1272320\depot_1272321";
        public const string Command = "download_depot 1272320 1272321 4341634184111553815";
        public readonly string Apps, Game, Work, ClientRoot;
        public readonly string[] Caches;
        readonly string[] libraries;
        readonly string acf;

        public static Steam Detect()
        {
            string root = (string)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null)
                ?? (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null);
            if (String.IsNullOrEmpty(root)) throw new IOException("找不到 Steam。请先安装并登录 Windows 版 Steam。");
            string apps = Path.Combine(Path.GetFullPath(root), "steamapps");
            string vdf = Path.Combine(apps, "libraryfolders.vdf");
            return Find(apps, File.Exists(vdf) ? File.ReadAllText(vdf) : "");
        }

        public static Steam Find(string apps, string vdf)
        {
            apps = Path.GetFullPath(apps).TrimEnd('\\');
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { apps };
            foreach (Match match in Regex.Matches(vdf, @"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase))
            {
                string path = match.Groups[1].Value.Replace(@"\\", @"\");
                if (Path.IsPathRooted(path)) paths.Add(Path.GetFullPath(Path.Combine(path, "steamapps")));
            }
            // A later Steam install, move or uninstall must not strand our copy
            // (or a backup made by 1.0.x) in another library.
            string[] existing = paths.Where(p => Directory.Exists(Path.Combine(p, WorkName))).ToArray();
            string[] found = paths.Where(p => File.Exists(Path.Combine(p, Manifest))).ToArray();
            if (existing.Length > 1 || (existing.Length == 0 && found.Length > 1))
                throw new IOException("多个 Steam 库都有安装记录。请先检查游戏和联机版目录，已停止操作。");
            return new Steam(existing.FirstOrDefault() ?? found.FirstOrDefault() ?? apps, apps, paths.ToArray());
        }

        Steam(string apps, string clientApps, string[] paths)
        {
            Apps = Path.GetFullPath(apps);
            ClientRoot = Path.GetDirectoryName(Path.GetFullPath(clientApps).TrimEnd('\\'));
            libraries = paths;
            Caches = paths.Select(p => Path.Combine(p, DepotPath)).ToArray();
            acf = Path.Combine(Apps, Manifest);
            Game = Path.Combine(Apps, "common", GameName);
            Work = Path.Combine(Apps, WorkName);
            CheckPaths(Game, Work, acf);
            if (!Directory.Exists(Work) && File.Exists(acf)) ReadState(false);
        }

        public bool HasGame
        {
            get { return libraries.Any(p => File.Exists(Path.Combine(p, Manifest)) &&
                File.Exists(Path.Combine(p, "common", GameName, Exe))); }
        }

        public string OriginalUri { get { return (HasGame ? "steam://run/" : "steam://install/") + AppId; } }

        public static void CheckPaths(params string[] paths)
        {
            foreach (string path in paths)
            for (string p = Path.GetFullPath(path); p != null; p = Path.GetDirectoryName(p))
            {
                if (p.Length >= 260) throw new IOException("安装路径过长，请用 Steam 移到路径较短的库。\n" + p);
                try
                {
                    if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("为避免写到其他位置，不能使用链接目录或文件。\n" + p);
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }

        static string Field(string text, string key)
        {
            var matches = Regex.Matches(text, "\"" + key + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
            if (matches.Count != 1) throw new IOException("Steam 清单缺少唯一的 " + key + "。请完成 Steam 更新后重试。");
            return matches[0].Groups[1].Value;
        }

        public string ReadState(bool ready, bool restoring = false)
        {
            string text = File.ReadAllText(acf);
            if (Field(text, "appid") != AppId || Field(text, "installdir") != GameName)
                throw new IOException("Steam 的游戏目录和应用编号不匹配，已停止。");
            string build = Field(text, "buildid");
            if (!Regex.IsMatch(build, "^[0-9]+$")) throw new IOException("Steam 版本号无效。");
            string flags = Field(text, "StateFlags");
            if (ready && flags != "4")
            {
                // An update may be queued while the old game is active.
                // Restore before it starts, with the Steam client closed.
                if (!restoring || (flags != "6" && flags != "1030"))
                    throw new IOException("请先在 Steam 完成此游戏的下载或更新，待游戏显示可启动后再试。");
                if (Process.GetProcessesByName("steam").Length != 0)
                    throw new IOException("Steam 已安排更新。请先完全退出 Steam，再运行本程序恢复原目录。");
            }
            return build;
        }

        public void Guard()
        {
            CheckPaths(Game, Work, acf);
            if (Process.GetProcessesByName(GameName).Length != 0)
                throw new IOException("请先完全退出游戏。安装器不会关闭正在运行的游戏。");
            string self = System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (self.StartsWith(Game + "\\", StringComparison.OrdinalIgnoreCase) ||
                self.StartsWith(Work + "\\", StringComparison.OrdinalIgnoreCase))
                throw new IOException("请把安装器移到下载目录或桌面后再运行。");
        }
    }
}
