using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

namespace DnoArc
{
    static class Downloader
    {
        // SteamRE release 3.4.0, pinned to the Windows x64 WinGet manifest.
        const string ZipName = "DepotDownloader-windows-x64.zip";
        const string Url = "https://github.com/SteamRE/DepotDownloader/releases/download/DepotDownloader_3.4.0/" + ZipName;
        const string AssetUrl = "https://api.github.com/repos/SteamRE/DepotDownloader/releases/assets/253287195";
        const string Sha256 = "41C9E9F0DF54B3AD02E67A11726756E5C73283BD7C2E1B04ACFA5AE4C2ED3767";
        const int ZipBytes = 33474005;

        internal static string Arguments(string target)
        {
            return "-app 1272320 -depot 1272321 -manifest 4341634184111553815 -qr -validate -dir \"" + target + "\"";
        }

        static void Fetch(string url, string zip, Action<string, int> report, CancellationToken token)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Accept = "application/octet-stream";
            request.Timeout = 45000;
            request.ReadWriteTimeout = 45000;
            request.UserAgent = "DNO-ARC-Rollback/1.0";
            using (token.Register(request.Abort))
            using (var response = request.GetResponse())
            using (var source = response.GetResponseStream())
            using (var dest = new FileStream(zip, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[131072];
                int read, last = -1;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    dest.Write(buffer, 0, read);
                    if (dest.Length > ZipBytes) throw new InvalidDataException("下载工具大小不匹配。");
                    int percent = (int)(dest.Length * 100 / ZipBytes);
                    if (percent != last) report("下载 SteamRE 工具  ·  32 MB", last = percent);
                }
            }
        }

        internal static void Extract(string zip, string exe)
        {
            using (var file = File.OpenRead(zip))
            {
                if (file.Length != ZipBytes || Package.Digest(file, SHA256.Create()) != Sha256)
                    throw new InvalidDataException("下载工具校验失败，未运行。请重新下载 SteamRE 3.4.0 的 Windows x64 ZIP。");
                file.Position = 0;
                using (var data = new ZipArchive(file, ZipArchiveMode.Read))
                using (var source = data.GetEntry("DepotDownloader.exe").Open())
                using (var dest = new FileStream(exe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    source.CopyTo(dest);
            }
        }

        public static void Run(string target, Action<string, int> report, CancellationToken token)
        {
            if (Process.GetProcessesByName("DepotDownloader").Length != 0)
                throw new IOException("已有 DepotDownloader 正在运行，请等待下载结束或关闭其窗口后再试。");
            string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DNO-ARC", "3.4.0");
            string temp = Path.Combine(cache, Guid.NewGuid().ToString("N"));
            string zip = Path.Combine(cache, ZipName);
            string bundled = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ZipName);
            string exe = Path.Combine(temp, "DepotDownloader.exe");
            string partial = Path.Combine(temp, "download.zip");
            Steam.CheckPaths(temp, zip);
            Directory.CreateDirectory(temp);
            try
            {
                report("准备 SteamRE 下载工具", -1);
                if (File.Exists(bundled)) Extract(bundled, exe);
                else if (File.Exists(zip)) Extract(zip, exe);
                else
                {
                    try { Fetch(AssetUrl, partial, report, token); }
                    catch (WebException)
                    {
                        token.ThrowIfCancellationRequested();
                        report("正在改用 GitHub Release 下载工具", -1);
                        File.Delete(partial);
                        Fetch(Url, partial, report, token);
                    }
                    Extract(partial, exe);
                    File.Move(partial, zip);
                }
                token.ThrowIfCancellationRequested();
                report("请用 Steam 手机应用扫描新窗口的二维码，等待游戏下载完成", -1);
                // Steam authentication is entirely inside the upstream tool.
                // No username, password, session token or remember flag.
                using (var child = Process.Start(new ProcessStartInfo(exe, Arguments(target)) {
                    UseShellExecute = false, WorkingDirectory = temp, CreateNoWindow = false }))
                {
                    child.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    if (child.ExitCode != 0)
                        throw new IOException("Steam 下载没有完成。请确认账号拥有游戏并能连接 Steam，或使用下方控制台方式。重试时会校验已有文件。");
                }
            }
            finally
            {
                try
                {
                    File.Delete(partial);
                    File.Delete(exe);
                    Directory.Delete(temp, false);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
