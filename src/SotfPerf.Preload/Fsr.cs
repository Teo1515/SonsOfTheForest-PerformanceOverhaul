using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SotfPerf.Preload;

/// <summary>
/// AMD FSR Frame Generation (FSR SDK 2.4.0; on non-RDNA4 GPUs the API selects "FidelityFX Super Resolution Frame Generation
/// (Swapchain) 3.1.7" + analytical frame generation 3.1.x) on the bridge's own D3D12 device — the second frame-generation backend.
/// Never together with DLSS-G: in FSR mode Streamline is not loaded at all (backend chosen at game start).
///  - our swapchain on the real window is AMD's frame-generation swapchain (implements IDXGISwapChain4; paces real + generated frames
///    with its own threads);
///  - per frame (render thread, inside Unity's Present): ffxConfigure (on/off, HUD-less colour) + the "prepare" pass (depth, motion
///    vectors, camera) recorded into the bridge's command list; the swapchain calls back during Present to dispatch generation.
/// Any FSR error at runtime switches generation off (the swapchain keeps presenting normally) — never a black screen.
/// Frame generation is independent of upscaling since FSR 3.1 (it does not need FSR upscaling).
/// </summary>
internal static unsafe class Fsr
{
    public static bool Enabled;          // contexts created and usable
    public static bool Broken;           // runtime failure: keep presenting without generation
    public static string LastError = "";
    public static bool WantOn = true;    // user setting (menu / config)
    public static bool On;               // frameGenerationEnabled as last configured
    public static string Provider = "";  // provider name reported by the FSR API (e.g. which frame-generation version runs)
    public static long Dispatches;       // frame-generation dispatches requested by the swapchain (one per generated frame batch)
    public static int GeneratedPerDispatch;
    public const int MaxMultiplier = 2;
    /// <summary>Interpolation on an async compute queue (FFX_FRAMEGENERATION_ENABLE_ASYNC_WORKLOAD_SUPPORT + allowAsyncWorkloads).
    /// Experimental (switch file SotfPerfOverhaul.fsr.async next to the patcher); default off = AMD's recommended synchronous mode.</summary>
    public static bool Async = false;  // the FSR frame-generation swapchain generates one frame per rendered frame

    private static IntPtr* _scCtx, _fgCtx;          // ffxContext handles (unmanaged storage: their address is passed to the API)
    private static IntPtr _swapchain4;              // IDXGISwapChain4* returned by AMD (our reference)
    private static byte* _cfg, _prep;
    private static ulong _frameId;
    private static long _lastTicks;
    private static int _validStreak, _errors, _cbLogged;
    private static uint _fgW, _fgH;
    private static IntPtr _logFn;

    // ------------------------------------------------------------------ init (bridge start, before our swapchain exists)
    public static void Init(string dir)
    {
        Ffx.Load(dir);
        _scCtx = (IntPtr*)Marshal.AllocHGlobal(sizeof(IntPtr)); *_scCtx = IntPtr.Zero;
        _fgCtx = (IntPtr*)Marshal.AllocHGlobal(sizeof(IntPtr)); *_fgCtx = IntPtr.Zero;
        _cfg = Ffx.Alloc(Ffx.TFgConfigure, 144);
        _prep = Ffx.Alloc(Ffx.TFgPrepareV2, 232);
        Native.Log($"fsr: loader loaded ({dir})");
    }

    /// <summary>Creates AMD's frame-generation swapchain on the real window (replaces IDXGIFactory2::CreateSwapChainForHwnd).
    /// Returns an IDXGISwapChain4* (one reference owned by the caller is NOT added: release via <see cref="ReleaseSwapChain"/>).</summary>
    public static IntPtr CreateSwapChain(IntPtr factory, IntPtr queue, IntPtr hwnd, uint* desc1)
    {
        var d = Ffx.Alloc(Ffx.TScForHwndDX12, 64);
        var ver = Ffx.Alloc(Ffx.TScVersionDX12, 24);
        try
        {
            *(uint*)(ver + 16) = Ffx.ScVersion;
            *(IntPtr*)(d + 8) = (IntPtr)ver;               // pNext: version structure (required since SDK 2.1)
            IntPtr sc = IntPtr.Zero;
            *(IntPtr*)(d + 16) = (IntPtr)(&sc);            // IDXGISwapChain4** swapchain (out)
            *(IntPtr*)(d + 24) = hwnd;
            *(IntPtr*)(d + 32) = (IntPtr)desc1;            // DXGI_SWAP_CHAIN_DESC1*
            *(IntPtr*)(d + 40) = IntPtr.Zero;              // fullscreen desc: windowed (borderless) like the DLSS-G path
            *(IntPtr*)(d + 48) = factory;
            *(IntPtr*)(d + 56) = queue;                    // game queue: interpolation runs here (synchronous, allowAsyncWorkloads = false)
            uint r = Ffx.CreateContext(_scCtx, d, IntPtr.Zero);
            if (r != 0 || sc == IntPtr.Zero) throw new InvalidOperationException("ffxCreateContext(frame-generation swapchain) " + Ffx.R(r));
            _swapchain4 = sc;
            Native.Log($"fsr: frame-generation swapchain created 0x{sc.ToInt64():x} ({desc1[0]}x{desc1[1]}, buffers {desc1[7]}, flags 0x{desc1[11]:x})");
            return sc;
        }
        finally { Marshal.FreeHGlobal((IntPtr)d); Marshal.FreeHGlobal((IntPtr)ver); }
    }

    /// <summary>Frame-generation context (display size = our swapchain size; render size up to the same).</summary>
    public static void CreateFg(IntPtr device, uint w, uint h)
    {
        var d = Ffx.Alloc(Ffx.TFgCreate, 40);
        var be = Ffx.Alloc(Ffx.TBackendDX12, 24);
        var ver = Ffx.Alloc(Ffx.TFgVersion, 24);
        try
        {
            *(uint*)(ver + 16) = Ffx.FgVersion;
            *(IntPtr*)(d + 8) = (IntPtr)be;            // chain: backend -> version
            *(IntPtr*)(be + 8) = (IntPtr)ver;
            *(IntPtr*)(be + 16) = device;
            *(uint*)(d + 16) = Ffx.CreateDepthInverted | (Async ? 1u : 0u);   // reversed-Z (HDRP), finite far plane; MVs at render resolution, not jittered; async workload support (experimental)
            *(uint*)(d + 20) = w; *(uint*)(d + 24) = h;   // displaySize
            *(uint*)(d + 28) = w; *(uint*)(d + 32) = h;   // maxRenderSize
            *(uint*)(d + 36) = Ffx.FmtRGBA8;              // backBufferFormat (DXGI R8G8B8A8_UNORM, same as Unity's)
            uint r = Ffx.CreateContext(_fgCtx, d, IntPtr.Zero);
            if (r != 0) throw new InvalidOperationException("ffxCreateContext(frame generation) " + Ffx.R(r));
            _fgW = w; _fgH = h;
            Provider = QueryProvider();
            // errors + warnings of the FSR runtime into our log (global debug message callback, configured on the created context)
            try
            {
                _logFn = (IntPtr)(delegate* unmanaged<uint, char*, void>)&FfxLog;
                var dbg = Ffx.Alloc(Ffx.TGlobalDebug, 40);
                *(IntPtr*)(dbg + 24) = _logFn;           // fpMessage
                *(uint*)(dbg + 32) = 0x2;                // FFX_API_CONFIGURE_GLOBALDEBUG_LEVEL_WARNINGS
                Native.Log("fsr: debug messages -> log: " + Ffx.R(Ffx.Configure(_fgCtx, dbg)));
            }
            catch (Exception e) { Native.Log("fsr: debug callback: " + e.Message); }
            Enabled = true;
            Native.Log($"fsr: frame-generation context created {w}x{h}, provider '{Provider}', async workloads {(Async ? "ON (experimental)" : "off")}");
        }
        finally { Marshal.FreeHGlobal((IntPtr)d); Marshal.FreeHGlobal((IntPtr)be); Marshal.FreeHGlobal((IntPtr)ver); }
    }

    private static string QueryProvider()
    {
        var q = Ffx.Alloc(Ffx.TGetProviderVersion, 32);
        try
        {
            uint r = Ffx.Query(_fgCtx, q);
            var name = *(IntPtr*)(q + 24);
            return r == 0 && name != IntPtr.Zero ? $"{Marshal.PtrToStringAnsi(name)} (id 0x{*(ulong*)(q + 16):x})" : "unknown (" + Ffx.R(r) + ")";
        }
        catch (Exception e) { return "query failed: " + e.Message; }
        finally { Marshal.FreeHGlobal((IntPtr)q); }
    }

    // ------------------------------------------------------------------ per frame (render thread, Bridge.Lock held)
    /// <summary>Before the bridge closes its command list: configure this frame and record the prepare pass (depth, motion vectors,
    /// camera) into <paramref name="list"/>. Returns whether generation is enabled for this frame.</summary>
    public static bool BeforeClose(IntPtr list, in FrameConstants c, IntPtr depth12, IntPtr mv12, IntPtr hudless12, uint w, uint h)
    {
        if (!Enabled) return false;
        bool valid = depth12 != IntPtr.Zero && mv12 != IntPtr.Zero && c.RenderW > 0 && c.RenderH > 0 && !Broken;
        _validStreak = valid ? _validStreak + 1 : 0;
        bool want = WantOn && _validStreak >= 3;   // loading screens / missing inputs -> off at once, on after 3 good frames
        ulong id = ++_frameId;
        long now = Stopwatch.GetTimestamp();
        float dtMs = _lastTicks == 0 ? 16.6f : (float)((now - _lastTicks) * 1000.0 / Stopwatch.Frequency);
        _lastTicks = now;
        try
        {
            // ---- configure (every frame; same frameID as the prepare pass)
            var k = _cfg;
            new Span<byte>(k + 16, 144 - 16).Clear();
            *(IntPtr*)(k + 16) = _swapchain4;                                   // swapChain
            *(IntPtr*)(k + 40) = (IntPtr)(delegate* unmanaged<byte*, void*, uint>)&DispatchCallback;   // frameGenerationCallback
            *(IntPtr*)(k + 48) = (IntPtr)_fgCtx;                                // frameGenerationCallbackUserContext
            k[56] = (byte)(want ? 1 : 0);                                       // frameGenerationEnabled
            k[57] = (byte)(Async ? 1 : 0);                                      // allowAsyncWorkloads
            if (want && hudless12 != IntPtr.Zero) Ffx.Res(k + 64, hudless12, Ffx.FmtRGBA8, w, h);   // HUDLessColor: UI detection
            *(uint*)(k + 112) = 0;                                              // flags
            k[116] = 0;                                                         // onlyPresentGenerated
            *(int*)(k + 120) = 0; *(int*)(k + 124) = 0; *(int*)(k + 128) = (int)w; *(int*)(k + 132) = (int)h;   // generationRect
            *(ulong*)(k + 136) = id;
            uint r = Ffx.Configure(_fgCtx, k);
            if (r != 0) { Fail("ffxConfigure " + Ffx.R(r)); return false; }
            if (want != On) { On = want; Native.Log($"fsr: frame generation {(want ? "ON" : "off")} (frame {id}, render {c.RenderW}x{c.RenderH}, out {w}x{h})"); }
            if (!want) return false;

            // ---- prepare pass: depth + motion vectors + camera of THIS frame, recorded into our command list
            var p = _prep;
            new Span<byte>(p + 16, 232 - 16).Clear();
            *(ulong*)(p + 16) = id;                                            // frameID
            *(uint*)(p + 24) = 0;                                              // flags
            *(IntPtr*)(p + 32) = list;                                         // commandList
            *(uint*)(p + 40) = (uint)c.RenderW; *(uint*)(p + 44) = (uint)c.RenderH;   // renderSize
            *(float*)(p + 48) = c.JitterX; *(float*)(p + 52) = c.JitterY;     // jitterOffset (pixels)
            // HDRP motion vectors: UV delta (current - previous); FSR wants pixels pointing to the previous position
            *(float*)(p + 56) = -c.RenderW; *(float*)(p + 60) = -c.RenderH;   // motionVectorScale
            *(float*)(p + 64) = dtMs;                                          // frameTimeDelta (ms)
            p[68] = (byte)(c.Reset != 0 ? 1 : 0);                              // reset
            *(float*)(p + 72) = c.Near; *(float*)(p + 76) = c.Far; *(float*)(p + 80) = c.VFov;   // radians
            *(float*)(p + 84) = 1f;                                            // viewSpaceToMetersFactor (Unity units = metres)
            Ffx.Res(p + 88, depth12, Ffx.FmtR32F, w, h);
            Ffx.Res(p + 136, mv12, Ffx.FmtRG16F, w, h);
            fixed (float* src = c.CameraPos) Buffer.MemoryCopy(src, p + 184, 12, 12);
            fixed (float* src = c.CameraUp) Buffer.MemoryCopy(src, p + 196, 12, 12);
            fixed (float* src = c.CameraRight) Buffer.MemoryCopy(src, p + 208, 12, 12);
            fixed (float* src = c.CameraFwd) Buffer.MemoryCopy(src, p + 220, 12, 12);
            r = Ffx.Dispatch(_fgCtx, p);
            if (r != 0) { Fail("ffxDispatch(prepare) " + Ffx.R(r)); return false; }
            return true;
        }
        catch (Exception e) { Fail("BeforeClose: " + e.Message); return false; }
    }

    /// <summary>Called by AMD's swapchain during Present (render thread) to record the generation workload.</summary>
    [UnmanagedCallersOnly]
    private static uint DispatchCallback(byte* desc, void* user)
    {
        try
        {
            Dispatches++;
            GeneratedPerDispatch = *(int*)(desc + 264);   // ffxDispatchDescFrameGeneration::numGeneratedFrames
            if (_cbLogged++ < 2) Native.Log($"fsr: generation dispatch #{Dispatches}: numGeneratedFrames={GeneratedPerDispatch}");
            return Ffx.Dispatch((IntPtr*)user, desc);
        }
        catch { return 1; }
    }

    [UnmanagedCallersOnly]
    private static void FfxLog(uint type, char* msg)
    {
        try
        {
            if (_errors++ > 200) return;
            Native.Log($"FSR[{(type == 0 ? "ERROR" : "WARN")}] {new string(msg).TrimEnd()}");
        }
        catch { }
    }

    public static void Fail(string why)
    {
        Broken = true;
        LastError = why;
        Native.Log("fsr: DISABLED at runtime -> " + why);
        try { if (On) SetOff(); } catch { }
    }

    /// <summary>Generation off (the swapchain keeps presenting rendered frames).</summary>
    private static void SetOff()
    {
        var k = _cfg;
        new Span<byte>(k + 16, 144 - 16).Clear();
        *(IntPtr*)(k + 16) = _swapchain4;
        *(ulong*)(k + 136) = ++_frameId;
        Ffx.Configure(_fgCtx, k);
        On = false;
    }

    // ------------------------------------------------------------------ resize / shutdown
    /// <summary>Before our swapchain is resized: generation off and the frame-generation context destroyed (its size changes).</summary>
    public static void BeforeResize()
    {
        if (!Enabled) return;
        try { if (On) SetOff(); } catch { }
        DestroyFg();
    }

    public static void AfterResize(IntPtr device, uint w, uint h)
    {
        if (Broken || _swapchain4 == IntPtr.Zero) return;
        try { CreateFg(device, w, h); }
        catch (Exception e) { Fail("re-create after resize: " + e.Message); }
    }

    private static void DestroyFg()
    {
        Enabled = false;
        if (_fgCtx != null && *_fgCtx != IntPtr.Zero)
        {
            uint r = Ffx.DestroyContext(_fgCtx, IntPtr.Zero);
            Native.Log("fsr: frame-generation context destroyed: " + Ffx.R(r));
            *_fgCtx = IntPtr.Zero;
        }
    }

    /// <summary>Shutdown order from the SDK docs: generation off -> FG context -> swapchain context -> last COM reference.</summary>
    public static void ReleaseSwapChain()
    {
        try { if (On && Enabled) SetOff(); } catch { }
        DestroyFg();
        if (_scCtx != null && *_scCtx != IntPtr.Zero)
        {
            uint r = Ffx.DestroyContext(_scCtx, IntPtr.Zero);
            Native.Log("fsr: swapchain context destroyed: " + Ffx.R(r));
            *_scCtx = IntPtr.Zero;
        }
        if (_swapchain4 != IntPtr.Zero) { uint left = Com.Release(_swapchain4); _swapchain4 = IntPtr.Zero; Native.Log($"fsr: swapchain released (refs left {left})"); }
    }

    public static string StatusText => !Enabled && !Broken ? "FSR FG not active" :
        $"FSR FG {(On ? "ON" : "off")} provider='{Provider}' dispatches={Dispatches} generated/dispatch={GeneratedPerDispatch}{(Broken ? " BROKEN: " + LastError : "")}";
}
