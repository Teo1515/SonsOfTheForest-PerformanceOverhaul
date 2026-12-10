using System.Runtime.InteropServices;
using System.Text;

// Every [DllImport] of this assembly (d3dcompiler_47, wintrust, user32, ...) is resolved from System32 only: a DLL with the same name
// dropped into the game folder is never picked up.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace SotfPerf.Preload;

/// <summary>Small Win32 helpers: IAT patching, COM vtable slot patching, logging.</summary>
internal static unsafe class Native
{
    [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandleW(string name);
    /// <summary>Only for FULL paths of already signature-checked files (Streamline). System DLLs: <see cref="LoadSystemLibrary"/>.</summary>
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr LoadLibraryW(string name);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryExW(string name, IntPtr file, uint flags);
    private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x800;
    /// <summary>Loads a Windows system DLL (e.g. d3d12.dll) from System32 only - never from the game folder or the current directory.</summary>
    public static IntPtr LoadSystemLibrary(string name)
    {
        var h = LoadLibraryExW(name, IntPtr.Zero, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (h == IntPtr.Zero) throw new DllNotFoundException($"{name} not found in System32 (error {Marshal.GetLastWin32Error()})");
        return h;
    }
    [DllImport("kernel32", CharSet = CharSet.Ansi)] public static extern IntPtr GetProcAddress(IntPtr h, string name);
    [DllImport("kernel32")] public static extern bool VirtualProtect(void* addr, nuint size, uint newProt, out uint oldProt);
    [DllImport("kernel32")] public static extern uint GetCurrentThreadId();
    public const uint PAGE_READWRITE = 0x04;

    private static readonly object LogLock = new();
    private static StreamWriter _log;
    // Log lines are queued by the calling thread (render thread, SL present thread, ...) and written by a background thread:
    // no file I/O / flush on a frame-critical thread (2026-12-09 micro-stutter review).
    private static readonly System.Collections.Concurrent.ConcurrentQueue<string> Pending = new();
    private static readonly AutoResetEvent Wake = new(false);
    private static Thread _writer;
    /// <summary>Logs go next to the patcher DLL (Patchers\SotfPerfOverhaul.logs\preload). Developer builds (SOTF_DEV) may redirect them to
    /// the test-runtime folder named in "SotfPerfOverhaul.devroot" next to the patcher; release builds contain no such code.</summary>
    public static string LogDir = DefaultLogDir();

    private static string DefaultLogDir()
    {
        var dir = Path.GetDirectoryName(typeof(Native).Assembly.Location);
        if (string.IsNullOrEmpty(dir)) dir = ".";
#if SOTF_DEV
        var dev = DevRoot(dir);
        if (dev != null) return Path.Combine(dev, "runtime", "preload");
#endif
        return Path.Combine(dir, "SotfPerfOverhaul.logs", "preload");
    }

#if SOTF_DEV
    /// <summary>Developer builds only: the test-runtime root written by the developer's test runner (a file next to the patcher).</summary>
    public static string DevRoot(string patcherDir)
    {
        try
        {
            var f = Path.Combine(patcherDir, "SotfPerfOverhaul.devroot");
            if (!File.Exists(f)) return null;
            var root = File.ReadAllText(f).Trim();
            return root.Length > 0 && Directory.Exists(Path.Combine(root, "runtime")) ? root : null;
        }
        catch { return null; }
    }
#endif

    private static void Rotate()
    {
        try
        {
            var old = new DirectoryInfo(LogDir).GetFiles("preload_*.log").OrderByDescending(f => f.LastWriteTimeUtc).Skip(30);
            foreach (var f in old) f.Delete();
        }
        catch { }
    }

    public static void Log(string msg)
    {
        try
        {
            Pending.Enqueue($"[{DateTime.Now:HH:mm:ss.fff} t{GetCurrentThreadId()}] {msg}");
            if (_writer == null) StartWriter();
            Wake.Set();
        }
        catch { /* never throw from logging */ }
    }

    private static void StartWriter()
    {
        lock (LogLock)
        {
            if (_writer != null) return;
            _writer = new Thread(() => { while (true) { Wake.WaitOne(500); Flush(); } }) { IsBackground = true, Name = "SotfPerf log writer", Priority = ThreadPriority.BelowNormal };
            _writer.Start();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
        }
    }

    /// <summary>Write all queued lines now (background writer; also called at shutdown).</summary>
    public static void Flush()
    {
        lock (LogLock)
        {
            try
            {
                if (Pending.IsEmpty) return;
                if (_log == null)
                {
                    Directory.CreateDirectory(LogDir);
                    if (LogDir.Contains("SotfPerfOverhaul.logs")) Rotate();   // keep the last 30 session logs (not on the dev machine: logs are evidence)
                    _log = new StreamWriter(Path.Combine(LogDir, $"preload_{DateTime.Now:yyyyMMdd_HHmmss}.log"), false, new UTF8Encoding(false));
                }
                while (Pending.TryDequeue(out var line)) _log.WriteLine(line);
                _log.Flush();
            }
            catch { /* never throw from logging */ }
        }
    }

    /// <summary>Replace the IAT entry of <paramref name="importName"/> (imported from <paramref name="dllName"/>) in module <paramref name="module"/>.</summary>
    public static IntPtr PatchIat(IntPtr module, string dllName, string importName, IntPtr replacement)
    {
        var b = (byte*)module;
        int pe = *(int*)(b + 0x3c);
        // IMAGE_OPTIONAL_HEADER64 starts at pe+24; data directory [1] (import) at +112+8
        uint impRva = *(uint*)(b + pe + 24 + 112 + 8);
        if (impRva == 0) return IntPtr.Zero;
        for (var desc = (uint*)(b + impRva); desc[3] != 0; desc += 5)
        {
            var name = Marshal.PtrToStringAnsi((IntPtr)(b + desc[3]));
            if (!string.Equals(name, dllName, StringComparison.OrdinalIgnoreCase)) continue;
            var oft = (ulong*)(b + (desc[0] != 0 ? desc[0] : desc[4]));
            var ft = (IntPtr*)(b + desc[4]);
            for (int i = 0; oft[i] != 0; i++)
            {
                if ((oft[i] >> 63) != 0) continue; // by ordinal
                var fn = Marshal.PtrToStringAnsi((IntPtr)(b + (uint)oft[i] + 2));
                if (fn != importName) continue;
                var old = ft[i];
                VirtualProtect(&ft[i], (nuint)IntPtr.Size, PAGE_READWRITE, out var prot);
                ft[i] = replacement;
                VirtualProtect(&ft[i], (nuint)IntPtr.Size, prot, out _);
                return old;
            }
        }
        return IntPtr.Zero;
    }

    /// <summary>Patch slot <paramref name="index"/> of the vtable of COM object <paramref name="obj"/>; returns the original pointer.
    /// Idempotent: if the slot already holds <paramref name="replacement"/>, returns IntPtr.Zero.</summary>
    public static IntPtr PatchVtable(IntPtr obj, int index, IntPtr replacement)
    {
        var vtbl = *(IntPtr**)obj;
        var slot = &vtbl[index];
        if (*slot == replacement) return IntPtr.Zero;
        var old = *slot;
        VirtualProtect(slot, (nuint)IntPtr.Size, PAGE_READWRITE, out var prot);
        *slot = replacement;
        VirtualProtect(slot, (nuint)IntPtr.Size, prot, out _);
        return old;
    }

    public static IntPtr Vtbl(IntPtr obj, int index) => (*(IntPtr**)obj)[index];

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern bool GetModuleHandleExW(uint flags, IntPtr addr, out IntPtr module);

    /// <summary>File name of the module that contains a code address (diagnostics).</summary>
    public static string ModuleOfAddress(IntPtr addr)
    {
        // GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | UNCHANGED_REFCOUNT
        return GetModuleHandleExW(0x4 | 0x2, addr, out var m) && m != IntPtr.Zero ? ModuleOf(m) + $"+0x{addr.ToInt64() - m.ToInt64():x}" : $"0x{addr.ToInt64():x} (no module)";
    }

    public static string ModuleOf(IntPtr h)
    {
        var sb = new StringBuilder(520);
        return GetModuleFileNameW(h, sb, 520) > 0 ? Path.GetFileName(sb.ToString()) : $"0x{h.ToInt64():x}";
    }
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern uint GetModuleFileNameW(IntPtr h, StringBuilder sb, uint n);
}
