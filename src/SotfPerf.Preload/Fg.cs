using System.Runtime.InteropServices;
using System.Text;

namespace SotfPerf.Preload;

/// <summary>
/// Stage 4: NVIDIA DLSS Frame Generation via Streamline on the bridge's own D3D12 device/swapchain.
/// The game itself stays on D3D11; SL only ever sees our D3D12 objects (DXGI factory proxy mode, no global vtable hooks).
/// Per frame (render thread, inside Unity's Present): slSetConstants + slSetTagForFrame(depth, MV, HUD-less) + PCL present
/// markers + Present through the SL proxy swapchain. Simulation/render-submit markers and slReflexSleep come from the
/// managed mod on Unity's main thread (Api.BeginFrame / Api.Marker).
/// Any SL error at runtime switches DLSS-G off (the bridge keeps presenting normally) — never a black screen.
/// </summary>
internal static unsafe class Fg
{
    public static bool Enabled;          // SL initialised and DLSS-G usable
    public static bool Broken;           // runtime failure: keep presenting without FG
    public static string LastError = "";
    public static int Mode;              // current DLSSGMode sent to SL (0 off, 1 on)
    public static bool WantOn = true;    // user setting (menu / config)
    public static bool Loaded;           // DLSS-G feature loaded in SL (false after the user turned it off at runtime: no DLSS-G overhead)
    public static int NumFramesActuallyPresented, Status, MaxFramesToGenerate;
    /// <summary>Requested output multiplier (config frame_multiplier / menu): 2 = x2, 3 = x3 ...; 0 = dynamic (DLSS 4.5 dynamic MFG, if supported).</summary>
    public static int Multiplier = 2;
    public static bool DynamicSupported;          // DLSSGState::bIsDynamicMFGSupported
    public static int AppliedGenerated;           // numFramesToGenerate currently set in SL (1 = x2)
    private static int _appliedMode;
    public static ulong VramEstimate;
    public static int HealthyFrames;

    private static byte* _viewport, _consts, _tags, _resDepth, _resMv, _resHudless, _options, _state, _reflex;
    private static IntPtr _lastToken;
    private static int _validStreak, _tagErrors, _constErrors, _logCount;
    private static IntPtr _logFn;

    // ------------------------------------------------------------------ init (inside Unity's CreateSwapChainForHwnd, before any of our D3D12 calls)
    public static void Init(string slDir, string logDir, long luid)
    {
        Sl.Load(slDir);
        Directory.CreateDirectory(logDir);
        var prefs = Sl.Alloc(Sl.GPreferences, 1, Sl.SzPreferences);
        var plugins = (IntPtr*)Marshal.AllocHGlobal(sizeof(IntPtr));
        plugins[0] = Marshal.StringToHGlobalUni(slDir);
        var features = (uint*)Marshal.AllocHGlobal(sizeof(uint) * 3);
        features[0] = Sl.FeatureDLSS_G; features[1] = Sl.FeatureReflex; features[2] = Sl.FeaturePCL;
        _logFn = (IntPtr)(delegate* unmanaged<uint, byte*, void>)&SlLog;
        *(byte*)(prefs + 32) = 0;                                            // showConsole
        *(uint*)(prefs + 36) = 1;                                            // logLevel eDefault
        *(IntPtr*)(prefs + 40) = (IntPtr)plugins;                            // pathsToPlugins
        *(uint*)(prefs + 48) = 1;                                            // numPathsToPlugins
        *(IntPtr*)(prefs + 56) = Marshal.StringToHGlobalUni(logDir);         // pathToLogsAndData
        *(IntPtr*)(prefs + 80) = _logFn;                                     // logMessageCallback
        // eDisableCLStateTracking | eUseDXGIFactoryProxy | eUseFrameBasedResourceTagging (no OTA downloads, no downloaded plugins)
        *(ulong*)(prefs + 88) = 0x1 | 0x20 | 0x80;
        *(IntPtr*)(prefs + 96) = (IntPtr)features;
        *(uint*)(prefs + 104) = 3;
        *(uint*)(prefs + 108) = 0;                                           // applicationId: none (engine + project id instead)
        *(uint*)(prefs + 112) = 2;                                           // EngineType::eUnity
        *(IntPtr*)(prefs + 120) = Marshal.StringToHGlobalAnsi("2022.2.16f1");
        *(IntPtr*)(prefs + 128) = Marshal.StringToHGlobalAnsi("6f3c2a91-4d7e-4b85-9a1c-5e2d8b7f0c43"); // project id of this mod
        *(uint*)(prefs + 136) = 1;                                           // RenderAPI::eD3D12
        int r = Sl.slInit(prefs, Sl.SdkVersion);
        if (r != 0) throw new InvalidOperationException("slInit: " + Sl.R(r));

        var ai = Sl.Alloc(Sl.GAdapterInfo, 1, Sl.SzAdapterInfo);
        var pl = (long*)Marshal.AllocHGlobal(8); *pl = luid;
        *(IntPtr*)(ai + 32) = (IntPtr)pl; *(uint*)(ai + 40) = 8;
        r = Sl.slIsFeatureSupported(Sl.FeatureDLSS_G, ai);
        Caps.OnDlssgSupported(r == 0);
        if (r != 0) throw new InvalidOperationException("DLSS-G not supported on this system: " + Sl.R(r));
        r = Sl.slIsFeatureSupported(Sl.FeatureReflex, ai);
        Native.Log($"fg: slInit OK (SL 2.14.16), DLSS-G supported, Reflex supported={(r == 0 ? "yes" : Sl.R(r))}");

        _viewport = Sl.Alloc(Sl.GViewport, 1, Sl.SzViewport); *(uint*)(_viewport + 32) = 0;
        _consts = Sl.Alloc(Sl.GConstants, 2, Sl.SzConstants);
        _resDepth = Sl.Alloc(Sl.GResource, 1, Sl.SzResource);
        _resMv = Sl.Alloc(Sl.GResource, 1, Sl.SzResource);
        _resHudless = Sl.Alloc(Sl.GResource, 1, Sl.SzResource);
        _tags = (byte*)Marshal.AllocHGlobal(Sl.SzResourceTag * 3);
        for (int i = 0; i < 3; i++)
        {
            var t = _tags + i * Sl.SzResourceTag;
            new Span<byte>(t, Sl.SzResourceTag).Clear();
            *(Guid*)(t + 8) = Sl.GResourceTag; *(ulong*)(t + 24) = 1;
        }
        _options = Sl.Alloc(Sl.GDLSSGOptions, 5, Sl.SzDLSSGOptions);
        _state = Sl.Alloc(Sl.GDLSSGState, 4, Sl.SzDLSSGState);
        _reflex = Sl.Alloc(Sl.GReflexOptions, 1, Sl.SzReflexOptions);
    }

    /// <summary>After our D3D12 device exists: hand it to SL, resolve feature functions, enable Reflex low latency.</summary>
    public static void AfterDevice(IntPtr device)
    {
        int r = Sl.slSetD3DDevice(device);
        if (r != 0) throw new InvalidOperationException("slSetD3DDevice: " + Sl.R(r));
        Sl.LoadFeatureFunctions();
        *(int*)(_reflex + 32) = ReflexOff ? 0 : 1;   // ReflexMode eOff (test switch) / eLowLatency (default)
        r = Sl.slReflexSetOptions(_reflex);
        Native.Log($"fg: device set, feature functions resolved, Reflex {(ReflexOff ? "OFF (developer test switch; PCL markers still sent)" : "low-latency")}: {Sl.R(r)}");
        Enabled = true;
        try { PollState(); Native.Log($"fg: capabilities: numFramesToGenerateMax={MaxFramesToGenerate} (up to x{MaxFramesToGenerate + 1}), dynamic MFG={(DynamicSupported ? "yes" : "no")}; requested x{(Multiplier == 0 ? "auto" : Multiplier.ToString())}"); }
        catch (Exception e) { Native.Log("fg: capability probe: " + e.Message); }
    }

    // ------------------------------------------------------------------ managed main thread (via Api)
    public static IntPtr BeginFrame(uint index)
    {
        if (!Enabled) return IntPtr.Zero;
        IntPtr tok;
        if (Sl.slGetNewFrameToken(&tok, &index) != 0) return IntPtr.Zero;
        Sl.slReflexSleep(tok);
        Sl.slPCLSetMarker(Sl.MarkerSimStart, tok);
        return tok;
    }

    public static void Marker(uint marker, IntPtr token)
    {
        if (Enabled && token != IntPtr.Zero) Sl.slPCLSetMarker(marker, token);
    }

    // ------------------------------------------------------------------ render thread, inside Unity's Present (Bridge.Lock held)
    /// <summary>Returns the token used for the present markers (or zero).</summary>
    public static IntPtr BeforePresent(in FrameConstants c, IntPtr depth12, IntPtr mv12, IntPtr hudless12, uint w, uint h)
    {
        if (!Enabled) return IntPtr.Zero;
        if (!Loaded)
        {
            // DLSS-G unloaded by the user: only Reflex/PCL stay active (present markers of this frame)
            if (c.Token == IntPtr.Zero) return IntPtr.Zero;
            Sl.slPCLSetMarker(Sl.MarkerPresentStart, c.Token);
            return c.Token;
        }
        bool valid = c.Token != IntPtr.Zero && depth12 != IntPtr.Zero && mv12 != IntPtr.Zero && hudless12 != IntPtr.Zero && !Broken && c.RenderW > 0;
        _validStreak = valid ? _validStreak + 1 : 0;
        int want = WantOn && _validStreak >= 3 ? 1 : 0;     // hysteresis: loading screens / missing inputs -> off immediately, on after 3 good frames
        if (want != Mode) SetMode(want, c.RenderW, c.RenderH, w, h);
        else if (want == 1 && (FramesToGenerate() != AppliedGenerated || ModeValue() != _appliedMode)) SetMode(1, c.RenderW, c.RenderH, w, h);   // multiplier changed in the menu
        if (!valid) return IntPtr.Zero;
        _lastToken = c.Token;

        // ---- common constants (matrices already in SL row-major/row-vector convention, computed by the mod)
        var k = _consts;
        fixed (float* src = c.ViewToClip) Buffer.MemoryCopy(src, k + 32, 64, 64);
        fixed (float* src = c.ClipToView) Buffer.MemoryCopy(src, k + 96, 64, 64);
        var id = (float*)(k + 160); for (int i = 0; i < 16; i++) id[i] = (i % 5 == 0) ? 1f : 0f;   // clipToLensClip = identity
        fixed (float* src = c.ClipToPrevClip) Buffer.MemoryCopy(src, k + 224, 64, 64);
        fixed (float* src = c.PrevClipToClip) Buffer.MemoryCopy(src, k + 288, 64, 64);
        *(float*)(k + 352) = c.JitterX; *(float*)(k + 356) = c.JitterY;
        *(float*)(k + 360) = -1f; *(float*)(k + 364) = -1f;          // mvecScale: HDRP MVs are UV deltas (current - previous)
        *(float*)(k + 368) = 0f; *(float*)(k + 372) = 0f;            // cameraPinholeOffset
        fixed (float* p = c.CameraPos) Buffer.MemoryCopy(p, k + 376, 12, 12);
        fixed (float* p = c.CameraUp) Buffer.MemoryCopy(p, k + 388, 12, 12);
        fixed (float* p = c.CameraRight) Buffer.MemoryCopy(p, k + 400, 12, 12);
        fixed (float* p = c.CameraFwd) Buffer.MemoryCopy(p, k + 412, 12, 12);
        *(float*)(k + 424) = c.Near; *(float*)(k + 428) = c.Far; *(float*)(k + 432) = c.VFov; *(float*)(k + 436) = c.Aspect;
        *(float*)(k + 440) = Sl.InvalidFloat;                        // motionVectorsInvalidValue (not used)
        k[444] = 1;                      // depthInverted (reversed-Z)
        k[445] = 1;                      // cameraMotionIncluded
        k[446] = 0;                      // motionVectors3D
        k[447] = (byte)(c.Reset != 0 ? 1 : 0);
        k[448] = 0;                      // orthographicProjection
        k[449] = 0;                      // motionVectorsDilated
        k[450] = 0;                      // motionVectorsJittered (HDRP MVs use non-jittered matrices)
        *(float*)(k + 452) = 40f;        // minRelativeLinearDepthObjectSeparation (default)
        int r = Sl.slSetConstants(k, c.Token, _viewport);
        if (r != 0 && _constErrors++ < 5) Native.Log("fg: slSetConstants " + Sl.R(r));

        // ---- tags (shared D3D12 textures, COMMON state between frames, valid until present)
        SetRes(_resDepth, depth12, (uint)c.RenderW, (uint)c.RenderH, 41);
        SetRes(_resMv, mv12, (uint)c.RenderW, (uint)c.RenderH, 34);
        SetRes(_resHudless, hudless12, w, h, 28);
        SetTag(0, _resDepth, Sl.BufDepth, (uint)c.RenderW, (uint)c.RenderH);
        SetTag(1, _resMv, Sl.BufMvec, (uint)c.RenderW, (uint)c.RenderH);
        SetTag(2, _resHudless, Sl.BufHudless, w, h);
        r = Sl.slSetTagForFrame(c.Token, _viewport, _tags, 3, IntPtr.Zero);
        if (r != 0 && _tagErrors++ < 5) Native.Log("fg: slSetTagForFrame " + Sl.R(r));

        Sl.slPCLSetMarker(Sl.MarkerPresentStart, c.Token);
        return c.Token;
    }

    public static void AfterPresent(IntPtr token, ulong frame)
    {
        if (!Enabled) return;
        if (token != IntPtr.Zero) Sl.slPCLSetMarker(Sl.MarkerPresentEnd, token);
        if (Loaded && frame % 120 == 0) PollState();
        if (!Broken && (Status == 0 || !Loaded) && ++HealthyFrames == 600) Health.OnHealthy();   // 600 frames without SL errors (focus is not required)
    }

    private static void SetRes(byte* res, IntPtr native, uint w, uint h, uint fmt)
    {
        new Span<byte>(res + 32, Sl.SzResource - 32).Clear();
        res[32] = 0;                          // ResourceType::eTex2d
        *(IntPtr*)(res + 40) = native;
        *(uint*)(res + 64) = 0;               // D3D12_RESOURCE_STATE_COMMON
        *(uint*)(res + 68) = w; *(uint*)(res + 72) = h; *(uint*)(res + 76) = fmt;
        *(uint*)(res + 80) = 1; *(uint*)(res + 84) = 1;
    }

    private static void SetTag(int i, byte* res, uint type, uint w, uint h)
    {
        var t = _tags + i * Sl.SzResourceTag;
        *(IntPtr*)(t + 32) = (IntPtr)res;
        *(uint*)(t + 40) = type;
        *(int*)(t + 44) = Sl.LifecycleValidUntilPresent;
        *(uint*)(t + 48) = 0; *(uint*)(t + 52) = 0; *(uint*)(t + 56) = w; *(uint*)(t + 60) = h;   // Extent top,left,width,height
    }

    /// <summary>Release SL's references to our shared textures (before they are destroyed/re-created).</summary>
    public static void ClearTags()
    {
        if (!Enabled || !Loaded || _lastToken == IntPtr.Zero) return;
        for (int i = 0; i < 3; i++) *(IntPtr*)(_tags + i * Sl.SzResourceTag + 32) = IntPtr.Zero;
        Sl.slSetTagForFrame(_lastToken, _viewport, _tags, 3, IntPtr.Zero);
    }

    public static void SetMode(int mode, int rw, int rh, uint w, uint h)
    {
        if (!Loaded) { Mode = 0; return; }
        var o = _options;
        new Span<byte>(o + 32, Sl.SzDLSSGOptions - 32).Clear();
        if (mode == 1 && MaxFramesToGenerate == 0) { try { PollState(); } catch { } }
        int gen = mode == 1 ? FramesToGenerate() : 1;
        int mv = mode == 1 ? ModeValue() : 0;
        *(uint*)(o + 32) = (uint)mv;          // DLSSGMode: 0 off, 1 on, 3 dynamic (only if SL reports support)
        *(uint*)(o + 36) = (uint)gen;         // numFramesToGenerate: 1 = x2 ... never above DLSSGState::numFramesToGenerateMax
        *(uint*)(o + 40) = 0;                 // flags
        *(uint*)(o + 56) = (uint)Math.Max(rw, 0); *(uint*)(o + 60) = (uint)Math.Max(rh, 0);   // mvecDepth size
        *(uint*)(o + 64) = w; *(uint*)(o + 68) = h;                                           // color size
        *(uint*)(o + 72) = 28; *(uint*)(o + 76) = 34; *(uint*)(o + 80) = 41; *(uint*)(o + 84) = 28;
        o[104] = 2;                           // bReserved15 = eInvalid
        o[112] = 0;                           // enableUserInterfaceRecomposition = eFalse
        int r = Sl.slDLSSGSetOptions(_viewport, o);
        Native.Log($"fg: DLSS-G mode {(mode == 1 ? (mv == 3 ? "DYNAMIC" : "ON") : "off")} x{gen + 1} (requested x{(Multiplier == 0 ? "auto" : Multiplier.ToString())}, supported up to x{Math.Max(1, MaxFramesToGenerate) + 1}) (render {rw}x{rh}, out {w}x{h}) -> {Sl.R(r)}");
        if (r == 0) { Mode = mode; AppliedGenerated = gen; _appliedMode = mv; }
        else if (mode == 1) Fail("slDLSSGSetOptions " + Sl.R(r));
    }

    private static void PollState()
    {
        new Span<byte>(_state + 32, Sl.SzDLSSGState - 32).Clear();
        int r = Sl.slDLSSGGetState(_viewport, _state, null);
        if (r != 0) return;
        VramEstimate = *(ulong*)(_state + 32);
        Status = *(int*)(_state + 40);
        NumFramesActuallyPresented = *(int*)(_state + 48);
        MaxFramesToGenerate = *(int*)(_state + 52);
        DynamicSupported = _state[80] == 1;   // sl::Boolean eTrue
        if (MaxFramesToGenerate > 0) Caps.OnDlssg(MaxFramesToGenerate, DynamicSupported);
        if (Status != 0 && _logCount++ < 20) Native.Log($"fg: DLSS-G status 0x{Status:x} (1=res too low, 2=Reflex not detected, 4=HDR fmt, 8=constants invalid, 16=GetCurrentBackBufferIndex not called)");
    }

    /// <summary>numFramesToGenerate for the requested multiplier, clamped to what Streamline reports for this GPU (x2 on RTX 40).</summary>
    public static int FramesToGenerate()
    {
        int max = Math.Max(1, MaxFramesToGenerate);
        int want = Multiplier <= 0 ? max : Multiplier - 1;   // dynamic: SL chooses up to the maximum
        return Math.Clamp(want, 1, max);
    }

    private static int ModeValue() => Multiplier == 0 && DynamicSupported ? 3 : 1;

    public static void Fail(string why)
    {
        Broken = true;
        LastError = why;
        Native.Log("fg: DISABLED at runtime -> " + why);
        try { if (Mode != 0) SetMode(0, 0, 0, 0, 0); } catch { }
    }

    /// <summary>Test switch (file SotfPerfOverhaul.reflex.off): Reflex low-latency mode off, markers stay (comparison runs only).</summary>
    public static bool ReflexOff = false;   // developer builds only (SOTF_DEV test switch)

    public static void Shutdown()
    {
        if (!Enabled) return;
        try { if (Mode != 0) SetMode(0, 0, 0, 0, 0); ClearTags(); } catch { }
        Enabled = false;
        int r = Sl.slShutdown();
        Native.Log("fg: slShutdown " + Sl.R(r));
        Native.Flush();
    }

    /// <summary>Latency from Reflex frame reports (times in microseconds, as reported by the driver via SL).</summary>
    public static Dictionary<string, object> ReflexLatencySummary()
    {
        var d = new Dictionary<string, object>();
        if (!Enabled || Sl.slReflexGetState == null) { d["available"] = false; return d; }
        var st = Sl.Alloc(Sl.GReflexState, 2, Sl.SzReflexState);
        try
        {
            for (int i = 0; i < 64; i++)
            {
                var r = st + Sl.ReflexReportsOffset + i * Sl.SzReflexReport; *(Guid*)(r + 8) = Sl.GReflexReport; *(ulong*)(r + 24) = 1;
                var r2 = st + Sl.ReflexReports2Offset + i * Sl.SzReflexReport2; *(Guid*)(r2 + 8) = Sl.GReflexReport2; *(ulong*)(r2 + 24) = 1;
            }
            int res = Sl.slReflexGetState(st);
            d["result"] = Sl.R(res);
            d["lowLatencyAvailable"] = st[32] != 0;
            d["latencyReportAvailable"] = st[33] != 0;
            var simToPresentEnd = new List<double>(); var simToGpuEnd = new List<double>(); var gpuFrame = new List<double>();
            for (int i = 0; i < 64; i++)
            {
                var r = (ulong*)(st + Sl.ReflexReportsOffset + i * Sl.SzReflexReport + 32);
                ulong sim = r[2], presentEnd = r[7], gpuEnd = r[13];
                if (sim == 0) continue;
                if (presentEnd > sim) simToPresentEnd.Add((presentEnd - sim) / 1000.0);
                if (gpuEnd > sim) simToGpuEnd.Add((gpuEnd - sim) / 1000.0);
                var gft = *(uint*)(st + Sl.ReflexReportsOffset + i * Sl.SzReflexReport + 148);
                if (gft > 0) gpuFrame.Add(gft / 1000.0);
            }
            static object S(List<double> v) => v.Count == 0 ? "n/a" : new Dictionary<string, object> { ["n"] = v.Count, ["avgMs"] = Math.Round(v.Average(), 2), ["minMs"] = Math.Round(v.Min(), 2), ["maxMs"] = Math.Round(v.Max(), 2) };
            d["simStartToPresentEnd"] = S(simToPresentEnd);
            d["simStartToGpuRenderEnd"] = S(simToGpuEnd);
            d["gpuFrameTime"] = S(gpuFrame);
            d["note"] = "Reflex reports of the presenting (bridge D3D12) device; game GPU work runs on D3D11 and is only partly reflected";
        }
        catch (Exception e) { d["error"] = e.Message; }
        finally { Marshal.FreeHGlobal((IntPtr)st); }
        return d;
    }

    [UnmanagedCallersOnly]
    private static void SlLog(uint type, byte* msg)
    {
        try
        {
            // keep warnings/errors always; info only for the first lines (startup)
            if (type == 0 && _slInfoLines++ > 400) return;
            var s = Marshal.PtrToStringAnsi((IntPtr)msg)?.TrimEnd() ?? "";
            Native.Log($"SL[{(type == 0 ? "info" : type == 1 ? "WARN" : "ERROR")}] {s}");
        }
        catch { }
    }
    private static int _slInfoLines;
}
