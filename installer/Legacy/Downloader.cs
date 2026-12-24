using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace DnoArc
{
    // Let the desktop Steam client handle account access and Steam Guard.
    // There is no second Steam client or third-party login in this installer.
    static class Downloader
    {
        internal const string Arguments = "+" + Steam.Command;

        static bool Running(string exe)
        {
            foreach (var p in Process.GetProcessesByName("steam"))
            using (p)
            {
                try
                {
                    if (String.Equals(exe, p.MainModule.FileName, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
            return false;
        }

        internal static string EnsureClient(Steam steam, Action<string, int> report, CancellationToken token)
        {
            string exe = Path.Combine(steam.ClientRoot, "steam.exe");
            Steam.CheckPaths(exe);
            if (!File.Exists(exe)) throw new IOException("找不到 Steam 客户端，请先安装并登录 Steam。");
            if (!Running(exe))
                using (Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = steam.ClientRoot, UseShellExecute = false })) { }

            var elapsed = Stopwatch.StartNew();
            while (!Running(exe) || Object.Equals(Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", 0), 0))
            {
                if (elapsed.Elapsed.TotalMinutes >= 5) throw new IOException("请在 Steam 中完成登录，再点重试。");
                report("等待 Steam 启动。请在电脑上登录拥有此游戏的账号。", -1);
                if (token.WaitHandle.WaitOne(1000)) token.ThrowIfCancellationRequested();
            }
            token.ThrowIfCancellationRequested();
            return exe;
        }

        internal static void Start(Steam steam, Action<string, int> report, CancellationToken token)
        {
            string exe = EnsureClient(steam, report, token);
            using (Process.Start(new ProcessStartInfo(exe, Arguments) {
                WorkingDirectory = steam.ClientRoot, UseShellExecute = false, CreateNoWindow = true
            })) { }
        }

        internal static long SpaceNeeded(long total, long staged, long cached, bool sameVolume)
        {
            return Math.Max(0, total - cached) + (sameVolume ? Math.Max(0, total - staged) : 0)
                + 512L * 1024 * 1024;
        }

        static long Bytes(Package package, string root)
        {
            if (!Directory.Exists(root)) return 0;
            return package.Sizes.Sum(f => {
                var file = new FileInfo(Path.Combine(root, f.Key));
                return file.Exists ? Math.Min(f.Value, file.Length) : 0L;
            });
        }

        // Inspect only new Steam console output. Do not copy the log, expose
        // its contents in errors or use messages as proof of a complete depot.
        internal sealed class ConsoleTail
        {
            readonly string path;
            long pos;
            string pending = "";
            public bool Started, Finished;

            public ConsoleTail(string root)
            {
                path = Path.Combine(root, @"logs\console_log.txt");
                var file = new FileInfo(path);
                pos = file.Exists ? file.Length : 0;
            }

            public void Poll()
            {
                string addition;
                try
                {
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (stream.Length < pos) { pos = 0; pending = ""; }
                        if (stream.Length == pos) return;
                        stream.Position = Math.Max(pos, stream.Length - 65536);
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            addition = reader.ReadToEnd();
                            pos = stream.Position;
                        }
                    }
                }
                catch (IOException) { return; }
                catch (UnauthorizedAccessException) { return; }
                string[] lines = (pending + addition).Split('\n');
                pending = lines.Last();
                if (pending.Length > 2048) pending = "";
                foreach (var line in lines.Take(lines.Length - 1))
                {
                    string s = line.ToLowerInvariant();
                    if (s.Contains("downloading depot 1272321") || s.Contains("1272321 is already downloading"))
                        Started = true;
                    if (s.Contains("depot download complete") &&
                        (s.Contains("depot_1272321") || s.Contains("4341634184111553815")))
                        Started = Finished = true;
                    if (s.Contains("command not found: download_depot") ||
                        (s.Contains("depot download failed") && !s.Contains("already downloading")))
                        throw new IOException("Steam 未能下载旧版。请检查网络、游戏所有权和磁盘空间，再点重试。可打开 Steam 控制台查看详情。");
                }
            }
        }

        internal static void Run(Steam steam, Package package, string target, Action<string, int> report,
            CancellationToken token, Action request, int pollMs = 2000, Action<string> recordCache = null)
        {
            token.ThrowIfCancellationRequested();
            string cache = steam.Caches.FirstOrDefault(p => package.Verified(p, report));
            if (cache == null)
            {
                string primary = Path.Combine(steam.ClientRoot, "steamapps", Steam.DepotPath);
                Steam.CheckPaths(primary);
                var drive = new DriveInfo(Path.GetPathRoot(primary));
                bool same = String.Equals(drive.Name, Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase);
                if (drive.AvailableFreeSpace < SpaceNeeded(package.Total, Bytes(package, target), Bytes(package, primary), same))
                    throw new IOException("Steam 缓存盘 " + drive.Name + " 空间不足。首次安装时" +
                        (same ? "请预留 26 GB，供 Steam 下载和安装使用。" : "请在 Steam 和游戏所在磁盘各预留 13 GB。"));

                var log = new ConsoleTail(steam.ClientRoot);
                report("正在连接本机 Steam 客户端", -1);
                // A pre-existing depot, even an incomplete one, is not ours
                // to offer for cleanup. Never put receipts in Steam's cache.
                var missing = steam.Caches.Where(p => !Directory.Exists(p) && !File.Exists(p)).ToArray();
                request();
                var idle = Stopwatch.StartNew();
                long previous = 0;
                DateTime retry = DateTime.MinValue;
                while (cache == null)
                {
                    if (token.WaitHandle.WaitOne(pollMs)) token.ThrowIfCancellationRequested();
                    log.Poll();
                    long bytes = steam.Caches.Max(p => Bytes(package, p));
                    if (bytes != previous) { idle.Restart(); previous = bytes; }
                    if (bytes == package.Total && (log.Finished || DateTime.UtcNow >= retry))
                    {
                        cache = steam.Caches.FirstOrDefault(p => package.Verified(p, report));
                        if (cache != null) break;
                        if (log.Finished) throw new IOException("Steam 报告下载完成，但旧版文件校验失败。请重新下载该版本。");
                        retry = DateTime.UtcNow.AddSeconds(45);
                    }
                    if (idle.Elapsed.TotalMinutes >= 60 || (!log.Started && bytes == 0 && idle.Elapsed.TotalMinutes >= 2))
                        throw new IOException("未检测到新的下载进度。请在 Steam 控制台查看下载状态，完成后点重试。");
                    report(bytes == package.Total ? "Steam 已分配文件空间，正在等待内容写入完成。" :
                        bytes > 0 ? String.Format("Steam 下载中  ·  已检测到 {0:F1} / {1:F1} GB 文件，含预分配空间", bytes / 1e9, package.Total / 1e9) :
                        "已向 Steam 请求旧版，请保持客户端在线。", -1);
                }
                if (recordCache != null && missing.Contains(cache, StringComparer.OrdinalIgnoreCase)) recordCache(cache);
            }
            token.ThrowIfCancellationRequested();
            package.Import(cache, target, report);
        }
    }
}
