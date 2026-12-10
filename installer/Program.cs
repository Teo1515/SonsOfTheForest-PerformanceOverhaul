using System.Runtime.InteropServices;
using SotfPerfInstaller.Core;
using SotfPerfInstaller.Ui;

// every [DllImport] of the setup (wintrust, dxgi, d3d12, dwmapi, ...) is resolved from System32 only - a DLL planted next to the
// EXE (e.g. in the Downloads folder) is never loaded
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace SotfPerfInstaller;

internal static class Program
{
    /// <summary>
    /// SonsOfTheForestPerformanceOverhaul_Setup.exe                    -> setup window
    ///   --game "&lt;dir&gt;"                                               -> window with this game folder (no Steam auto-detection)
    ///   --silent --game "&lt;dir&gt;" --action install|update|repair|uninstall|rollback051|status [...]   -> no UI, see <see cref="Cli"/>
    ///   --selftest &lt;new empty dir&gt; [...]                                -> hermetic self-test, see <see cref="SelfTest"/>
    ///   --screenshot &lt;dir&gt;                                             -> PNGs of the window (own window only) in RU and EN
    /// Hidden test switches (never environment variables): --test-url-streamline &lt;url&gt;, --test-url-redloader &lt;url&gt;,
    ///   --simulate-gpu "Name|vendorHex|vramMB;...", --simulate-hags 0|1|2, --lang ru|en
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        // DLL search order for the whole process: System32 only (no EXE folder, no current directory, no PATH)
        try { SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32); } catch { }
        string? Opt(string name) { int i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase)); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        bool Has(string name) => args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (Opt("--test-url-streamline") != null || Opt("--test-url-redloader") != null) Downloads.OverrideForTests(Opt("--test-url-streamline"), Opt("--test-url-redloader"));
        if (Opt("--simulate-gpu") is { } gpu) Gpu.SimulatedAdapters = Gpu.ParseSimulation(gpu);
        if (int.TryParse(Opt("--simulate-hags"), out var hags)) Gpu.SimulatedHags = hags;
        if (Opt("--lang") is { } lang) L.Ru = lang.StartsWith("ru", StringComparison.OrdinalIgnoreCase);

        if (Has("--selftest")) { AttachConsoleIfNeeded(); return SelfTest.Run(args); }
        if (Has("--silent")) { AttachConsoleIfNeeded(); return Cli.Silent(args); }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (Opt("--screenshot") is { } shots) { AttachConsoleIfNeeded(); return Screenshots.Run(shots); }
        using var ctx = SetupContext.Create();
        Application.Run(new MainForm(ctx, Opt("--game")));
        return 0;
    }

    /// <summary>GUI-subsystem EXE: use the redirected stdout if there is one, else the calling console.</summary>
    private static void AttachConsoleIfNeeded()
    {
        var h = GetStdHandle(-11);
        if (h == IntPtr.Zero || h == new IntPtr(-1)) AttachConsole(-1);
    }

    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int processId);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetDefaultDllDirectories(uint flags);
    private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int handle);
}
