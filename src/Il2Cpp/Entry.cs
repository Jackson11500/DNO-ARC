using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using DnoCoop.Il2Cpp;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

[assembly: AssemblyVersion("1.2.9.0")]
namespace Doorstop
{
    public static class Entrypoint
    {
        // Only the thread that entered through Unity's player can dispatch this
        // timer. No worker thread calls Unity, and no other window is selected.
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate void Callback(P hwnd, uint message, UIntPtr id, uint ticks);
        [DllImport("user32.dll", SetLastError=true)]
        static extern UIntPtr SetTimer(P hwnd, UIntPtr id, uint ms, Callback callback);
        [DllImport("user32.dll")]
        static extern bool KillTimer(P hwnd, UIntPtr id);
        static readonly Callback callback = Poll;
        static readonly Stopwatch clock = new Stopwatch();
        static readonly string[] dependencies = { "DnoCoop.Core", "DnoCoop.Transport", "LiteNetLib" };
        static string root, libs, logFile, fingerprint, data;
        static UIntPtr timer;
        static int started, busy;
        static long nextSearch;
        static bool verified, waiting;
        static Menu menu;
        static FrameProbe frameProbe;
        static RootDispatch rootProbe;
        static bool inspected;
        static NativeMatch match;
        // Only an installed native adapter may supply this factory. Without
        // it, both the room handshake and the UI remain selection-only.
        internal static Func<bool,P,string,NativeMatch> MatchFactory {get;set;}

        internal static NativeMatch PrepareMatch(bool host,P owner)
        {
            if(match!=null)throw new InvalidOperationException("Previous world is still unloading");
            var factory=MatchFactory;
            return factory==null?null:factory(host,owner,data);
        }

        internal static void EnterMatch(NativeMatch prepared,ref Room room)
        {
            if(match!=null || prepared==null)throw new InvalidOperationException("No prepared world");
            prepared.Claim(ref room,clock.ElapsedMilliseconds);
            match=prepared;
        }

        internal static void CancelMatch(NativeMatch prepared)
        {
            if(prepared==null)return;
            if(match!=null || prepared.Claimed)throw new InvalidOperationException("Conflicting world owner");
            if(prepared.Poll(clock.ElapsedMilliseconds,false,true))match=prepared;
        }

        static void PollMatch(bool cancel)
        {
            TickProbe(true);
            if(match.Poll(clock.ElapsedMilliseconds,frameProbe==null && rootProbe==null,cancel))return;
            match=null;
            nextSearch=clock.ElapsedMilliseconds+500;
        }

        internal static void InspectLobby()
        {
            if (inspected) return;
            inspected = true;
            try { NativeSaveCodec.InspectSample(Log); }
            catch (Exception ex) { Log("Sample unavailable: " + ex.Message); }
            try { NativeSaveCodec.InspectLayout(Log,NativeSaveCodec.SeedLocalSample,
                plain=>NativeSaveCodec.CheckRebuild(plain,Log)); }
            catch (Exception ex) { Log("Native layout unavailable: " + ex.GetType().Name); }
            try { frameProbe = FrameProbe.Begin(clock.ElapsedMilliseconds,Log); }
            catch (Exception ex) { Log("Frame observer unavailable: " + ex.Message); }
        }
        internal static void CancelObservation() { TickProbe(true); }
        static void TickProbe(bool cancel)
        {
            long now = clock.ElapsedMilliseconds;
            if (rootProbe != null && !rootProbe.Poll(now,cancel)) rootProbe = null;
            if (frameProbe == null || frameProbe.Poll(now,cancel)) return;
            bool observe = !cancel && frameProbe.CanObserveRoots;
            frameProbe = null;
            if (!observe || rootProbe != null) return;
            try { rootProbe = RootDispatch.Observe(now,Log); }
            catch (Exception ex) { Log("Root observer unavailable: " + ex.GetType().Name); }
        }

        internal static string ReadDataRoot(string directory)
        {
            string path = Path.Combine(directory, "DnoCoop.Steam.ini");
            if (!File.Exists(path) || new FileInfo(path).Length > 16384) return null;
            var config = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                int pos = line.IndexOf('=');
                if (pos <= 0) return null;
                string key = line.Substring(0, pos).Trim();
                if (config.ContainsKey(key)) return null;
                config.Add(key, line.Substring(pos+1).Trim());
            }
            string format, enabled, data;
            if (!config.TryGetValue("Format", out format) || format != "1" ||
                !config.TryGetValue("Enabled", out enabled) || enabled != "true" ||
                !config.TryGetValue("DataRoot", out data) || !Path.IsPathRooted(data) ||
                Path.GetPathRoot(data).Length < 3) return null;
            string target = Path.GetFullPath(data).TrimEnd('\\') + "\\";
            string game = Path.GetFullPath(directory).TrimEnd('\\') + "\\";
            if (target == Path.GetPathRoot(target) ||
                target.StartsWith(game, StringComparison.OrdinalIgnoreCase) ||
                game.StartsWith(target, StringComparison.OrdinalIgnoreCase)) return null;
            return target;
        }

        public static void Start()
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                if (!string.Equals(Path.GetFileName(exe), "Diplomacy is Not an Option.exe",
                    StringComparison.OrdinalIgnoreCase) || IntPtr.Size != 8) return;
                if (Interlocked.Exchange(ref started,1) != 0) return;
                root = Path.GetDirectoryName(exe);
                data = ReadDataRoot(root);
                if (data == null) return;
                string dir = Path.Combine(data, "artifacts", "il2cpp");
                Directory.CreateDirectory(dir);
                logFile = Path.Combine(dir, "entry.log");
                Log("CoreCLR " + Environment.Version + " / DnoCoop " + typeof(Entrypoint).Assembly.GetName().Version);
                libs = Path.Combine(root, "BepInEx", "plugins", "DnoCoop");
                AppDomain.CurrentDomain.AssemblyResolve += Resolve;
                clock.Start();
                timer = SetTimer(P.Zero, UIntPtr.Zero, 40, callback);
                if (timer == UIntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                Log("Waiting for Unity main thread");
            }
            catch (Exception ex) { Log("Entry: " + ex); }
        }

        static Assembly Resolve(object sender, ResolveEventArgs request)
        {
            string name = new AssemblyName(request.Name).Name;
            if (Array.IndexOf(dependencies, name) < 0) return null;
            return Assembly.LoadFrom(Path.Combine(libs, name + ".dll"));
        }

        internal static string Fingerprint()
        {
            if (fingerprint != null) return fingerprint;
            var files = new List<string> {
                Path.Combine(root, "GameAssembly.dll"),
                Path.Combine(root, @"Diplomacy is Not an Option_Data\il2cpp_data\Metadata\global-metadata.dat"),
                typeof(Entrypoint).Assembly.Location
            };
            foreach (string name in dependencies) files.Add(Path.Combine(libs, name + ".dll"));
            using (var sha = SHA256.Create())
            {
                var bytes = new List<byte>();
                foreach (string path in files)
                    using (var input = File.OpenRead(path)) bytes.AddRange(sha.ComputeHash(input));
                fingerprint = BitConverter.ToString(sha.ComputeHash(bytes.ToArray())).Replace("-", "");
            }
            return fingerprint;
        }

        internal static void Log(string message)
        {
            try
            {
                if (logFile == null) return;
                if (File.Exists(logFile) && new FileInfo(logFile).Length > 131072)
                    File.WriteAllText(logFile, "");
                File.AppendAllText(logFile, DateTime.Now.ToString("s") + " " + message + Environment.NewLine);
            }
            catch { }
        }

        static void Poll(P hwnd, uint message, UIntPtr id, uint ticks)
        {
            if (id != timer || timer == UIntPtr.Zero || clock.ElapsedMilliseconds < nextSearch ||
                Interlocked.Exchange(ref busy,1) != 0) return;
            try
            {
                if (!verified)
                {
                    if (!N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")))
                        throw new InvalidOperationException("Not the Unity main thread");
                    verified = true;
                    Log("Unity main thread verified");
                }
                bool playing=N.Bool(N.Static("UnityEngine.Application","get_isPlaying"));
                if(match!=null)
                {
                    PollMatch(!playing);
                    return;
                }
                if (!playing || N.Int(N.Static("UnityEngine.Time","get_frameCount")) < 10)
                {
                    TickProbe(true);
                    nextSearch = clock.ElapsedMilliseconds + 500;
                    return;
                }
                TickProbe(false);
                if (menu != null)
                {
                    if (menu.Tick()) return;
                    TickProbe(true);
                    menu.Dispose();
                    menu = null;
                    Log("Menu detached");
                    if(match!=null)return;
                }
                nextSearch = clock.ElapsedMilliseconds + 500;
                menu = Menu.TryAttach(root);
                if (menu != null)
                {
                    Log("Multiplayer entry attached");
                    try { WorldBindings.InspectOnce(Log); NativeStart.Inspect(Log); NativeCapture.Inspect(Log);
                        NativeSaveCodec.Inspect(Log); NativeSystems.Inspect(Log); NativeLoad.Inspect(Log); }
                    catch (Exception ex) { Log("World probe failed " + ex.GetType().Name); }
                }
                else if (!waiting) { waiting = true; Log("Waiting for MainMenu.optionsButton"); }
            }
            catch (Exception ex)
            {
                try { if (menu != null) menu.Dispose(); } catch { }
                menu = null;
                if(match!=null)
                {
                    // Even on observer failure, retain the cleanup timer until
                    // the original roots and world release have been confirmed.
                    if(!match.Closing)Log("Match interrupted error="+ex.GetType().Name);
                    if(!match.Poll(clock.ElapsedMilliseconds,false,true))match=null;
                    nextSearch=clock.ElapsedMilliseconds+500;
                    return;
                }
                try { TickProbe(true); } catch { }
                KillTimer(P.Zero,timer);
                timer = UIntPtr.Zero;
                Log("Menu disabled: " + ex);
            }
            finally { Interlocked.Exchange(ref busy,0); }
        }
    }
}
