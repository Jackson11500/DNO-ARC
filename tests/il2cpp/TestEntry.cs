using System;
using System.IO;
using System.Reflection;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Linq;
using System.Diagnostics;
using System.Threading;

static class TestEntry
{
    const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    static Type entry;
    static int checks;

    static object Invoke(string name, params object[] args)
    {
        return entry.GetMethod(name, Static).Invoke(null, args);
    }

    static void Check(bool ok, string text)
    {
        if (!ok) throw new Exception(text);
        Console.WriteLine("PASS " + text);
        ++checks;
    }

    static int FreePort()
    {
        using (var s = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            return ((IPEndPoint)s.Client.LocalEndPoint).Port;
    }

    // Construct test catalog descriptors using the type actually resolved by
    // the built plugin. The runner has no private copy of Core or Transport.
    static T Local<T>(int map, int difficulty)
    {
        var type = typeof(T);
        object value = Activator.CreateInstance(type);
        var kind = type.GetField("Kind");
        kind.SetValue(value, Enum.Parse(kind.FieldType, "Map"));
        type.GetField("Map").SetValue(value, map);
        type.GetField("Difficulty").SetValue(value, difficulty);
        type.GetField("MapContentHash").SetValue(value, new string('D', 64));
        return (T)value;
    }

    static void Main()
    {
        Check(Environment.Version.Major == 8, "CoreCLR " + Environment.Version);
        string fixture = AppDomain.CurrentDomain.BaseDirectory;
        if (!new DirectoryInfo(fixture).Name.StartsWith("fixture-", StringComparison.Ordinal))
            throw new InvalidOperationException("TestEntry must be staged in a fresh test fixture");
        string root = Path.Combine(fixture, "root"), data = Path.Combine(fixture, "data");
        string libs = Path.Combine(root, @"BepInEx\plugins\DnoCoop");
        string plugin = Path.Combine(root, @"BepInEx\DnoCoopSupport\Il2Cpp\DnoCoop.Il2Cpp.dll");
        var assembly = Assembly.LoadFrom(plugin);
        entry = assembly.GetType("Doorstop.Entrypoint", true);
        Check(assembly.Location == plugin, "built plugin loaded from separate support directory");
        string cfg = Path.Combine(root, "DnoCoop.Steam.ini");
        Check(!File.Exists(cfg) && Invoke("ReadDataRoot", root) == null, "absent config disabled");
        File.WriteAllText(cfg, "Format=1\nEnabled=false\nDataRoot=" + data);
        Check(Invoke("ReadDataRoot", root) == null, "explicitly disabled");
        File.WriteAllText(cfg, "Format=1\nEnabled=true\nDataRoot=" + Path.Combine(root, "nested"));
        Check(Invoke("ReadDataRoot", root) == null, "nested data directory rejected");
        File.WriteAllText(cfg, "Format=1\nEnabled=true\nDataRoot=" + data);
        Check((string)Invoke("ReadDataRoot", root) == data + "\\", "separate data directory enabled");

        // Fake byte inputs to Fingerprint only. No game library is ever loaded.
        string native = Path.Combine(root, "GameAssembly.dll");
        string metadata = Path.Combine(root, @"Diplomacy is Not an Option_Data\il2cpp_data\Metadata\global-metadata.dat");
        Directory.CreateDirectory(Path.GetDirectoryName(metadata));
        using (var output = File.Open(native, FileMode.CreateNew)) output.WriteByte(1);
        using (var output = File.Open(metadata, FileMode.CreateNew)) output.WriteByte(2);
        entry.GetField("root", Static).SetValue(null, root);
        entry.GetField("libs", Static).SetValue(null, libs);
        string[] names = { "DnoCoop.Core", "DnoCoop.Transport", "LiteNetLib" };
        var files = new[] { native, metadata, plugin }.Concat(names.Select(n => Path.Combine(libs, n + ".dll")));
        string fingerprint = (string)Invoke("Fingerprint");
        string nativeHash,adapterHash;
        using (var sha = SHA256.Create())
        {
            byte[] hashes = files.SelectMany(f => sha.ComputeHash(File.ReadAllBytes(f))).ToArray();
            nativeHash=BitConverter.ToString(sha.ComputeHash(hashes.Take(64).ToArray())).Replace("-","");
            adapterHash=BitConverter.ToString(sha.ComputeHash(hashes.Skip(64).ToArray())).Replace("-","");
            Check(fingerprint == BitConverter.ToString(sha.ComputeHash(hashes)).Replace("-", ""), "six fingerprint inputs match");
        }
        var resolver = (ResolveEventHandler)Delegate.CreateDelegate(typeof(ResolveEventHandler), entry.GetMethod("Resolve", Static));
        Check(resolver(null, new ResolveEventArgs("DnoCoop.Runtime")) == null &&
            resolver(null, new ResolveEventArgs("DnoCoop.GameAdapter")) == null &&
            resolver(null, new ResolveEventArgs("LiteNetLib.Other")) == null, "foreign dependencies refused");
        AppDomain.CurrentDomain.AssemblyResolve += resolver;
        try
        {
            var build=entry.GetField("build",Static).GetValue(null);
            var buildType=build.GetType();
            var forMap=buildType.GetMethod("ForMap",BindingFlags.NonPublic|BindingFlags.Instance);
            Func<string,object> manifest=hash=>forMap.Invoke(build,new object[]{hash});
            var first=manifest(new string('E',64));
            var next=manifest(new string('F',64));
            Func<object,string,string> getHash=(m,key)=>(string)m.GetType().GetField(key).GetValue(m);
            Check(getHash(first,"GameHash")==nativeHash && getHash(first,"AdapterHash")==adapterHash,
                "manifest separates local game and plugin inputs");
            Check(getHash(next,"SchemaHash").Length==64 && getHash(next,"SchemaHash")!=new string('0',64) &&
                getHash(first,"SchemaHash")==getHash(next,"SchemaHash") && getHash(first,"ContentHash")==new string('E',64) &&
                getHash(next,"ContentHash")==new string('F',64),"map revision cannot mutate previous manifest");
            bool refused=false;
            try {manifest(new string('0',64));}
            catch(TargetInvocationException e) {refused=e.InnerException is InvalidDataException;}
            Check(refused,"no zero catalog identity");
            Check(Invoke("PrepareMatch",true,(IntPtr)1)==null && Invoke("PrepareMatch",false,(IntPtr)1)==null,
                "no host or guest match without a native adapter");
            Type room = assembly.GetType("DnoCoop.Il2Cpp.Room", true);
            MethodInfo tick = room.GetMethod("Tick"), status = room.GetMethod("Status");
            int port = FreePort();
            using (var host = (IDisposable)Activator.CreateInstance(room, root, "甲", fingerprint))
            using (var guest = (IDisposable)Activator.CreateInstance(room, root, "乙", fingerprint))
            {
                var configure = room.GetMethod("Configure");
                var resolverType = configure.GetParameters()[0].ParameterType;
                var selectionType = resolverType.GetGenericArguments()[2];
                var local = typeof(TestEntry).GetMethod("Local", Static).MakeGenericMethod(selectionType);
                var lookup = Delegate.CreateDelegate(resolverType, local);
                configure.Invoke(host, new object[] { lookup, null });
                configure.Invoke(guest, new object[] { lookup, null });
                room.GetMethod("HostOnAddress", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(host, new object[] { port, "127.0.0.1" });
                var select = room.GetMethod("Select");
                var selection = room.GetProperty("Selection");
                select.Invoke(host, new object[] { 7, 0, 0u });
                object socket = host;
                foreach (string field in new[] { "connection", "transport", "manager", "_udpSocketv4" })
                    socket = socket.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(socket);
                Check(((Socket)socket).LocalEndPoint.Equals(new IPEndPoint(IPAddress.Loopback, port)), "host bound only on loopback");
                room.GetMethod("Join").Invoke(guest, new object[] { "127.0.0.1", port, "" });
                var watch = Stopwatch.StartNew();
                string a, b;
                do
                {
                    tick.Invoke(host, null);
                    tick.Invoke(guest, null);
                    a = (string)status.Invoke(host, null);
                    b = (string)status.Invoke(guest, null);
                    if (watch.ElapsedMilliseconds > 8000) throw new TimeoutException(a + " / " + b);
                    Thread.Sleep(5);
                } while (!a.Contains("乙") || !b.Contains("甲") || !b.Contains("已连接") || selection.GetValue(guest) == null);
                Check(a.Contains("2/6") && b.Contains("2/6"), "official DLL exchanges both names over real UDP");
                select.Invoke(guest, new object[] { 11, 5, 1u });
                watch.Restart();
                while ((bool)room.GetProperty("PendingEdit").GetValue(guest))
                {
                    tick.Invoke(host, null);
                    tick.Invoke(guest, null);
                    if (watch.ElapsedMilliseconds > 8000) throw new TimeoutException("Map request");
                    Thread.Sleep(5);
                }
                object updated = selection.GetValue(host);
                Check((int)selectionType.GetField("Map").GetValue(updated) == 11 &&
                    (int)selectionType.GetField("Difficulty").GetValue(updated) == 5 &&
                    (bool)selectionType.GetMethod("Same").Invoke(updated, new[] { selection.GetValue(guest) }),
                    "built plugin accepts and rebroadcasts verified guest map edit");
                bool denied = false;
                try { room.GetMethod("SetReady").Invoke(guest, new object[] { 2u, true }); }
                catch (TargetInvocationException e) { denied = e.InnerException is InvalidOperationException; }
                Check(denied && !(bool)room.GetProperty("CanStart").GetValue(host), "no receiver blocks launch");
            }
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, port)))
                Check(socket.Client.IsBound, "host port reusable after disposal");
            foreach (string name in names)
            {
                var loaded = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == name);
                Check(loaded.Location == Path.Combine(libs, name + ".dll") &&
                      loaded == resolver(null, new ResolveEventArgs(loaded.FullName)), "resolved " + name + " from plugin directory");
            }
        }
        finally { AppDomain.CurrentDomain.AssemblyResolve -= resolver; }
        Console.WriteLine("Checks passed " + checks);
    }
}
