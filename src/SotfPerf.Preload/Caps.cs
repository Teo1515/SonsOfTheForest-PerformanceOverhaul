using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace SotfPerf.Preload;

/// <summary>
/// What this PC can run, for the in-game menu (0.6). Sources, most authoritative first:
///  1. this session: Streamline (DLSS-G supported, numFramesToGenerateMax, dynamic MFG) or the FSR API (provider) after the bridge started;
///  2. the cache SotfPerfOverhaul.caps.json next to this DLL, written by an earlier session on the same GPU + driver;
///  3. static facts: GPU vendor/name (DXGI adapter / Unity SystemInfo), Windows HAGS setting (read only), installed DLLs.
/// Nothing is guessed in favour of a mode: a multiplier above x2 is only offered when Streamline itself reported it.
/// </summary>
public static unsafe class Caps
{
    public static string GpuName = "";
    public static uint VendorId, DeviceId;
    public static ulong VramBytes;
    public static long Luid;
    public static int Hags = -1;                 // 2 = hardware-accelerated GPU scheduling on, 1 = off, -1 unknown
    public static bool SlFiles, FsrFiles;        // DLLs installed next to the patcher
    public static int DlssgSupported = -1;       // 1 yes / 0 no / -1 unknown (verified only by Streamline)
    public static int DlssgMaxGenerated = -1;    // DLSSGState::numFramesToGenerateMax (1 = up to x2), -1 unknown
    public static int DynamicMfg = -1;
    public static string FsrProvider = "";
    public static string Source = "none";
    private static string _cache = "", _dir = "";
    private static readonly object L = new();

    public static void Init(string dir)
    {
        try
        {
            _dir = dir;
            _cache = Path.Combine(dir, "SotfPerfOverhaul.caps.json");
            var sl = Path.Combine(dir, "SotfPerfOverhaul.sl");
            SlFiles = File.Exists(Path.Combine(sl, "sl.interposer.dll")) && File.Exists(Path.Combine(sl, "sl.dlss_g.dll")) && File.Exists(Path.Combine(sl, "nvngx_dlssg.dll"));
            var ffx = Path.Combine(dir, "SotfPerfOverhaul.ffx");
            FsrFiles = File.Exists(Path.Combine(ffx, "amd_fidelityfx_loader_dx12.dll")) && File.Exists(Path.Combine(ffx, "amd_fidelityfx_framegeneration_dx12.dll"));
            Hags = ReadHags();
            ReadCache();
            Native.Log($"caps: {Summary}");
        }
        catch (Exception e) { Native.Log("caps init: " + e.Message); }
    }

    public static string Summary =>
        $"gpu '{GpuName}' vendor 0x{VendorId:x4} device 0x{DeviceId:x4}, HAGS {(Hags == 2 ? "on" : Hags == 1 ? "OFF" : "unknown")}, " +
        $"Streamline DLLs {(SlFiles ? "yes" : "no")}, FSR DLLs {(FsrFiles ? "yes" : "no")}, DLSS-G {(DlssgSupported == 1 ? "supported" : DlssgSupported == 0 ? "NOT supported" : "unverified")}" +
        $"{(DlssgMaxGenerated > 0 ? $" up to x{DlssgMaxGenerated + 1}" : "")}{(DynamicMfg == 1 ? " + dynamic MFG" : "")}, FSR provider '{FsrProvider}' (source: {Source})";

    // ---- updates from this session (bridge start)
    public static void OnAdapter(string name, uint vendor, uint device, ulong vram, long luid)
    {
        lock (L)
        {
            bool changed = GpuName != name || DeviceId != device;
            GpuName = name.TrimEnd('\0', ' '); VendorId = vendor; DeviceId = device; VramBytes = vram; Luid = luid;
            if (changed) { DlssgSupported = -1; DlssgMaxGenerated = -1; DynamicMfg = -1; FsrProvider = ""; Source = "this session (adapter)"; }
        }
        Save();
    }

    public static void OnDlssgSupported(bool yes) { lock (L) { DlssgSupported = yes ? 1 : 0; Source = "this session (Streamline)"; } Save(); }

    public static void OnDlssg(int maxGenerated, bool dynamic)
    {
        lock (L)
        {
            if (DlssgMaxGenerated == maxGenerated && DynamicMfg == (dynamic ? 1 : 0) && DlssgSupported == 1) return;
            DlssgSupported = 1; DlssgMaxGenerated = maxGenerated; DynamicMfg = dynamic ? 1 : 0; Source = "this session (Streamline)";
        }
        Save();
    }

    public static void OnFsr(string provider) { lock (L) { FsrProvider = provider; Source = "this session (FSR API)"; } Save(); }

    // ---- cache
    private static void ReadCache()
    {
        if (!File.Exists(_cache)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(_cache));
        var r = doc.RootElement;
        string S(string k) => r.TryGetProperty(k, out var v) ? v.ToString() : "";
        int I(string k) => r.TryGetProperty(k, out var v) && v.TryGetInt32(out var x) ? x : -1;
        GpuName = S("gpu"); FsrProvider = S("fsrProvider");
        VendorId = (uint)Math.Max(0, I("vendorId")); DeviceId = (uint)Math.Max(0, I("deviceId"));
        DlssgSupported = I("dlssgSupported"); DlssgMaxGenerated = I("dlssgMaxGenerated"); DynamicMfg = I("dynamicMfg");
        Source = "cache " + S("time");
    }

    private static void Save()
    {
        try
        {
            if (_cache == "") return;
            string json;
            lock (L)
            {
                json = JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    ["gpu"] = GpuName, ["vendorId"] = (int)VendorId, ["deviceId"] = (int)DeviceId,
                    ["dlssgSupported"] = DlssgSupported, ["dlssgMaxGenerated"] = DlssgMaxGenerated, ["dynamicMfg"] = DynamicMfg,
                    ["fsrProvider"] = FsrProvider, ["time"] = DateTime.Now.ToString("s", CultureInfo.InvariantCulture),
                    ["note"] = "written by SotfPerfOverhaul.Preload: what Streamline / the FSR API reported on this PC (used by the in-game menu)",
                }, new JsonSerializerOptions { WriteIndented = true });
            }
            // small file, written rarely (startup / first state poll) - off the render thread
            ThreadPool.QueueUserWorkItem(_ => { try { File.WriteAllText(_cache, json, Encoding.UTF8); } catch { } });
        }
        catch { }
    }

    // ---- Windows setting, read only
    private static int ReadHags()
    {
        uint type, data = 0, size = 4;
        int r = RegGetValueW(new IntPtr(unchecked((int)0x80000002)) /*HKLM*/, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 0x18 /*RRF_RT_REG_DWORD*/, out type, &data, ref size);
        return r == 0 ? (int)data : -1;
    }

    [DllImport("advapi32", CharSet = CharSet.Unicode)]
    private static extern int RegGetValueW(IntPtr hkey, string subKey, string value, uint flags, out uint type, void* data, ref uint size);
}
