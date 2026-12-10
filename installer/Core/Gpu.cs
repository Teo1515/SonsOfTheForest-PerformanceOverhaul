using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SotfPerfInstaller.Core;

/// <summary>Text in both UI languages.</summary>
public sealed record Txt(string Ru, string En)
{
    public static readonly Txt Empty = new("", "");
    public override string ToString() => En;
}

public sealed record GpuAdapter(string Name, uint VendorId, uint DeviceId, ulong VramBytes, bool D3D12)
{
    public string Vendor => VendorId switch { 0x10DE => "NVIDIA", 0x1002 => "AMD", 0x8086 => "Intel", _ => $"0x{VendorId:X4}" };
}

/// <summary>What one frame-generation technology can do on this PC (never claims verified compatibility for untested hardware).</summary>
public sealed record TechState(bool Available, Txt Status, Txt Note, string[] Multipliers);

/// <summary>GPU list through DXGI (no WMI), D3D12 support per adapter, Windows HAGS setting (registry, read only).</summary>
public static unsafe class Gpu
{
    /// <summary>Hidden test switch (--simulate-gpu / self-test / screenshots): replaces the real adapters / HAGS value.</summary>
    public static List<GpuAdapter>? SimulatedAdapters;
    public static int? SimulatedHags;

    /// <summary>"Name|vendorHex|vramMB[|nod3d12]" separated by ';' (e.g. "AMD Radeon RX 7900 XTX|1002|24576").</summary>
    public static List<GpuAdapter> ParseSimulation(string spec) => spec.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s =>
    {
        var p = s.Split('|');
        return new GpuAdapter(p[0].Trim(), Convert.ToUInt32(p.Length > 1 ? p[1] : "0", 16), 0,
            (ulong)(p.Length > 2 ? long.Parse(p[2]) : 8192) << 20, !(p.Length > 3 && p[3].Equals("nod3d12", StringComparison.OrdinalIgnoreCase)));
    }).ToList();

    public static List<GpuAdapter> Adapters()
    {
        if (SimulatedAdapters != null) return SimulatedAdapters;
        var list = new List<GpuAdapter>();
        var seen = new HashSet<string>();   // DXGI can list the same GPU more than once (seen on an RTX 4090 system): one entry per LUID / identical card
        try
        {
            var iidFactory = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");   // IDXGIFactory1
            if (CreateDXGIFactory1(ref iidFactory, out var factory) < 0) return list;
            try
            {
                for (uint i = 0; ; i++)
                {
                    IntPtr adapter;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vt(factory, 12))(factory, i, &adapter) < 0) break;   // EnumAdapters1
                    try
                    {
                        DXGI_ADAPTER_DESC1 d;
                        if (((delegate* unmanaged[Stdcall]<IntPtr, DXGI_ADAPTER_DESC1*, int>)Vt(adapter, 10))(adapter, &d) < 0) continue;   // GetDesc1
                        if ((d.Flags & 2) != 0) continue;   // DXGI_ADAPTER_FLAG_SOFTWARE (Microsoft Basic Render Driver)
                        var desc = new string(d.Description).TrimEnd('\0', ' ');
                        if (!seen.Add("luid:" + d.AdapterLuid) |
                            !seen.Add($"id:{d.VendorId:X4}:{d.DeviceId:X4}:{d.SubSysId:X8}:{d.Revision}:{d.DedicatedVideoMemory}:{desc}")) continue;
                        var iidDevice = new Guid("189819f1-1db6-4b57-be54-1821339b85f7");   // ID3D12Device
                        bool d3d12 = false;
                        try { d3d12 = D3D12CreateDevice(adapter, 0xb000, ref iidDevice, IntPtr.Zero) >= 0; } catch { }   // FL 11_0, test only (no device)
                        list.Add(new GpuAdapter(desc, d.VendorId, d.DeviceId, d.DedicatedVideoMemory, d3d12));
                    }
                    finally { Release(adapter); }
                }
            }
            finally { Release(factory); }
        }
        catch { /* no DXGI: empty list = unknown */ }
        return list;
    }

    /// <summary>HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\HwSchMode: 2 = on, 1 = off, -1 = unknown.</summary>
    public static int Hags()
    {
        if (SimulatedHags is int s) return s;
        try { return Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", null) is int v ? v : -1; }
        catch { return -1; }
    }

    public static (TechState Dlss, TechState Fsr) Evaluate(IReadOnlyList<GpuAdapter> gpus, int hags)
    {
        var rtx50 = gpus.FirstOrDefault(g => g.VendorId == 0x10DE && Regex.IsMatch(g.Name, @"RTX\s*50\d\d", RegexOptions.IgnoreCase));
        var rtx40 = gpus.FirstOrDefault(g => g.VendorId == 0x10DE && Regex.IsMatch(g.Name, @"RTX\s*40\d\d", RegexOptions.IgnoreCase));
        var best = rtx50 ?? rtx40;
        var tested = new Txt("проверено на GeForce RTX 4090; другие RTX 40/50 поддерживаются NVIDIA, но с этим модом не тестировались",
                             "verified on GeForce RTX 4090; other RTX 40/50 cards are supported by NVIDIA but not tested with this mod");
        var hagsNote = hags == -1 ? new Txt(" Состояние HAGS не определено — для DLSS FG оно должно быть включено.", " HAGS state unknown — DLSS FG needs it on.") : Txt.Empty;
        TechState dlss;
        if (gpus.Count == 0)
            dlss = new(true, new("видеокарта не определена — поддержку проверит мод при запуске игры", "GPU not detected — the mod checks support at game start"), tested, new[] { "2" });
        else if (best == null)
        {
            var g = gpus.FirstOrDefault(x => x.VendorId == 0x10DE) ?? gpus[0];
            dlss = new(false, new($"недоступно: нужна GeForce RTX 40/50 (найдена: {g.Name})", $"unavailable: needs a GeForce RTX 40/50 (found: {g.Name})"), Txt.Empty, Array.Empty<string>());
        }
        else if (hags == 1)
            dlss = new(false, new("недоступно: выключено аппаратное ускорение планирования GPU (HAGS) — включите в Параметры > Система > Дисплей > Графика и перезагрузите ПК",
                                  "unavailable: hardware-accelerated GPU scheduling (HAGS) is off — turn it on in Settings > System > Display > Graphics and restart"),
                       Txt.Empty, Array.Empty<string>());
        else if (rtx50 != null)
            dlss = new(true, new($"доступно: {rtx50.Name} — до x4 (подтверждает Streamline при первом запуске)", $"available: {rtx50.Name} — up to x4 (confirmed by Streamline at the first start)"),
                       new(tested.Ru + "." + hagsNote.Ru, tested.En + "." + hagsNote.En), new[] { "2", "3", "4", "auto" });
        else
            dlss = new(true, new($"доступно: {best.Name} — x2", $"available: {best.Name} — x2"), new(tested.Ru + "." + hagsNote.Ru, tested.En + "." + hagsNote.En), new[] { "2" });

        var untested = new Txt("проверено только на GeForce RTX 4090; на видеокартах AMD и Intel на реальном железе не тестировалось",
                               "tested on GeForce RTX 4090 only; AMD and Intel GPUs have not been tested on real hardware");
        var d12 = gpus.FirstOrDefault(g => g.D3D12);
        TechState fsr = gpus.Count == 0
            ? new(true, new("видеокарта не определена — нужна видеокарта с DirectX 12", "GPU not detected — needs a DirectX 12 GPU"), untested, new[] { "2" })
            : d12 != null
                ? new(true, new($"доступно: {d12.Name} — x2", $"available: {d12.Name} — x2"), untested, new[] { "2" })
                : new(false, new("недоступно: нет видеокарты с DirectX 12", "unavailable: no DirectX 12 GPU"), Txt.Empty, Array.Empty<string>());
        return (dlss, fsr);
    }

    private static IntPtr Vt(IntPtr com, int index) => Marshal.ReadIntPtr(Marshal.ReadIntPtr(com), index * IntPtr.Size);
    private static void Release(IntPtr com) { if (com != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vt(com, 2))(com); }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_ADAPTER_DESC1
    {
        public fixed char Description[128];
        public uint VendorId, DeviceId, SubSysId, Revision;
        public ulong DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;   // SIZE_T (x64 build)
        public long AdapterLuid;
        public uint Flags;
    }

    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);
    [DllImport("d3d12.dll")] private static extern int D3D12CreateDevice(IntPtr adapter, int minFeatureLevel, ref Guid riid, IntPtr device);
}
