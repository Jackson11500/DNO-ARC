using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace DnoArc
{
    sealed class Package
    {
        public const string Marker = ".dno-arc-26811847";
        const string AppFile = "steam_appid.txt";
        public readonly Dictionary<string, long> Sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, byte[]> mod = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        public long Total { get { return Sizes.Values.Sum(); } }

        public static string Digest(Stream input, HashAlgorithm algorithm)
        {
            using (algorithm) return BitConverter.ToString(algorithm.ComputeHash(input)).Replace("-", "");
        }

        public static Package Load()
        {
            var assembly = Assembly.GetExecutingAssembly();
            using (var reader = new StreamReader(assembly.GetManifestResourceStream("files")))
            using (var stream = assembly.GetManifestResourceStream("mod"))
            {
                if (Digest(stream, SHA256.Create()) != Payload.Hash) throw new InvalidDataException("Mod 包校验失败，请重新下载安装器。");
                stream.Position = 0;
                return new Package(reader, stream);
            }
        }

        static string Relative(string path)
        {
            path = path.Replace('/', '\\');
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOfAny(":*?".ToCharArray()) >= 0 ||
                path.Split('\\').Any(s => s.Length == 0 || s.EndsWith(".") || s.EndsWith(" ")))
                throw new InvalidDataException("文件名无效。");
            return path;
        }

        internal Package(TextReader list, Stream payload)
        {
            string line;
            while ((line = list.ReadLine()) != null)
            {
                string[] parts = line.Split('\t');
                string name = Relative(parts[2]);
                Sizes.Add(name, Int64.Parse(parts[1]));
                hashes.Add(name, parts[0]);
            }
            using (var zip = new ZipArchive(payload, ZipArchiveMode.Read))
            foreach (var entry in zip.Entries)
            {
                string path = Relative(entry.FullName);
                if (Sizes.ContainsKey(path)) throw new InvalidDataException("Mod 和游戏路径重叠。");
                using (var data = new MemoryStream())
                using (var source = entry.Open())
                {
                    source.CopyTo(data);
                    mod.Add(path, data.ToArray());
                }
            }
        }

        public bool Complete(string root)
        {
            return Directory.Exists(root) && Sizes.All(f => {
                var file = new FileInfo(Path.Combine(root, f.Key));
                return file.Exists && file.Length == f.Value;
            });
        }

        // Steam may preallocate the entire depot before writing its contents.
        // Do not copy it based on file lengths or a console message alone.
        public bool Verified(string root, Action<string, int> report)
        {
            if (!Complete(root)) return false;
            try { VerifyFiles(root, report); return true; }
            catch (InvalidDataException) { return false; }
            catch (IOException ex)
            {
                int code = ex.HResult & 0xffff;
                if (code == 2 || code == 3 || code == 32 || code == 33) return false;
                throw;
            }
        }

        public void CheckStage(string root, string installedData = null)
        {
            Steam.CheckPaths(root);
            if (!Directory.Exists(root)) return;
            CheckTree(root, root, installedData == null ? null : Components(installedData));
        }

        void CheckTree(string root, string dir, Dictionary<string, byte[]> installed)
        {
            foreach (var p in Directory.EnumerateFileSystemEntries(dir))
            {
                Steam.CheckPaths(p);
                if (Directory.Exists(p)) { CheckTree(root, p, installed); continue; }
                string name = p.Substring(root.Length + 1);
                if (installed != null && (name == Marker || installed.ContainsKey(name))) continue;
                if (!Sizes.ContainsKey(name) && !name.StartsWith(".DepotDownloader\\", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("下载目录含有未知文件，已停止。请将此目录另存后重试。\n" + root + "\n" + name);
            }
        }

        // Copy only entries in the pinned depot. A Steam console folder can
        // contain leftover files from a different build or a previous attempt.
        public void Import(string from, string to, Action<string, int> report)
        {
            long copied = 0;
            foreach (var entry in Sizes)
            {
                string src = Path.Combine(from, entry.Key), dst = Path.Combine(to, entry.Key);
                Steam.CheckPaths(src, dst);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                report("正在导入 Steam 下载的旧版文件", (int)(copied * 100 / Total));
                File.Copy(src, dst, true);
                copied += entry.Value;
            }
        }

        public void Verify(string root, Action<string, int> report)
        {
            foreach (string name in new[] { "GameAssembly.dll", Steam.GameName + @"_Data\il2cpp_data\Metadata\global-metadata.dat" })
                if (File.Exists(Path.Combine(root, name))) throw new IOException("旧版目录混有 IL2CPP 文件，已停止切换。");
            VerifyFiles(root, report);
        }

        void VerifyFiles(string root, Action<string, int> report)
        {
            long verified = 0;
            foreach (var entry in Sizes)
            {
                string path = Path.Combine(root, entry.Key);
                Steam.CheckPaths(path);
                report("正在核对 Steam 文件  ·  Build 26811847", (int)(verified * 100 / Total));
                using (var input = File.OpenRead(path))
                    if (input.Length != entry.Value || Digest(input, SHA1.Create()) != hashes[entry.Key])
                        throw new InvalidDataException("旧版文件校验失败，请重试下载。\n" + entry.Key);
                verified += entry.Value;
            }
        }

        internal static void NewFile(string path, byte[] data)
        {
            Steam.CheckPaths(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                f.Write(data, 0, data.Length);
        }

        Dictionary<string, byte[]> Components(string data)
        {
            return new Dictionary<string, byte[]>(mod, StringComparer.OrdinalIgnoreCase) {
                { @"BepInEx\config\DnoCoop.Room.cfg", Encoding.UTF8.GetBytes("[Room]\r\nMaxPlayers = 6\r\nRequireJoinCode = false\r\n") },
                { "DnoCoop.Steam.ini", Encoding.UTF8.GetBytes("Format=1\r\nEnabled=true\r\nDataRoot=" + data + "\r\n") },
                { AppFile, Encoding.ASCII.GetBytes(Steam.AppId) }
            };
        }

        public void Install(string root, string data)
        {
            Steam.CheckPaths(data);
            Directory.CreateDirectory(data);
            foreach (var file in Components(data)) NewFile(Path.Combine(root, file.Key), file.Value);
            CheckMod(root, false);
            NewFile(Path.Combine(root, Marker), Encoding.UTF8.GetBytes(Payload.Hash));
        }

        // Steamworks looks in the working directory for launches outside
        // the Steam library. Copies restored from 1.0.x do not have this yet.
        public void CheckAppId(string root, bool migrate)
        {
            string path = Path.Combine(root, AppFile);
            Steam.CheckPaths(path);
            if (migrate && !File.Exists(path)) NewFile(path, Encoding.ASCII.GetBytes(Steam.AppId));
            if (!File.Exists(path) || File.ReadAllText(path).Trim() != Steam.AppId)
                throw new IOException("联机版的 Steam 应用编号不匹配，已停止。");
        }

        // Recheck executable code on launch without rereading 12 GB of assets.
        public void CheckLaunch(string root)
        {
            CheckAppId(root, false);
            CheckMod(root, true);
            if (!Complete(root) || File.Exists(Path.Combine(root, "GameAssembly.dll")))
                throw new IOException("联机版目录缺少文件或混有新版文件。请卸载联机版后重装。");
            foreach (string name in Sizes.Keys)
            {
                string path = Path.Combine(root, name);
                Steam.CheckPaths(path);
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    using (var input = File.OpenRead(path))
                        if (Digest(input, SHA1.Create()) != hashes[name])
                            throw new InvalidDataException("联机版文件校验失败。\n" + name);
            }
        }

        // Only remove files we can identify by path AND content. The caller
        // parks remaining settings, saves and unknown files outside mono.
        public void RemoveFiles(string root, string data, Action<string, int> report, bool depotOnly = false)
        {
            var components = depotOnly ? new Dictionary<string, byte[]>() : Components(data);
            var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var matched = new List<FileInfo>();
            var files = Sizes.Keys.Concat(components.Keys).ToArray();
            if (depotOnly) CheckStage(root);
            int index = 0;
            foreach (string name in files)
            {
                string path = Path.Combine(root, name);
                Steam.CheckPaths(path);
                for (string dir = Path.GetDirectoryName(path); dir != root; dir = Path.GetDirectoryName(dir))
                    dirs.Add(dir);
                report(depotOnly ? "正在核对本次下载的 Steam 缓存" : "正在核对待卸载文件", index++ * 100 / files.Length);
                var file = new FileInfo(path);
                if (!file.Exists) continue;
                byte[] bytes;
                if (components.TryGetValue(name, out bytes))
                {
                    if (file.Length != bytes.Length || !File.ReadAllBytes(path).SequenceEqual(bytes)) continue;
                }
                else
                {
                    using (var input = file.OpenRead())
                        if (input.Length != Sizes[name] || Digest(input, SHA1.Create()) != hashes[name]) continue;
                }
                matched.Add(file);
            }
            if (depotOnly && matched.Count != files.Length)
                throw new IOException("Steam 缓存已变化，未清理。请重试卸载并选择保留缓存。");
            report(depotOnly ? "正在清理已核对的下载缓存" : "正在移除联机版文件", 100);
            foreach (var file in matched)
            {
                Steam.CheckPaths(file.FullName);
                var current = new FileInfo(file.FullName);
                if (!current.Exists || current.LastWriteTimeUtc != file.LastWriteTimeUtc || current.Length != file.Length)
                    throw new IOException("文件在检查后发生变化，已停止清理。\n" + file.FullName);
                current.Delete();
            }
            foreach (string dir in dirs.OrderByDescending(p => p.Length))
            {
                Steam.CheckPaths(dir);
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
        }

        public void CheckMod(string root, bool reuse)
        {
            foreach (var file in mod)
            {
                if (reuse && file.Key.StartsWith(@"BepInEx\config\", StringComparison.OrdinalIgnoreCase)) continue;
                string path = Path.Combine(root, file.Key);
                Steam.CheckPaths(path);
                if (!File.ReadAllBytes(path).SequenceEqual(file.Value))
                    throw new InvalidDataException("Mod 文件校验失败。\n" + file.Key);
            }
            string ini = Path.Combine(root, "DnoCoop.Steam.ini");
            Steam.CheckPaths(ini);
            if (!File.Exists(ini)) throw new InvalidDataException("缺少旧版 Mod 配置。");
        }
    }
}
