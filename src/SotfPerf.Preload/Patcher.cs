using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RedLoader.Preloader.Core.Patching;

namespace SotfPerf.Preload;

/// <summary>
/// RedLoader patcher: runs inside il2cpp_init (Preloader.Run), i.e. before Unity initialises graphics.
/// Redirects UnityPlayer.dll's GetProcAddress import so we see (and wrap) D3D11CreateDevice / CreateDXGIFactory* and the swapchain.
///  - frame_generation = "DLSSG" / "FSR" in UserData\SotfPerfOverhaul.cfg: D3D11->D3D12 present bridge + generator (see Bridge.cs)
///  - frame_generation = "Off": no hooks at all (original rendering path)
///  - with "SotfPerfOverhaul.Preload.off" next to this DLL (emergency switch of the setup program): does nothing at all
///  Developer-only switches and request files exist only in SOTF_DEV builds.
/// </summary>
[PatcherPluginInfo("SotfPerfOverhaul.Preload", "SotF Performance Overhaul - early graphics hooks + DLSS-G / FSR FG bridge", Version)]
public unsafe class PreloadPatcher : BasePatcher
{
    private static IntPtr _realGetProcAddress, _realCreateFactory, _realCreateFactory1, _realCreateFactory2, _realD3D11CreateDevice;
    private static IntPtr _realCreateSwapChain, _realCreateSwapChainForHwnd;
    private static bool _factoryHooked;
    private static int _fakeFullscreen, _fsLogged;   // what Unity asked for on its (dummy) swapchain; the bridge itself stays borderless
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static long _presents, _lastStatTicks, _lastStatCount;
    private static int _gpaLogged, _dummyLogged;
    public static bool BridgeEnabled;
    // the D3D11 device Unity renders with (first non-video device created through UnityPlayer's GetProcAddress); only ITS swapchain is bridged
    private static IntPtr _unityDevice11;

    public override void Initialize()
    {
        try
        {
            var dir = Path.GetDirectoryName(typeof(PreloadPatcher).Assembly.Location) ?? "";
            if (File.Exists(Path.Combine(dir, "SotfPerfOverhaul.Preload.off"))) { ModeSummary = "disabled (.off)"; Native.Log("disabled by .off file"); return; }
            DecideMode(dir);
            Caps.Init(dir);   // menu capabilities: cache + installed DLLs + HAGS (read only); no hooks
            var up = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalSeconds;
            Native.Log($"Initialize v{Version}: {ModeSummary}; uptime={up:F2}s d3d11={Native.GetModuleHandleW("d3d11.dll") != IntPtr.Zero} dxgi={Native.GetModuleHandleW("dxgi.dll") != IntPtr.Zero} d3d12={Native.GetModuleHandleW("d3d12.dll") != IntPtr.Zero}");
#if SOTF_DEV
            if (!BridgeEnabled && !File.Exists(Path.Combine(dir, "SotfPerfOverhaul.trace.on"))) return;   // Off: no hooks at all = original pipeline
#else
            if (!BridgeEnabled) return;   // Off: no hooks at all = original pipeline
#endif
            var unityPlayer = Native.GetModuleHandleW("UnityPlayer.dll");
            if (unityPlayer == IntPtr.Zero) { Native.Log("UnityPlayer.dll not loaded?!"); return; }
            delegate* unmanaged<IntPtr, IntPtr, IntPtr> hook = &GetProcAddressHook;
            _realGetProcAddress = Native.PatchIat(unityPlayer, "KERNEL32.dll", "GetProcAddress", (IntPtr)hook);
            Native.Log($"UnityPlayer IAT GetProcAddress patched: real=0x{_realGetProcAddress.ToInt64():x}");
        }
        catch (Exception e) { Native.Log("Initialize failed: " + e); }
    }

    public const string Version = "0.6.0-beta.2";
    public static string ModeSummary = "not initialised";
    /// <summary>Backend this game session started with: off | bridge | dlssg | fsr.</summary>
    public static string StartupBackend = "off";

    /// <summary>
    /// Startup mode. Source of truth: &lt;Game&gt;\UserData\SotfPerfOverhaul.cfg, key frame_generation = "Off" | "DLSSG" (written by the
    /// in-game setting). Developer overrides next to this DLL: SotfPerfOverhaul.fg.on (DLSS-G), SotfPerfOverhaul.bridge.on (bridge only).
    /// Crash sentinel: see <see cref="Health"/> (automatic fallback to the original pipeline after repeated unclean sessions).
    /// </summary>
    private static void DecideMode(string dir)
    {
        var gameRoot = Path.GetFullPath(Path.Combine(dir, "..", ".."));
        var cfg = Path.Combine(gameRoot, "UserData", "SotfPerfOverhaul.cfg");
        string mode = "off", source = "default";
        if (File.Exists(cfg))
        {
            var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(cfg), "^\\s*frame_generation\\s*=\\s*\"?(\\w+)\"?",
                System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success) { mode = m.Groups[1].Value.ToLowerInvariant(); source = "UserData\\SotfPerfOverhaul.cfg"; }
            // 0.6: multiplier x2/x3/x4/... or "auto" (dynamic MFG); clamped at runtime to what the GPU officially supports
            var mm = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(cfg), "^\\s*frame_multiplier\\s*=\\s*\"?(\\w+)\"?",
                System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (mm.Success)
                Fg.Multiplier = mm.Groups[1].Value.Equals("auto", StringComparison.OrdinalIgnoreCase) ? 0
                    : int.TryParse(mm.Groups[1].Value.TrimStart('x', 'X'), out var mu) ? Math.Clamp(mu, 2, 8) : 2;
        }
#if SOTF_DEV
        // developer overrides (files next to the patcher) - compiled out of release builds; users choose in the game menu / cfg
        if (File.Exists(Path.Combine(dir, "SotfPerfOverhaul.bridge.on"))) { mode = "bridge"; source = ".bridge.on"; }
        if (File.Exists(Path.Combine(dir, "SotfPerfOverhaul.fg.on"))) { mode = "dlssg"; source = ".fg.on"; }
        if (File.Exists(Path.Combine(dir, "SotfPerfOverhaul.fsr.on"))) { mode = "fsr"; source = ".fsr.on"; }
#endif
        BridgeEnabled = mode is "dlssg" or "bridge" or "fsr";
        Bridge.UseSL = mode == "dlssg";
        Bridge.UseFsr = mode == "fsr";   // the two frame-generation systems never run together: one backend per game start
        Bridge.FfxDir = Path.Combine(dir, "SotfPerfOverhaul.ffx");
        StartupBackend = mode;
        Bridge.SlDir = Path.Combine(dir, "SotfPerfOverhaul.sl");
        Bridge.SlLogDir = Path.GetFullPath(Path.Combine(Native.LogDir, "..", "sl"));
        if (BridgeEnabled)
        {
            // crash sentinel (see Health.cs): repeated unclean sessions -> automatic fallback to the original pipeline
            Health.Init(dir);
            if (!Health.OnStart(mode))
            {
                BridgeEnabled = false; Bridge.UseSL = false; Bridge.UseFsr = false; StartupBackend = "off";
                ModeSummary = Health.Reason + " -> original pipeline (no hooks). Re-enable: select FRAME GENERATION in the game menu.";
                return;
            }
#if SOTF_DEV
            // developer test switches (files next to the patcher) - compiled out of release builds
            Bridge.NoRuntimeUnload = File.Exists(Path.Combine(dir, "SotfPerfOverhaul.nounload"));
            Fg.ReflexOff = File.Exists(Path.Combine(dir, "SotfPerfOverhaul.reflex.off"));
            Fsr.Async = File.Exists(Path.Combine(dir, "SotfPerfOverhaul.fsr.async"));   // experimental test switch
#endif
        }
        ModeSummary = $"mode={mode} (from {source}), bridge={BridgeEnabled}, DLSS-G={Bridge.UseSL}, FSR FG={Bridge.UseFsr}, multiplier={(Fg.Multiplier == 0 ? "auto" : "x" + Fg.Multiplier)}";
    }

    // ------------------------------------------------------------------ GetProcAddress
    [UnmanagedCallersOnly]
    private static IntPtr GetProcAddressHook(IntPtr module, IntPtr procName)
    {
        var real = ((delegate* unmanaged<IntPtr, IntPtr, IntPtr>)_realGetProcAddress)(module, procName);
        if ((ulong)procName < 0x10000 || real == IntPtr.Zero) return real;
        try
        {
            var name = Marshal.PtrToStringAnsi(procName) ?? "";
            var mod = Native.ModuleOf(module).ToLowerInvariant();
            bool gfx = mod.StartsWith("d3d") || mod.StartsWith("dxgi") || mod.Contains("nv");
            if (gfx && _gpaLogged++ < 300) Native.Log($"GetProcAddress({mod}, {name})");
            switch (name)
            {
                case "CreateDXGIFactory": _realCreateFactory = real; return (IntPtr)(delegate* unmanaged<Guid*, IntPtr*, int>)&CreateFactoryHook;
                case "CreateDXGIFactory1": _realCreateFactory1 = real; return (IntPtr)(delegate* unmanaged<Guid*, IntPtr*, int>)&CreateFactory1Hook;
                case "CreateDXGIFactory2": _realCreateFactory2 = real; return (IntPtr)(delegate* unmanaged<uint, Guid*, IntPtr*, int>)&CreateFactory2Hook;
                case "D3D11CreateDevice": _realD3D11CreateDevice = real; return (IntPtr)(delegate* unmanaged<IntPtr, int, IntPtr, uint, int*, uint, uint, IntPtr*, int*, IntPtr*, int>)&D3D11CreateDeviceHook;
            }
        }
        catch (Exception e) { Native.Log("GetProcAddressHook: " + e.Message); }
        return real;
    }

    // ------------------------------------------------------------------ device / factory
    [UnmanagedCallersOnly]
    private static int D3D11CreateDeviceHook(IntPtr adapter, int driverType, IntPtr software, uint flags, int* levels, uint nLevels, uint sdk, IntPtr* device, int* level, IntPtr* ctx)
    {
        var hr = ((delegate* unmanaged<IntPtr, int, IntPtr, uint, int*, uint, uint, IntPtr*, int*, IntPtr*, int>)_realD3D11CreateDevice)(adapter, driverType, software, flags, levels, nLevels, sdk, device, level, ctx);
        try
        {
            var lv = new List<string>();
            for (int i = 0; i < nLevels && levels != null; i++) lv.Add($"0x{levels[i]:x}");
            if (hr >= 0 && device != null && *device != IntPtr.Zero && (flags & 0x800) == 0 && _unityDevice11 == IntPtr.Zero) _unityDevice11 = *device;
            Native.Log($"D3D11CreateDevice(adapter=0x{adapter.ToInt64():x}, type={driverType}, flags=0x{flags:x}, levels=[{string.Join(",", lv)}]) -> hr=0x{hr:x8} level=0x{(level != null ? *level : 0):x} device=0x{(device != null ? device->ToInt64() : 0):x}");
        }
        catch { }
        return hr;
    }

    [UnmanagedCallersOnly] private static int CreateFactoryHook(Guid* riid, IntPtr* f) => AfterFactory("CreateDXGIFactory", ((delegate* unmanaged<Guid*, IntPtr*, int>)_realCreateFactory)(riid, f), riid, f);
    [UnmanagedCallersOnly] private static int CreateFactory1Hook(Guid* riid, IntPtr* f) => AfterFactory("CreateDXGIFactory1", ((delegate* unmanaged<Guid*, IntPtr*, int>)_realCreateFactory1)(riid, f), riid, f);
    [UnmanagedCallersOnly] private static int CreateFactory2Hook(uint flags, Guid* riid, IntPtr* f) => AfterFactory($"CreateDXGIFactory2(flags=0x{flags:x})", ((delegate* unmanaged<uint, Guid*, IntPtr*, int>)_realCreateFactory2)(flags, riid, f), riid, f);

    private static int AfterFactory(string what, int hr, Guid* riid, IntPtr* f)
    {
        try
        {
            Native.Log($"{what}(riid={*riid}) -> hr=0x{hr:x8} factory=0x{(f != null ? f->ToInt64() : 0):x}");
            if (hr >= 0 && f != null && *f != IntPtr.Zero && !_factoryHooked)
            {
                _factoryHooked = true;   // once: re-patching a slot another hooker wrapped after us would create a call cycle
                var o1 = Native.PatchVtable(*f, Com.Factory_CreateSwapChain, (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, byte*, IntPtr*, int>)&CreateSwapChainHook);
                if (o1 != IntPtr.Zero) _realCreateSwapChain = o1;
                var o2 = Native.PatchVtable(*f, Com.Factory2_CreateSwapChainForHwnd, (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, uint*, IntPtr, IntPtr, IntPtr*, int>)&CreateSwapChainForHwndHook);
                if (o2 != IntPtr.Zero) _realCreateSwapChainForHwnd = o2;
                Native.Log($"factory vtable hooked (CreateSwapChain={o1 != IntPtr.Zero}, ForHwnd={o2 != IntPtr.Zero})");
            }
        }
        catch (Exception e) { Native.Log("AfterFactory: " + e.Message); }
        return hr;
    }

    // ------------------------------------------------------------------ swapchain creation
    [UnmanagedCallersOnly]
    private static int CreateSwapChainHook(IntPtr self, IntPtr device, byte* desc, IntPtr* sc)
    {
        var hr = ((delegate* unmanaged<IntPtr, IntPtr, byte*, IntPtr*, int>)_realCreateSwapChain)(self, device, desc, sc);
        if (Bridge.InOwnCreate) return hr;
        try
        {
            var u = (uint*)desc;
            Native.Log($"CreateSwapChain (legacy): {u[0]}x{u[1]} fmt={u[4]} usage=0x{u[8]:x} buffers={u[9]} hwnd=0x{*(long*)(desc + 48):x} windowed={u[14]} effect={u[15]} flags=0x{u[16]:x} -> hr=0x{hr:x8} (not bridged)");
            if (hr >= 0) SwapHooks.Hook(*sc, SwapHooks.KindUnity);
        }
        catch (Exception e) { Native.Log("CreateSwapChainHook: " + e.Message); }
        return hr;
    }

    [UnmanagedCallersOnly]
    private static int CreateSwapChainForHwndHook(IntPtr self, IntPtr device, IntPtr hwnd, uint* d, IntPtr fsDesc, IntPtr output, IntPtr* sc)
    {
        var real = (delegate* unmanaged<IntPtr, IntPtr, IntPtr, uint*, IntPtr, IntPtr, IntPtr*, int>)_realCreateSwapChainForHwnd;
        if (Bridge.InOwnCreate) return real(self, device, hwnd, d, fsDesc, output, sc);
        int hr;
        try
        {
            // DXGI_SWAP_CHAIN_DESC1: W H Format Stereo SampleCount SampleQuality Usage BufferCount Scaling SwapEffect AlphaMode Flags
            Native.Log($"CreateSwapChainForHwnd: {d[0]}x{d[1]} fmt={d[2]} usage=0x{d[6]:x} buffers={d[7]} scaling={d[8]} effect={d[9]} alpha={d[10]} flags=0x{d[11]:x} hwnd=0x{hwnd.ToInt64():x} fsDesc={(fsDesc != IntPtr.Zero)}");
            if (BridgeEnabled && device == _unityDevice11 && device != IntPtr.Zero)   // never touch other swapchains (RedLoader splash etc.): no lock, no bridge
            {
                lock (Bridge.Lock)
                {
                    if (Bridge.Active && hwnd == Bridge.RealHwnd)
                    {
                        // Unity re-creates its swapchain: give it a fresh dummy window, keep our D3D12 swapchain
                        Bridge.BeforeUnityResize();
                        var dummy = DummyWindow.Create((int)d[0], (int)d[1]);
                        hr = real(self, device, dummy, d, IntPtr.Zero, output, sc);
                        Native.Log($"  -> re-create on new dummy 0x{dummy.ToInt64():x}: hr=0x{hr:x8}");
                        if (hr >= 0) { Bridge.DummyHwnd = dummy; SwapHooks.Hook(*sc, SwapHooks.KindUnity); Bridge.AttachUnity(*sc); }
                        return hr;
                    }
                    if (!Bridge.Active && Bridge.TryCreate(device, hwnd, d))
                    {
                        hr = real(self, device, Bridge.DummyHwnd, d, IntPtr.Zero, output, sc);
                        Native.Log($"  -> Unity swapchain on dummy: hr=0x{hr:x8}");
                        if (hr >= 0) { SwapHooks.Hook(*sc, SwapHooks.KindUnity); Bridge.AttachUnity(*sc); return hr; }
                        Bridge.Teardown();
                    }
                }
            }
        }
        catch (Exception e) { Native.Log("CreateSwapChainForHwndHook: " + e); }
        hr = real(self, device, hwnd, d, fsDesc, output, sc);
        Native.Log($"  -> passthrough: hr=0x{hr:x8}");
        if (hr >= 0) SwapHooks.Hook(*sc, SwapHooks.KindUnity);
        return hr;
    }

    // ------------------------------------------------------------------ per-frame
    [UnmanagedCallersOnly]
    internal static int PresentHook(IntPtr sc, uint sync, uint flags)
    {
        var real = (delegate* unmanaged<IntPtr, uint, uint, int>)SwapHooks.Orig(sc, Com.SC_Present);
        if (Bridge.Active && sc == Bridge.UnitySwapChain)
        {
            BridgeFrame(sc, sync, flags);
            return DummyResult(real(sc, 0, 0));
        }
        // every other hooked Present = a frame sent to the display (the native swapchain behind our D3D12 bridge swapchain)
        if ((flags & 0x1) == 0) { Bridge.RealPresents++; FrameLog.OnDisplayPresent(); OnPresent("Present", sync, flags); }
        return real(sc, sync, flags);
    }

    [UnmanagedCallersOnly]
    internal static int Present1Hook(IntPtr sc, uint sync, uint flags, IntPtr p)
    {
        var real = (delegate* unmanaged<IntPtr, uint, uint, IntPtr, int>)SwapHooks.Orig(sc, Com.SC1_Present1);
        if (Bridge.Active && sc == Bridge.UnitySwapChain)
        {
            BridgeFrame(sc, sync, flags);
            return DummyResult(real(sc, 0, 0, p));
        }
        if ((flags & 0x1) == 0) { Bridge.RealPresents++; FrameLog.OnDisplayPresent(); OnPresent("Present1", sync, flags); }
        return real(sc, sync, flags, p);
    }

    private static void BridgeFrame(IntPtr sc, uint sync, uint flags)
    {
        if ((flags & 0x1) != 0) return; // DXGI_PRESENT_TEST
        OnPresent("Present(bridged)", sync, flags);
        lock (Bridge.Lock)
        {
            try { if (Bridge.Active) Bridge.Frame(sc, sync, flags); }
            catch (Exception e) { Native.Log("bridge frame failed: " + e.Message); }
        }
    }

    private static int DummyResult(int hr)
    {
        Bridge.LastDummyHr = hr;
        if (_dummyLogged < 3) { _dummyLogged++; Native.Log($"dummy Present hr=0x{hr:x8}"); }
        return hr >= 0 ? 0 : hr; // hide DXGI_STATUS_OCCLUDED etc. from Unity; real errors pass through
    }

    [UnmanagedCallersOnly]
    internal static int ResizeBuffersHook(IntPtr sc, uint count, uint w, uint h, int fmt, uint flags)
    {
        var real = (delegate* unmanaged<IntPtr, uint, uint, uint, int, uint, int>)SwapHooks.Orig(sc, Com.SC_ResizeBuffers);
        Native.Log($"ResizeBuffers(count={count}, {w}x{h}, fmt={fmt}, flags=0x{flags:x})");
        if (!(Bridge.Active && sc == Bridge.UnitySwapChain)) return real(sc, count, w, h, fmt, flags);
        lock (Bridge.Lock)
        {
            Bridge.BeforeUnityResize();
            uint ew = w, eh = h;
            if (w == 0 || h == 0)
            {
                // 0 = "client size of the swapchain's window": Unity means its real window, DXGI would use our hidden dummy window
                var rc = stackalloc int[4];
                if (GetClientRect(Bridge.RealHwnd, rc) && rc[2] - rc[0] > 0 && rc[3] - rc[1] > 0)
                {
                    if (w == 0) ew = (uint)(rc[2] - rc[0]);
                    if (h == 0) eh = (uint)(rc[3] - rc[1]);
                    DummyWindow.Resize(Bridge.DummyHwnd, (int)ew, (int)eh);
                    Native.Log($"ResizeBuffers(0x0): real window client {ew}x{eh} -> dummy window resized first");
                }
            }
            int hr = real(sc, count, w, h, fmt, flags);
            try { if (hr >= 0) Bridge.AfterUnityResize(ew, eh); }
            catch (Exception e) { Native.Log("bridge resize failed: " + e.Message); Bridge.Active = false; }
            return hr;
        }
    }

    [UnmanagedCallersOnly]
    internal static int SetFullscreenStateHook(IntPtr sc, int fullscreen, IntPtr target)
    {
        if (Bridge.Active && sc == Bridge.UnitySwapChain)
        {
            // exclusive fullscreen on a hidden dummy window makes no sense; the bridge presents borderless on the real window.
            // Unity gets a consistent answer from GetFullscreenState, so it does not retry every frame.
            _fakeFullscreen = fullscreen;
            if (_fsLogged++ < 10) Native.Log($"SetFullscreenState({fullscreen}) on Unity swapchain ignored (bridge works in borderless window)");
            return 0;
        }
        return ((delegate* unmanaged<IntPtr, int, IntPtr, int>)SwapHooks.Orig(sc, Com.SC_SetFullscreenState))(sc, fullscreen, target);
    }

    [UnmanagedCallersOnly]
    internal static int GetFullscreenStateHook(IntPtr sc, int* fullscreen, IntPtr* target)
    {
        if (Bridge.Active && sc == Bridge.UnitySwapChain)
        {
            if (fullscreen != null) *fullscreen = _fakeFullscreen;
            if (target != null)
            {
                // like a real fullscreen swapchain: an AddRef'ed output (the caller releases it); IDXGISwapChain::GetContainingOutput = slot 15
                *target = IntPtr.Zero;
                if (_fakeFullscreen != 0) { IntPtr o; if (((delegate* unmanaged<IntPtr, IntPtr*, int>)Native.Vtbl(sc, 15))(sc, &o) >= 0) *target = o; }
            }
            return 0;
        }
        return ((delegate* unmanaged<IntPtr, int*, IntPtr*, int>)SwapHooks.Orig(sc, Com.SC_GetFullscreenState))(sc, fullscreen, target);
    }

    [UnmanagedCallersOnly]
    internal static IntPtr GetWaitableHook(IntPtr sc)
    {
        if (Bridge.Active && sc == Bridge.UnitySwapChain && Bridge.Waitable != IntPtr.Zero)
        {
            Native.Log("GetFrameLatencyWaitableObject: Unity gets OUR swapchain's waitable");
            return Bridge.Waitable;
        }
        return ((delegate* unmanaged<IntPtr, IntPtr>)SwapHooks.Orig(sc, Com.SC2_GetFrameLatencyWaitableObject))(sc);
    }

    [UnmanagedCallersOnly]
    internal static int SetMaxLatencyHook(IntPtr sc, uint n)
    {
        var real = (delegate* unmanaged<IntPtr, uint, int>)SwapHooks.Orig(sc, Com.SC2_SetMaximumFrameLatency);
        if (Bridge.Active && sc == Bridge.UnitySwapChain && Bridge.OurSwapChain != IntPtr.Zero && Bridge.Waitable != IntPtr.Zero)   // never on the SL swapchain (its waitable belongs to the SL pacer)
        {
            int hr2 = ((delegate* unmanaged<IntPtr, uint, int>)Native.Vtbl(Bridge.OurSwapChain, Com.SC2_SetMaximumFrameLatency))(Bridge.OurSwapChain, n);
            Native.Log($"SetMaximumFrameLatency({n}) -> also on our swapchain hr=0x{hr2:x8}");
        }
        return real(sc, n);
    }

    [DllImport("user32")] private static extern bool GetClientRect(IntPtr hwnd, int* rect);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void OnPresent(string kind, uint sync, uint flags)
    {
        var n = ++_presents;
        if (n <= 3) Native.Log($"{kind} #{n} sync={sync} flags=0x{flags:x}");
        if (n % 1000 == 0)
        {
            var t = Clock.ElapsedTicks;
            var dt = (t - _lastStatTicks) / (double)Stopwatch.Frequency;
            if (_lastStatTicks != 0) Native.Log($"presents={n} avg={(n - _lastStatCount) / dt:F1}/s sync={sync}");
            _lastStatTicks = t; _lastStatCount = n;
        }
    }
}
