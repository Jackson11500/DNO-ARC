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

        public void CheckStage(string root)
        {
            Steam.CheckPaths(root);
            if (!Directory.Exists(root)) return;
            CheckTree(root, root);
        }

        void CheckTree(string root, string dir)
        {
            foreach (var p in Directory.EnumerateFileSystemEntries(dir))
            {
                Steam.CheckPaths(p);
                if (Directory.Exists(p)) { CheckTree(root, p); continue; }
                string name = p.Substring(root.Length + 1);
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

        static void NewFile(string path, byte[] data)
        {
            Steam.CheckPaths(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                f.Write(data, 0, data.Length);
        }

        public void Install(string root, string data)
        {
            Steam.CheckPaths(data);
            Directory.CreateDirectory(data);
            foreach (var file in mod) NewFile(Path.Combine(root, file.Key), file.Value);
            NewFile(Path.Combine(root, @"BepInEx\config\DnoCoop.Room.cfg"),
                Encoding.UTF8.GetBytes("[Room]\r\nMaxPlayers = 6\r\nRequireJoinCode = false\r\n"));
            NewFile(Path.Combine(root, "DnoCoop.Steam.ini"),
                Encoding.UTF8.GetBytes("Format=1\r\nEnabled=true\r\nDataRoot=" + data + "\r\n"));
            CheckMod(root, false);
            NewFile(Path.Combine(root, Marker), Encoding.UTF8.GetBytes(Payload.Hash));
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
