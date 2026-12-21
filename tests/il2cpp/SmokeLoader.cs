using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// Run only in this isolated x64 .NET Framework console process. This checks
// the vendored CoreCLR and managed entrypoint, not the native Doorstop hook.
static class SmokeLoader
{
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibraryExW(string file, IntPtr reserved, uint flags);

    [DllImport("coreclr.dll", ExactSpelling = true)]
    static extern int coreclr_initialize(byte[] exePath, string domainName, int count,
        IntPtr[] keys, IntPtr[] values, out IntPtr handle, out uint domainId);

    [DllImport("coreclr.dll", ExactSpelling = true)]
    static extern int coreclr_create_delegate(IntPtr handle, uint domainId, string assembly,
        string type, string method, out IntPtr entry);

    [DllImport("coreclr.dll", ExactSpelling = true)]
    static extern int coreclr_shutdown(IntPtr handle, uint domainId);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate void Start();

    static void Check(string name, int hr)
    {
        if (hr < 0) throw new InvalidOperationException(name + " failed, HRESULT 0x" + hr.ToString("X8"));
        Console.WriteLine("PASS " + name);
    }

    static byte[] Utf8(string text)
    {
        return Encoding.UTF8.GetBytes(text + "\0");
    }

    static unsafe void Main(string[] args)
    {
        string exe = Process.GetCurrentProcess().MainModule.FileName;
        if (!Environment.Is64BitProcess || Environment.Version.Major != 4 ||
            !string.Equals(Path.GetFileName(exe), "SmokeLoader.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Requires the isolated x64 framework smoke test process.");
        string runtime = Path.GetFullPath(args[0]);
        string plugin = Path.GetFullPath(args[1]);
        string library = Path.Combine(runtime, "coreclr.dll");
        if (!File.Exists(plugin) || !File.Exists(library))
            throw new FileNotFoundException("Missing plugin or vendored CoreCLR");
        // LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32
        if (LoadLibraryExW(library, IntPtr.Zero, 0x100 | 0x800) == IntPtr.Zero)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        Console.WriteLine("Runtime " + library);
        Console.WriteLine("Target " + plugin);

        IntPtr handle;
        uint id;
        // Doorstop uses APP_PATHS, rather than a framework-dependent hostfxr
        // runtimeconfig or the test runner's installed dotnet runtime.
        fixed (byte* key = Utf8("APP_PATHS"))
        fixed (byte* paths = Utf8(runtime + ";" + Path.GetDirectoryName(plugin)))
        {
            Check("coreclr_initialize", coreclr_initialize(Utf8(exe), "Doorstop", 1,
                new[] { (IntPtr)key }, new[] { (IntPtr)paths }, out handle, out id));
        }
        try
        {
            IntPtr entry;
            Check("coreclr_create_delegate", coreclr_create_delegate(handle, id, Path.GetFileNameWithoutExtension(plugin),
                "Doorstop.Entrypoint", "Start", out entry));
            var start = (Start)Marshal.GetDelegateForFunctionPointer(entry, typeof(Start));
            start();
            Console.WriteLine("PASS Doorstop.Entrypoint.Start returned outside game");
        }
        finally
        {
            Check("coreclr_shutdown", coreclr_shutdown(handle, id));
        }
    }
}
