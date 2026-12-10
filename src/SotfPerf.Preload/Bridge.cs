using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SotfPerf.Preload;

/// <summary>
/// Stage‑2 bridge: Unity keeps rendering with D3D11 into a swapchain that lives on a hidden "dummy" window; every Unity Present
/// copies the finished backbuffer into a D3D11/D3D12 shared texture, and our own D3D12 swapchain on the REAL game window
/// presents it. This is the carrier for frame generation (Streamline DLSS‑G needs a D3D12 swapchain). No FG in this stage.
/// Fail‑safe: if anything in <see cref="TryCreate"/> fails, Unity gets its normal swapchain on the real window.
/// </summary>
internal static unsafe class Bridge
{
    private const int Ring = 3;
    private const int Fmt = 28; // DXGI_FORMAT_R8G8B8A8_UNORM (what Unity uses; checked at creation)
    public static readonly object Lock = new();

    public static bool Active;
    public static bool InOwnCreate;
    public static bool UseSL;                       // Stage 4: DLSS-G via Streamline on our D3D12 side
    public static bool UseFsr;                      // 0.6: AMD FSR frame generation on our D3D12 side (never together with UseSL)
    public static string FfxDir = "";               // folder with AMD's signed amd_fidelityfx_*_dx12.dll
    public static bool NoRuntimeUnload = false;            // dev switch (SotfPerfOverhaul.nounload): keep DLSS-G loaded when the user turns it off
    public static string SlDir, SlLogDir;
    public static long RealPresents;                // presents on the real (SL-owned) swapchain = frames actually sent to the display
    private static long _statReal0;
    public static IntPtr UnitySwapChain, OurSwapChain;
    public static IntPtr RealHwnd, DummyHwnd;

    private static IntPtr _dev11, _dev1, _dev5, _ctx, _ctx4;
    private static IntPtr _factory4, _adapter12, _dev12, _queue, _list, _waitable;
    // shared textures per kind: 0 = color (with UI), 1 = HUD-less color, 2 = depth R32F, 3 = motion vectors RG16F
    public const int KColor = 0, KHudless = 1, KDepth = 2, KMv = 3, Kinds = 4;
    private static readonly int[] KindFormat = { Fmt, Fmt, 41 /*R32_FLOAT*/, 34 /*R16G16_FLOAT*/ };
    private static readonly IntPtr[] Alloc = new IntPtr[Ring], Bb12 = new IntPtr[Ring];
    private static readonly IntPtr[,] Shared12 = new IntPtr[Kinds, Ring], Shared11 = new IntPtr[Kinds, Ring];
    private static readonly bool[,] SlotValid = new bool[Kinds, Ring];
    private static readonly FrameConstants[] Consts = new FrameConstants[Ring];
    public static string Status = "inactive";
    private static int _hudlessCount, _constCount;
    private static readonly ulong[] SlotDone = new ulong[Ring];
    private static IntPtr _fenceReady12, _fenceDone12, _fenceReady11, _fenceDone11, _event;
    private static IntPtr _unityBb;
    private static ulong _frame;
    private static uint _w, _h, _ourFlags;
    private static IntPtr _displayNative;   // native swapchain behind OurSwapChain (instance-hooked for frame counting; not AddRef'ed)
    private static int _offFrames;

    // stats
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static long _statT0;
    private static ulong _statF0;
    private static uint _statPc0;
    private static double _cpuMsAcc;
    // render-thread time per section: 0 D3D11 copies+signal+flush, 1 D3D12 wait/record/submit, 2 SL constants+tags,
    // 3 Present (includes any blocking in the flip queue / SL pacer), 4 after present
    private static readonly double[] _sec = new double[5];
    private static long _tMark;
    private static readonly double[] _secMax = new double[5];
    private static double _cpuMax;
    private static void Mark(int i) { long t = Clock.ElapsedTicks; double d = (t - _tMark) * 1000.0 / Stopwatch.Frequency; _sec[i] += d; if (d > _secMax[i]) _secMax[i] = d; _tMark = t; }
    private static int _logged;
    public static int LastDummyHr;

    // ------------------------------------------------------------------ creation
    /// <summary>Called from Unity's CreateSwapChainForHwnd (before Unity's own swapchain exists).</summary>
    public static bool TryCreate(IntPtr device11, IntPtr hwnd, uint* desc1)
    {
        try
        {
            if (desc1[2] != Fmt) { Native.Log($"bridge: unexpected backbuffer format {desc1[2]} -> passthrough"); return false; }
            _w = desc1[0]; _h = desc1[1];
            RealHwnd = hwnd;
            _dev11 = device11; Com.AddRef(_dev11);
            Com.Check(Com.QI(_dev11, Com.IID_ID3D11Device1, out _dev1), "QI ID3D11Device1");
            Com.Check(Com.QI(_dev11, Com.IID_ID3D11Device5, out _dev5), "QI ID3D11Device5");
            IntPtr ctx;
            ((delegate* unmanaged<IntPtr, IntPtr*, void>)Com.Fn(_dev11, Com.D11_GetImmediateContext))(_dev11, &ctx);
            _ctx = ctx;
            Com.Check(Com.QI(_ctx, Com.IID_ID3D11DeviceContext4, out _ctx4), "QI ID3D11DeviceContext4");

            // same adapter as Unity
            Com.Check(Com.QI(_dev11, Com.IID_IDXGIDevice, out var dxgiDev), "QI IDXGIDevice");
            IntPtr adapter11;
            Com.Check(((delegate* unmanaged<IntPtr, IntPtr*, int>)Com.Fn(dxgiDev, Com.DXGIDevice_GetAdapter))(dxgiDev, &adapter11), "GetAdapter");
            Com.Release(dxgiDev);
            var desc = stackalloc byte[304];
            Com.Check(((delegate* unmanaged<IntPtr, byte*, int>)Com.Fn(adapter11, Com.DXGIAdapter_GetDesc))(adapter11, desc), "Adapter GetDesc");
            Com.Release(adapter11);
            long luid = *(long*)(desc + 296);
            Caps.OnAdapter(new string((char*)desc), *(uint*)(desc + 256), *(uint*)(desc + 260), *(ulong*)(desc + 272), luid);
            Native.Log($"bridge: adapter '{new string((char*)desc)}' luid=0x{luid:x}");

            var dxgi = Native.GetModuleHandleW("dxgi.dll");
            var createFactory2 = (delegate* unmanaged<uint, Guid*, IntPtr*, int>)Native.GetProcAddress(dxgi, "CreateDXGIFactory2");
            var createDevice = (delegate* unmanaged<IntPtr, int, Guid*, IntPtr*, int>)Native.GetProcAddress(Native.LoadSystemLibrary("d3d12.dll"), "D3D12CreateDevice");
            if (UseSL)
            {
                // Streamline must be initialised before any of OUR D3D12 calls; our factory/device are SL proxies (Unity's D3D11 objects are untouched)
                Fg.Init(SlDir, SlLogDir, luid);
                createFactory2 = Sl.CreateDXGIFactory2;
                createDevice = Sl.D3D12CreateDevice;
            }
            else if (UseFsr) Fsr.Init(FfxDir);   // plain DXGI/D3D12 objects; AMD's swapchain replaces ours below
            var iidF4 = Com.IID_IDXGIFactory4; IntPtr f4;
            Com.Check(createFactory2(0, &iidF4, &f4), "CreateDXGIFactory2");
            _factory4 = f4;
            var iidA = Com.IID_IDXGIAdapter; IntPtr a12;
            Com.Check(((delegate* unmanaged<IntPtr, long, Guid*, IntPtr*, int>)Com.Fn(_factory4, Com.Factory4_EnumAdapterByLuid))(_factory4, luid, &iidA, &a12), "EnumAdapterByLuid");
            _adapter12 = a12;

            var iidD = Com.IID_ID3D12Device; IntPtr dev12;
            Com.Check(createDevice(_adapter12, 0xb000, &iidD, &dev12), "D3D12CreateDevice");
            _dev12 = dev12;
            if (UseSL) Fg.AfterDevice(_dev12);
#if SOTF_DEV
            RequestWatcher.Start();   // developer request files are polled off the render thread (developer builds only)
#endif

            var qdesc = stackalloc int[4]; // DIRECT, normal priority, no flags, node 0
            var iidQ = Com.IID_ID3D12CommandQueue; IntPtr q;
            Com.Check(((delegate* unmanaged<IntPtr, int*, Guid*, IntPtr*, int>)Com.Fn(_dev12, Com.D12_CreateCommandQueue))(_dev12, qdesc, &iidQ, &q), "CreateCommandQueue");
            _queue = q;

            // our swapchain on the real window
            // keep ALLOW_TEARING if Unity asked for it. Without SL: waitable flag, Unity paces on our swapchain.
            // With DLSS-G: NO waitable flag - the SL pacer owns it (DLSS-G guide 12.1); Unity is paced by slReflexSleep.
            _ourFlags = (desc1[11] & 0x800) | (UseSL ? 0u : 0x40u);
            CreateOurSwapChain();
            _waitable = UseSL ? IntPtr.Zero : ((delegate* unmanaged<IntPtr, IntPtr>)Com.Fn(OurSwapChain, Com.SC2_GetFrameLatencyWaitableObject))(OurSwapChain);
            if (UseSL) Fg.Loaded = true;
            if (UseFsr) { Fsr.CreateFg(_dev12, _w, _h); Caps.OnFsr(Fsr.Provider); }

            for (int i = 0; i < Ring; i++)
            {
                var iidAl = Com.IID_ID3D12CommandAllocator; IntPtr al;
                Com.Check(((delegate* unmanaged<IntPtr, int, Guid*, IntPtr*, int>)Com.Fn(_dev12, Com.D12_CreateCommandAllocator))(_dev12, 0, &iidAl, &al), "CreateCommandAllocator");
                Alloc[i] = al;
            }
            var iidL = Com.IID_ID3D12GraphicsCommandList; IntPtr list;
            Com.Check(((delegate* unmanaged<IntPtr, uint, int, IntPtr, IntPtr, Guid*, IntPtr*, int>)Com.Fn(_dev12, Com.D12_CreateCommandList))(_dev12, 0, 0, Alloc[0], IntPtr.Zero, &iidL, &list), "CreateCommandList");
            _list = list;
            ((delegate* unmanaged<IntPtr, int>)Com.Fn(_list, Com.CL_Close))(_list);

            (_fenceReady12, _fenceReady11) = SharedFence();
            (_fenceDone12, _fenceDone11) = SharedFence();
            _event = Com.CreateEventW(IntPtr.Zero, false, false, IntPtr.Zero);

            CreateSizeResources();
            DummyHwnd = DummyWindow.Create((int)_w, (int)_h);
            if (DummyHwnd == IntPtr.Zero) throw new InvalidOperationException("dummy window");
            Native.Log($"bridge: D3D12 side ready ({_w}x{_h}, ring={Ring}, ourFlags=0x{_ourFlags:x}); Unity swapchain -> dummy hwnd 0x{DummyHwnd.ToInt64():x}");
            return true;
        }
        catch (Exception e)
        {
            Native.Log("bridge: TryCreate failed -> passthrough: " + e.Message);
            Teardown();
            return false;
        }
    }

    /// <summary>Our flip-model swapchain on the real game window (same description every time).</summary>
    private static void CreateOurSwapChain()
    {
        var d = stackalloc uint[12];
        d[0] = _w; d[1] = _h; d[2] = Fmt; d[3] = 0; d[4] = 1; d[5] = 0; d[6] = 0x20; d[7] = Ring; d[8] = 0; d[9] = 4 /*FLIP_DISCARD*/; d[10] = 0; d[11] = _ourFlags;
        IntPtr sc1;
        InOwnCreate = true;
        try
        {
            if (UseFsr) { sc1 = Fsr.CreateSwapChain(_factory4, _queue, RealHwnd, d); Com.AddRef(sc1); }   // AMD keeps its own reference
            else Com.Check(((delegate* unmanaged<IntPtr, IntPtr, IntPtr, uint*, IntPtr, IntPtr, IntPtr*, int>)Com.Fn(_factory4, Com.Factory2_CreateSwapChainForHwnd))(_factory4, _queue, RealHwnd, d, IntPtr.Zero, IntPtr.Zero, &sc1), "CreateSwapChainForHwnd(D3D12)");
        }
        finally { InOwnCreate = false; }
        Com.Check(Com.QI(sc1, Com.IID_IDXGISwapChain3, out var sc3), "QI IDXGISwapChain3");
        Com.Release(sc1);
        OurSwapChain = sc3;
        ((delegate* unmanaged<IntPtr, IntPtr, uint, int>)Com.Fn(_factory4, Com.Factory_MakeWindowAssociation))(_factory4, RealHwnd, 2 /*NO_ALT_ENTER*/);
        HookDisplay();
    }

    /// <summary>Frame counting on the NATIVE swapchain that really presents to the window (with DLSS-G: real + generated frames).</summary>
    /// <summary>The DXGI swapchain that really presents to the window (behind SL's proxy), or zero.</summary>
    internal static IntPtr DisplayNative => _displayNative;

    private static void HookDisplay()
    {
        try
        {
            if (UseSL)
            {
                IntPtr nat;
                if (Sl.slGetNativeInterface(OurSwapChain, &nat) == 0 && nat != IntPtr.Zero) { _displayNative = nat; SwapHooks.Hook(nat, SwapHooks.KindDisplay); Com.Release(nat); }
                else Native.Log("bridge: slGetNativeInterface(swapchain) failed - displayed frames are counted via GetLastPresentCount only");
            }
            else if (UseFsr) _displayNative = OurSwapChain;   // AMD's object: frame statistics only, its vtable is never patched
            else { _displayNative = OurSwapChain; SwapHooks.Hook(OurSwapChain, SwapHooks.KindDisplay); }
        }
        catch (Exception e) { Native.Log("bridge: display hook: " + e.Message); }
    }

    /// <summary>Before our swapchain is released or resized (its owner may destroy/re-create the native object).</summary>
    private static void UnhookDisplay()
    {
        FrameLog.StopFlipPolling();   // its reference must be gone before the swapchain is released / re-created
        try { SwapHooks.Unhook(_displayNative); } catch { }
        _displayNative = IntPtr.Zero;
    }

    private static void GetBackBuffers()
    {
        for (int i = 0; i < Ring; i++)
        {
            var iidR = Com.IID_ID3D12Resource; IntPtr bb;
            Com.Check(((delegate* unmanaged<IntPtr, uint, Guid*, IntPtr*, int>)Com.Fn(OurSwapChain, Com.SC_GetBuffer))(OurSwapChain, (uint)i, &iidR, &bb), "GetBuffer(D3D12)");
            Bb12[i] = bb;
        }
    }

    /// <summary>
    /// The user switched DLSS-G on/off while the game runs. DLSS-G guide section 18: with DLSS-G loaded the game renders off-screen and
    /// presents through an extra queue even when DLSS-G is "off" -> to really remove that overhead the feature is unloaded and the
    /// swapchain re-created (and the other way round). Render thread, Bridge.Lock held, before any use of the backbuffers this frame.
    /// </summary>
    private static void SwitchDlssg(bool load)
    {
        Native.Log($"bridge: DLSS-G {(load ? "LOAD" : "UNLOAD")} at runtime -> re-creating our swapchain (DLSS-G guide section 18)");
        var t0 = Clock.ElapsedTicks;
        try
        {
            if (Fg.Mode != 0) Fg.SetMode(0, 0, 0, _w, _h);
            Fg.ClearTags();
            WaitIdle();
            for (int i = 0; i < Ring; i++) Com.SafeRelease(ref Bb12[i]);
            UnhookDisplay();
            uint left = Com.Release(OurSwapChain);
            OurSwapChain = IntPtr.Zero;
            int r = Sl.slSetFeatureLoaded(Sl.FeatureDLSS_G, load ? (byte)1 : (byte)0);
            Native.Log($"bridge: old swapchain released (refs left {left}), slSetFeatureLoaded(DLSS-G, {load}) -> {Sl.R(r)}");
            if (r == 0) Fg.Loaded = load;
            for (int attempt = 1; ; attempt++)
            {
                try { CreateOurSwapChain(); break; }
                catch (Exception e)
                {
                    Native.Log($"bridge: swapchain re-create attempt {attempt} failed: {e.Message}");
                    if (attempt >= 3) throw;
                    WaitIdle();
                    Thread.Sleep(20);
                }
            }
            GetBackBuffers();
            if (r != 0) Fg.Fail($"slSetFeatureLoaded(DLSS-G, {load}) " + Sl.R(r));
            Native.Log($"bridge: swapchain re-created in {(Clock.ElapsedTicks - t0) * 1000.0 / Stopwatch.Frequency:F1} ms, DLSS-G loaded={Fg.Loaded}");
        }
        catch (Exception e)
        {
            Fg.Fail("runtime DLSS-G switch: " + e.Message);
            // never stay without a swapchain on the real window: last resort = plain swapchain with DLSS-G unloaded
            if (OurSwapChain == IntPtr.Zero)
            {
                try { Sl.slSetFeatureLoaded(Sl.FeatureDLSS_G, 0); Fg.Loaded = false; CreateOurSwapChain(); GetBackBuffers(); Native.Log("bridge: recovered with a plain swapchain"); }
                catch (Exception e2) { Native.Log("bridge: RECOVERY FAILED: " + e2.Message); }
            }
        }
    }

    private static (IntPtr f12, IntPtr f11) SharedFence()
    {
        var iidF = Com.IID_ID3D12Fence; IntPtr f12;
        Com.Check(((delegate* unmanaged<IntPtr, ulong, int, Guid*, IntPtr*, int>)Com.Fn(_dev12, Com.D12_CreateFence))(_dev12, 0, 1 /*SHARED*/, &iidF, &f12), "CreateFence");
        IntPtr h;
        Com.Check(((delegate* unmanaged<IntPtr, IntPtr, IntPtr, uint, IntPtr, IntPtr*, int>)Com.Fn(_dev12, Com.D12_CreateSharedHandle))(_dev12, f12, IntPtr.Zero, 0x10000000, IntPtr.Zero, &h), "CreateSharedHandle(fence)");
        var iid11 = Com.IID_ID3D11Fence; IntPtr f11;
        int hr = ((delegate* unmanaged<IntPtr, IntPtr, Guid*, IntPtr*, int>)Com.Fn(_dev5, Com.D11_5_OpenSharedFence))(_dev5, h, &iid11, &f11);
        Com.CloseHandle(h);
        Com.Check(hr, "OpenSharedFence");
        return (f12, f11);
    }

    private static void CreateSizeResources()
    {
        var heap = stackalloc int[5]; heap[0] = 1; // D3D12_HEAP_TYPE_DEFAULT
        var rd = stackalloc byte[56];
        new Span<byte>(rd, 56).Clear();
        *(int*)(rd + 0) = 3;            // TEXTURE2D
        *(ulong*)(rd + 16) = _w;
        *(uint*)(rd + 24) = _h;
        *(ushort*)(rd + 28) = 1;        // array
        *(ushort*)(rd + 30) = 1;        // mips
        *(uint*)(rd + 36) = 1;          // sample count
        *(int*)(rd + 48) = 0x1;         // ALLOW_RENDER_TARGET
        for (int k = 0; k < Kinds; k++)
        {
            // candidates: (format, resource flags). Typeless variants and SIMULTANEOUS_ACCESS as fallbacks for D3D11 sharing.
            var cands = new List<(int fmt, int flags)> { (KindFormat[k], 0x1), (TypelessOf(KindFormat[k]), 0x1), (KindFormat[k], 0x1 | 0x20), (TypelessOf(KindFormat[k]), 0x1 | 0x20), (KindFormat[k], 0x0) };
            if (k == KDepth || k == KMv)   // + ALLOW_UNORDERED_ACCESS: the first-person overlay is composited into them by a compute shader
                cands.InsertRange(0, new[] { (KindFormat[k], 0x1 | 0x4), (TypelessOf(KindFormat[k]), 0x1 | 0x4), (KindFormat[k], 0x1 | 0x4 | 0x20), (TypelessOf(KindFormat[k]), 0x1 | 0x4 | 0x20) });
            for (int i = 0; i < Ring; i++)
            {
                SlotDone[i] = 0;
                SlotValid[k, i] = false;
                string errs = "";
                foreach (var (fmt, flags) in cands)
                {
                    *(int*)(rd + 32) = fmt;
                    *(int*)(rd + 48) = flags;
                    var iidR = Com.IID_ID3D12Resource; IntPtr r;
                    int hr = ((delegate* unmanaged<IntPtr, int*, int, byte*, int, IntPtr, Guid*, IntPtr*, int>)Com.Fn(_dev12, Com.D12_CreateCommittedResource))(_dev12, heap, 0x1 /*HEAP_FLAG_SHARED*/, rd, 0 /*COMMON*/, IntPtr.Zero, &iidR, &r);
                    if (hr < 0) { errs += $" [fmt {fmt} fl 0x{flags:x}: create 0x{hr:x8}]"; continue; }
                    IntPtr h;
                    hr = ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, uint, IntPtr, IntPtr*, int>)Com.Fn(_dev12, Com.D12_CreateSharedHandle))(_dev12, r, IntPtr.Zero, 0x10000000, IntPtr.Zero, &h);
                    if (hr < 0) { errs += $" [fmt {fmt} fl 0x{flags:x}: handle 0x{hr:x8}]"; Com.Release(r); continue; }
                    var iidT = Com.IID_ID3D11Texture2D; IntPtr t11;
                    hr = ((delegate* unmanaged<IntPtr, IntPtr, Guid*, IntPtr*, int>)Com.Fn(_dev1, Com.D11_1_OpenSharedResource1))(_dev1, h, &iidT, &t11);
                    Com.CloseHandle(h);
                    if (hr < 0) { errs += $" [fmt {fmt} fl 0x{flags:x}: open11 0x{hr:x8}]"; Com.Release(r); continue; }
                    Shared12[k, i] = r;
                    Shared11[k, i] = t11;
                    if ((k == KDepth || k == KMv) && (flags & 0x4) != 0) Uav11[k, i] = CreateUav(t11, KindFormat[k]);
                    if (i == 0 && (fmt != KindFormat[k] || flags != 0x1 || errs.Length > 0)) Native.Log($"bridge: shared kind {k} uses fmt {fmt} flags 0x{flags:x};{errs}");
                    break;
                }
                if (Shared11[k, i] == IntPtr.Zero)
                {
                    if (k == KColor) throw new InvalidOperationException("shared colour texture:" + errs);
                    if (i == 0) Native.Log($"bridge: shared kind {k} UNAVAILABLE:{errs}");
                }
            }
        }
        GetBackBuffers();
    }

    private static int TypelessOf(int fmt) => fmt switch
    {
        28 => 27,   // R8G8B8A8_UNORM -> TYPELESS
        41 => 39,   // R32_FLOAT -> R32_TYPELESS
        34 => 33,   // R16G16_FLOAT -> R16G16_TYPELESS
        _ => fmt,
    };

    private static void ReleaseSizeResources()
    {
        Com.SafeRelease(ref _unityBb);
        for (int i = 0; i < Ring; i++)
        {
            for (int k = 0; k < Kinds; k++) { Com.SafeRelease(ref Uav11[k, i]); Com.SafeRelease(ref Shared11[k, i]); Com.SafeRelease(ref Shared12[k, i]); }
            Com.SafeRelease(ref Bb12[i]);
        }
    }

    public static void AttachUnity(IntPtr unitySc)
    {
        UnitySwapChain = unitySc;
        Active = true;
        Status = "active";
        Native.Log($"bridge: ACTIVE, unity swapchain 0x{unitySc.ToInt64():x}, our swapchain 0x{OurSwapChain.ToInt64():x}");
    }

    public static void Teardown()
    {
        Active = false;
        try { if (_queue != IntPtr.Zero && _fenceDone12 != IntPtr.Zero) WaitIdle(); } catch { }
        try { if (Fg.Enabled && Fg.Loaded) { if (Fg.Mode != 0) Fg.SetMode(0, 0, 0, _w, _h); Fg.ClearTags(); } } catch { }
        // our D3D12 objects are SL proxies when UseSL: release them while SL is still alive, then shut SL down
        ReleaseSizeResources();
        for (int i = 0; i < Ring; i++) Com.SafeRelease(ref Alloc[i]);
        Com.SafeRelease(ref _list);
        Com.SafeRelease(ref _fenceReady11); Com.SafeRelease(ref _fenceDone11);
        Com.SafeRelease(ref _fenceReady12); Com.SafeRelease(ref _fenceDone12);
        UnhookDisplay();
        // FSR: generation off -> frame-generation context -> swapchain context -> COM references (SDK shutdown order)
        try { if (UseFsr) Fsr.ReleaseSwapChain(); } catch (Exception e) { Native.Log("fsr teardown: " + e.Message); }
        Com.SafeRelease(ref OurSwapChain);
        Com.SafeRelease(ref _queue);
        Com.SafeRelease(ref _dev12);
        Com.SafeRelease(ref _adapter12);
        Com.SafeRelease(ref _factory4);
        try { if (Fg.Enabled) Fg.Shutdown(); else if (Sl.Interposer != IntPtr.Zero && Sl.slShutdown != null) Sl.slShutdown(); } catch { }
        Com.SafeRelease(ref _fpDepthSrv); Com.SafeRelease(ref _fpMvSrv); Com.SafeRelease(ref _cs);
        Com.SafeRelease(ref _ctx4); Com.SafeRelease(ref _ctx);
        Com.SafeRelease(ref _dev5); Com.SafeRelease(ref _dev1); Com.SafeRelease(ref _dev11);
        if (_event != IntPtr.Zero) { Com.CloseHandle(_event); _event = IntPtr.Zero; }
    }

    private static void WaitIdle()
    {
        var v = ++_frame;
        ((delegate* unmanaged<IntPtr, IntPtr, ulong, int>)Com.Fn(_queue, Com.Q_Signal))(_queue, _fenceDone12, v);
        WaitFence(_fenceDone12, v);
    }

    private static void WaitFence(IntPtr fence, ulong v)
    {
        if (((delegate* unmanaged<IntPtr, ulong>)Com.Fn(fence, Com.F_GetCompletedValue))(fence) >= v) return;
        ((delegate* unmanaged<IntPtr, ulong, IntPtr, int>)Com.Fn(fence, Com.F_SetEventOnCompletion))(fence, v, _event);
        Com.WaitForSingleObject(_event, 2000);
    }

    // ------------------------------------------------------------------ per frame (Unity render thread, inside Unity's Present)
    public static void Frame(IntPtr unitySc, uint sync, uint flags)
    {
        long t0 = Clock.ElapsedTicks;
        _tMark = t0;
        if (UseSL && Fg.Enabled && !Fg.Broken && !NoRuntimeUnload && Fg.WantOn != Fg.Loaded)
        {
            // load at once; unload only after DLSS-G has been OFF for 5 presented frames (its pacer must leave interpolation mode
            // before the swapchain goes away - releasing it in the same frame crashed, 2026-12-09 02:06:32)
            if (Fg.WantOn) SwitchDlssg(true);
            else if (Fg.Mode == 0 && ++_offFrames >= 5) { _offFrames = 0; SwitchDlssg(false); }
        }
        else _offFrames = 0;
        if (OurSwapChain == IntPtr.Zero) return;
        if (_unityBb == IntPtr.Zero)
        {
            var iidT = Com.IID_ID3D11Texture2D; IntPtr bb;
            Com.Check(((delegate* unmanaged<IntPtr, uint, Guid*, IntPtr*, int>)Com.Fn(unitySc, Com.SC_GetBuffer))(unitySc, 0, &iidT, &bb), "GetBuffer(Unity)");
            _unityBb = bb;
        }
        var v = ++_frame;
        int s = (int)(v % Ring);
        FrameLog.OnEngineFrame();

        // --- D3D11: make sure D3D12 finished with this slot, copy, signal
        if (SlotDone[s] != 0) ((delegate* unmanaged<IntPtr, IntPtr, ulong, int>)Com.Fn(_ctx4, Com.Ctx4_Wait))(_ctx4, _fenceDone11, SlotDone[s]);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)Com.Fn(_ctx, Com.Ctx_CopyResource))(_ctx, Shared11[KColor, s], _unityBb);
        SlotValid[KColor, s] = true;
        // HUD-less: the mod blits the camera target into its RT at endCameraRendering (before uGUI) of this same frame.
        // The size must match exactly (CopyResource); on a resolution change the mod's RT and our textures differ for a frame or two.
        if (Consts[s].HudlessTex != IntPtr.Zero && Shared11[KHudless, s] != IntPtr.Zero && Consts[s].CameraFrame != 0
            && Consts[s].HudlessW == (int)_w && Consts[s].HudlessH == (int)_h)
        {
            ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)Com.Fn(_ctx, Com.Ctx_CopyResource))(_ctx, Shared11[KHudless, s], Consts[s].HudlessTex);
            SlotValid[KHudless, s] = true;
            _hudlessCount++;
        }
#if SOTF_DEV
        if (RequestWatcher.DumpRequested) { RequestWatcher.DumpRequested = false; Dump(s, v); }
#endif
        ((delegate* unmanaged<IntPtr, IntPtr, ulong, int>)Com.Fn(_ctx4, Com.Ctx4_Signal))(_ctx4, _fenceReady11, v);
        ((delegate* unmanaged<IntPtr, void>)Com.Fn(_ctx, Com.Ctx_Flush))(_ctx);
        Mark(0);

        // --- D3D12: wait for the copy, blit into our backbuffer, present
        ((delegate* unmanaged<IntPtr, IntPtr, ulong, int>)Com.Fn(_queue, Com.Q_Wait))(_queue, _fenceReady12, v);
        if (SlotDone[s] != 0) WaitFence(_fenceDone12, SlotDone[s]); // allocator reuse (normally already complete)
        ((delegate* unmanaged<IntPtr, int>)Com.Fn(Alloc[s], Com.Alloc_Reset))(Alloc[s]);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, int>)Com.Fn(_list, Com.CL_Reset))(_list, Alloc[s], IntPtr.Zero);
        uint idx = ((delegate* unmanaged<IntPtr, uint>)Com.Fn(OurSwapChain, Com.SC3_GetCurrentBackBufferIndex))(OurSwapChain);
        var b = stackalloc D3D12_RESOURCE_BARRIER[2];
        b[0] = new D3D12_RESOURCE_BARRIER { pResource = Shared12[KColor, s], Subresource = 0xffffffff, StateBefore = 0, StateAfter = 0x800 };   // COMMON -> COPY_SOURCE
        b[1] = new D3D12_RESOURCE_BARRIER { pResource = Bb12[idx], Subresource = 0xffffffff, StateBefore = 0, StateAfter = 0x400 };     // PRESENT -> COPY_DEST
        ((delegate* unmanaged<IntPtr, uint, D3D12_RESOURCE_BARRIER*, void>)Com.Fn(_list, Com.CL_ResourceBarrier))(_list, 2, b);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)Com.Fn(_list, Com.CL_CopyResource))(_list, Bb12[idx], Shared12[KColor, s]);
        b[0].StateBefore = 0x800; b[0].StateAfter = 0;
        b[1].StateBefore = 0x400; b[1].StateAfter = 0;
        ((delegate* unmanaged<IntPtr, uint, D3D12_RESOURCE_BARRIER*, void>)Com.Fn(_list, Com.CL_ResourceBarrier))(_list, 2, b);
        // --- FSR FG (0.6): configure + prepare pass (depth, motion vectors, camera of THIS frame) into the same command list
        if (UseFsr && Fsr.Enabled)
            Fsr.BeforeClose(_list, Consts[s],
                SlotValid[KDepth, s] ? Shared12[KDepth, s] : IntPtr.Zero,
                SlotValid[KMv, s] ? Shared12[KMv, s] : IntPtr.Zero,
                SlotValid[KHudless, s] ? Shared12[KHudless, s] : IntPtr.Zero, _w, _h);
        Com.Check(((delegate* unmanaged<IntPtr, int>)Com.Fn(_list, Com.CL_Close))(_list), "CommandList Close");
        var lists = stackalloc IntPtr[1]; lists[0] = _list;
        ((delegate* unmanaged<IntPtr, uint, IntPtr*, void>)Com.Fn(_queue, Com.Q_ExecuteCommandLists))(_queue, 1, lists);

        // --- DLSS-G (Stage 4): constants + tags of THIS frame, PCL present markers around the proxy Present
        Mark(1);
        IntPtr token = IntPtr.Zero;
        if (Fg.Enabled)
        {
            try
            {
                token = Fg.BeforePresent(Consts[s],
                    SlotValid[KDepth, s] ? Shared12[KDepth, s] : IntPtr.Zero,
                    SlotValid[KMv, s] ? Shared12[KMv, s] : IntPtr.Zero,
                    SlotValid[KHudless, s] ? Shared12[KHudless, s] : IntPtr.Zero, _w, _h);
            }
            catch (Exception e) { Fg.Fail("BeforePresent: " + e.Message); }
        }

        Mark(2);
        uint pf = flags & 0x200; // keep ALLOW_TEARING only
        if ((_ourFlags & 0x800) == 0) pf = 0;
        int hr = ((delegate* unmanaged<IntPtr, uint, uint, int>)Com.Fn(OurSwapChain, Com.SC_Present))(OurSwapChain, sync, pf);
        Mark(3);
        if (UseFsr) { try { FrameLog.SampleFsr(OurSwapChain); } catch { } }   // only while a capture runs
        if (Fg.Enabled) { try { Fg.AfterPresent(token, v); } catch (Exception e) { Fg.Fail("AfterPresent: " + e.Message); } }
        // signal AFTER Present: DLSS-G reads the tagged slot textures during Present, D3D11 must not overwrite them before
        ((delegate* unmanaged<IntPtr, IntPtr, ulong, int>)Com.Fn(_queue, Com.Q_Signal))(_queue, _fenceDone12, v);
        SlotDone[s] = v;
        for (int k = 0; k < Kinds; k++) SlotValid[k, s] = false;
        Consts[s] = default;
        if (!Fg.Enabled && v == 600) Health.OnHealthy();
        if (hr < 0 || _logged < 3)
        {
            _logged++;
            Native.Log($"bridge: frame {v} our Present(sync={sync}, flags=0x{pf:x}) hr=0x{hr:x8}" + (hr < 0 ? $" removedReason=0x{((delegate* unmanaged<IntPtr, int>)Com.Fn(_dev12, Com.D12_GetDeviceRemovedReason))(_dev12):x8}" : ""));
        }

        // stats
        Mark(4);
        double cpuMs = (Clock.ElapsedTicks - t0) * 1000.0 / Stopwatch.Frequency;
        _cpuMsAcc += cpuMs;
        if (cpuMs > _cpuMax) _cpuMax = cpuMs;
        if (v % 600 == 0)
        {
            var now = Clock.ElapsedTicks;
            // independent cross-check: IDXGISwapChain::GetLastPresentCount (slot 17) of our swapchain (SL forwards it to the native one)
            uint pc = 0;
            try { ((delegate* unmanaged<IntPtr, uint*, int>)Com.Fn(OurSwapChain, 17))(OurSwapChain, &pc); } catch { }
            if (_statT0 != 0)
            {
                var dt = (now - _statT0) / (double)Stopwatch.Frequency;
                var disp = RealPresents - _statReal0;
                Native.Log($"bridge: {v} frames, {(v - _statF0) / dt:F1} engine fps, {disp / dt:F1} displayed presents/s (x{(double)disp / Math.Max(1, (double)(v - _statF0)):F2}), bridge CPU {_cpuMsAcc / (v - _statF0):F3} ms/frame [d3d11 {_sec[0] / (v - _statF0):F3}, d3d12 {_sec[1] / (v - _statF0):F3}, sl {_sec[2] / (v - _statF0):F3}, present {_sec[3] / (v - _statF0):F3}, post {_sec[4] / (v - _statF0):F3}], lastPresentCount +{pc - _statPc0} (x{(pc - _statPc0) / (double)Math.Max(1, v - _statF0):F2}), dummy hr=0x{LastDummyHr:x8}, hudless {_hudlessCount}, constants {_constCount}, fp overlay {_overlayCount}/{_overlaySkipped} skipped, max per frame: total {_cpuMax:F2} ms [d3d11 {_secMax[0]:F2}, d3d12 {_secMax[1]:F2}, sl {_secMax[2]:F2}, present {_secMax[3]:F2}, post {_secMax[4]:F2}]" +
                    (Fg.Enabled ? $", DLSS-G {(Fg.Mode == 1 ? "ON" : "off")} x{Fg.AppliedGenerated + 1} status=0x{Fg.Status:x} presented/frame={Fg.NumFramesActuallyPresented}" : "") +
                    (UseFsr ? ", " + Fsr.StatusText : ""));
                Status = $"active {_w}x{_h}, {(v - _statF0) / dt:F0} engine fps, {disp / dt:F0} displayed/s, hudless {_hudlessCount}, constants {_constCount}";
                _hudlessCount = 0; _constCount = 0; _overlayCount = 0; _overlaySkipped = 0;
            }
            _statT0 = now; _statF0 = v; _cpuMsAcc = 0; Array.Clear(_sec); Array.Clear(_secMax); _cpuMax = 0; _statPc0 = pc; _statReal0 = RealPresents;
        }
    }

    // ------------------------------------------------------------------ S3 inputs (render thread, from plugin events)
    private static int NextSlot => (int)((_frame + 1) % Ring);

    private static void WaitSlotFree11(int s)
    {
        if (SlotDone[s] != 0) ((delegate* unmanaged<IntPtr, IntPtr, ulong, int>)Com.Fn(_ctx4, Com.Ctx4_Wait))(_ctx4, _fenceDone11, SlotDone[s]);
    }

    /// <summary>Camera constants + depth/MV of this frame (the mod's capture RTs were filled by the same command buffer just before).</summary>
    public static void SetConstants(FrameConstants* c)
    {
        int s = NextSlot;
        Consts[s] = *c;
        WaitSlotFree11(s);
        _constCount++;
        var box = stackalloc uint[6];
        // copy region = render size, clamped to both the source RT (SourceW/H) and our shared textures (_w/_h)
        int bw = Math.Min(Math.Min(c->RenderW, c->SourceW), (int)_w), bh = Math.Min(Math.Min(c->RenderH, c->SourceH), (int)_h);
        if (bw <= 0 || bh <= 0) return;
        box[0] = 0; box[1] = 0; box[2] = 0; box[3] = (uint)bw; box[4] = (uint)bh; box[5] = 1;
        var copy = (delegate* unmanaged<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, uint*, void>)Com.Fn(_ctx, Com.Ctx_CopySubresourceRegion);
        if (c->DepthTex != IntPtr.Zero && Shared11[KDepth, s] != IntPtr.Zero) { copy(_ctx, Shared11[KDepth, s], 0, 0, 0, 0, c->DepthTex, 0, box); SlotValid[KDepth, s] = true; }
        if (c->MvTex != IntPtr.Zero && Shared11[KMv, s] != IntPtr.Zero) { copy(_ctx, Shared11[KMv, s], 0, 0, 0, 0, c->MvTex, 0, box); SlotValid[KMv, s] = true; }
        if (_firstConstLogged++ < 3)
            Native.Log($"bridge: constants render={c->RenderW}x{c->RenderH} src={c->SourceW}x{c->SourceH} jitter=({c->JitterX:F3},{c->JitterY:F3}) near={c->Near} far={c->Far} vfov={c->VFov:F2} depth=0x{c->DepthTex.ToInt64():x} mv=0x{c->MvTex.ToInt64():x}");
    }
    private static int _firstConstLogged;

    // ------------------------------------------------------------------ first-person overlay (2nd HDRP camera: arms / held items)
    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)]
    private static extern int D3DCompile(byte* src, nuint len, string name, IntPtr defines, IntPtr include, string entry, string target, uint flags1, uint flags2, out IntPtr code, out IntPtr errors);

    private const string OverlayHlsl = @"
Texture2DArray<float>  fpD : register(t0);
Texture2DArray<float2> fpM : register(t1);
RWTexture2D<float>  outD : register(u0);
RWTexture2D<float2> outM : register(u1);
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    uint w, h, e;
    fpD.GetDimensions(w, h, e);
    if (id.x >= w || id.y >= h) return;
    float d = fpD[uint3(id.xy, 0)];
    if (d > 0.0f) { outD[id.xy] = d; outM[id.xy] = fpM[uint3(id.xy, 0)]; }   // reversed-Z: 0 = nothing drawn by the FP camera
}";
    private static IntPtr _cs;
    private static bool _csFailed;
    private static readonly IntPtr[,] Uav11 = new IntPtr[Kinds, Ring];
    private static IntPtr _fpDepthTex, _fpMvTex, _fpDepthSrv, _fpMvSrv;
    private static int _overlayCount, _overlaySkipped, _overlayLogged;

    private static IntPtr CreateUav(IntPtr tex, int fmt)
    {
        var d = stackalloc uint[5]; d[0] = (uint)fmt; d[1] = 4 /*D3D11_UAV_DIMENSION_TEXTURE2D*/; d[2] = 0; d[3] = 0; d[4] = 0;
        IntPtr uav;
        int hr = ((delegate* unmanaged<IntPtr, IntPtr, uint*, IntPtr*, int>)Com.Fn(_dev11, 8 /*CreateUnorderedAccessView*/))(_dev11, tex, d, &uav);
        if (hr < 0) { Native.Log($"bridge: CreateUnorderedAccessView fmt {fmt} hr=0x{hr:x8}"); return IntPtr.Zero; }
        return uav;
    }

    private static IntPtr CreateSrvArray(IntPtr tex, int fmt)
    {
        // TEXTURE2DARRAY view (slice 0) - valid for HDRP's Tex2DArray RTHandles and for plain 2D textures alike
        var d = stackalloc uint[6]; d[0] = (uint)fmt; d[1] = 5 /*D3D11_SRV_DIMENSION_TEXTURE2DARRAY*/; d[2] = 0; d[3] = 1; d[4] = 0; d[5] = 1;
        IntPtr srv;
        int hr = ((delegate* unmanaged<IntPtr, IntPtr, uint*, IntPtr*, int>)Com.Fn(_dev11, 7 /*CreateShaderResourceView*/))(_dev11, tex, d, &srv);
        if (hr < 0) { Native.Log($"bridge: CreateShaderResourceView fmt {fmt} hr=0x{hr:x8}"); return IntPtr.Zero; }
        return srv;
    }

    private static bool EnsureCs()
    {
        if (_cs != IntPtr.Zero) return true;
        if (_csFailed) return false;
        _csFailed = true;   // set back on success
        try
        {
            var src = System.Text.Encoding.ASCII.GetBytes(OverlayHlsl);
            IntPtr code, err; int hr;
            fixed (byte* p = src) hr = D3DCompile(p, (nuint)src.Length, "sotf_fp_overlay", IntPtr.Zero, IntPtr.Zero, "main", "cs_5_0", 1u << 15 /*OPTIMIZATION_LEVEL3*/, 0, out code, out err);
            if (hr < 0)
            {
                string msg = err != IntPtr.Zero ? Marshal.PtrToStringAnsi(((delegate* unmanaged<IntPtr, IntPtr>)Com.Fn(err, 3))(err)) ?? "" : "";
                Native.Log($"bridge: overlay shader compile failed 0x{hr:x8}: {msg}");
                Com.SafeRelease(ref err);
                return false;
            }
            var ptr = ((delegate* unmanaged<IntPtr, IntPtr>)Com.Fn(code, 3))(code);
            var size = ((delegate* unmanaged<IntPtr, nuint>)Com.Fn(code, 4))(code);
            IntPtr cs;
            hr = ((delegate* unmanaged<IntPtr, IntPtr, nuint, IntPtr, IntPtr*, int>)Com.Fn(_dev11, 18 /*CreateComputeShader*/))(_dev11, ptr, size, IntPtr.Zero, &cs);
            Com.Release(code); Com.SafeRelease(ref err);
            if (hr < 0) { Native.Log($"bridge: CreateComputeShader hr=0x{hr:x8}"); return false; }
            _cs = cs; _csFailed = false;
            Native.Log($"bridge: first-person overlay compute shader ready ({size} bytes)");
            return true;
        }
        catch (Exception e) { Native.Log("bridge: overlay shader: " + e.Message); return false; }
    }

    /// <summary>Render thread (plugin event of the first-person camera's custom pass, after the world camera's): write the FP
    /// camera's depth + MV over the world's in this frame's shared textures wherever the FP camera drew something.</summary>
    public static void OverlayFp(FpData* f)
    {
        int s = NextSlot;
        if (!SlotValid[KDepth, s] || !SlotValid[KMv, s] || Uav11[KDepth, s] == IntPtr.Zero || Uav11[KMv, s] == IntPtr.Zero
            || f->DepthTex == IntPtr.Zero || f->MvTex == IntPtr.Zero || f->RenderW != Consts[s].RenderW || f->RenderH != Consts[s].RenderH)
        {
            if (_overlayLogged++ < 3) Native.Log($"bridge: fp overlay skipped (valid {SlotValid[KDepth, s]}/{SlotValid[KMv, s]}, uav {Uav11[KDepth, s] != IntPtr.Zero}, fp {f->RenderW}x{f->RenderH} vs world {Consts[s].RenderW}x{Consts[s].RenderH})");
            _overlaySkipped++;
            return;
        }
        if (!EnsureCs()) { _overlaySkipped++; return; }
        // SRVs keep a reference to the mod's textures, so a cached pointer can never refer to a freed texture
        if (f->DepthTex != _fpDepthTex) { Com.SafeRelease(ref _fpDepthSrv); _fpDepthSrv = CreateSrvArray(f->DepthTex, 41); _fpDepthTex = f->DepthTex; }
        if (f->MvTex != _fpMvTex) { Com.SafeRelease(ref _fpMvSrv); _fpMvSrv = CreateSrvArray(f->MvTex, 34); _fpMvTex = f->MvTex; }
        if (_fpDepthSrv == IntPtr.Zero || _fpMvSrv == IntPtr.Zero) { _overlaySkipped++; return; }
        WaitSlotFree11(s);
        var ctx = _ctx;
        // save the compute state Unity may have bound, set ours, dispatch, restore
        IntPtr oldCs = IntPtr.Zero;
        var oldSrv = stackalloc IntPtr[2]; var oldUav = stackalloc IntPtr[2];
        ((delegate* unmanaged<IntPtr, IntPtr*, IntPtr*, uint*, void>)Com.Fn(ctx, 107 /*CSGetShader*/))(ctx, &oldCs, null, null);
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Com.Fn(ctx, 105 /*CSGetShaderResources*/))(ctx, 0, 2, oldSrv);
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Com.Fn(ctx, 106 /*CSGetUnorderedAccessViews*/))(ctx, 0, 2, oldUav);
        var srv = stackalloc IntPtr[2]; srv[0] = _fpDepthSrv; srv[1] = _fpMvSrv;
        var uav = stackalloc IntPtr[2]; uav[0] = Uav11[KDepth, s]; uav[1] = Uav11[KMv, s];
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, uint, void>)Com.Fn(ctx, 69 /*CSSetShader*/))(ctx, _cs, null, 0);
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Com.Fn(ctx, 67 /*CSSetShaderResources*/))(ctx, 0, 2, srv);
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, uint*, void>)Com.Fn(ctx, 68 /*CSSetUnorderedAccessViews*/))(ctx, 0, 2, uav, null);
        ((delegate* unmanaged<IntPtr, uint, uint, uint, void>)Com.Fn(ctx, 41 /*Dispatch*/))(ctx, (uint)(f->RenderW + 7) / 8, (uint)(f->RenderH + 7) / 8, 1);
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, uint*, void>)Com.Fn(ctx, 68))(ctx, 0, 2, oldUav, null);
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Com.Fn(ctx, 67))(ctx, 0, 2, oldSrv);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, uint, void>)Com.Fn(ctx, 69))(ctx, oldCs, null, 0);
        for (int i = 0; i < 2; i++) { if (oldSrv[i] != IntPtr.Zero) Com.Release(oldSrv[i]); if (oldUav[i] != IntPtr.Zero) Com.Release(oldUav[i]); }
        if (oldCs != IntPtr.Zero) Com.Release(oldCs);
        _overlayCount++;
        if (_overlayLogged++ < 3) Native.Log($"bridge: fp overlay composited ({f->RenderW}x{f->RenderH})");
    }

#if SOTF_DEV
    // ------------------------------------------------------------------ debug dump (D3D11 staging readback of one slot) - developer builds only
    private static readonly string DumpDir = Path.GetFullPath(Path.Combine(Native.LogDir, "..", "bridge"));
    internal static readonly string DumpRequest = Path.Combine(DumpDir, "dump.request");

    private static void Dump(int s, ulong v)
    {
        try { File.Delete(DumpRequest); } catch { }
        Directory.CreateDirectory(DumpDir);
        string[] names = { "color", "hudless", "depth", "mv" };
        var meta = new List<string>();
        var c = Consts[s];
        for (int k = 0; k < Kinds; k++) if (Shared11[k, s] != IntPtr.Zero)
        {
            var d = stackalloc uint[11];
            d[0] = _w; d[1] = _h; d[2] = 1; d[3] = 1; d[4] = (uint)KindFormat[k]; d[5] = 1; d[6] = 0; d[7] = 3 /*STAGING*/; d[8] = 0; d[9] = 0x20000 /*CPU_READ*/; d[10] = 0;
            IntPtr st;
            Com.Check(((delegate* unmanaged<IntPtr, uint*, IntPtr, IntPtr*, int>)Com.Fn(_dev11, Com.D11_CreateTexture2D))(_dev11, d, IntPtr.Zero, &st), "CreateTexture2D(staging)");
            ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)Com.Fn(_ctx, Com.Ctx_CopyResource))(_ctx, st, Shared11[k, s]);
            var mapped = stackalloc byte[16];
            int hr = ((delegate* unmanaged<IntPtr, IntPtr, uint, int, uint, byte*, int>)Com.Fn(_ctx, Com.Ctx_Map))(_ctx, st, 0, 1 /*READ*/, 0, mapped);
            if (hr >= 0)
            {
                var p = *(byte**)mapped; uint pitch = *(uint*)(mapped + 8);
                var file = Path.Combine(DumpDir, $"dump_{v}_{names[k]}.raw");
                using (var fs = File.Create(file))
                    for (int y = 0; y < _h; y++) fs.Write(new ReadOnlySpan<byte>(p + (long)y * pitch, (int)_w * 4));
                ((delegate* unmanaged<IntPtr, IntPtr, uint, void>)Com.Fn(_ctx, Com.Ctx_Unmap))(_ctx, st, 0);
            }
            Com.Release(st);
            meta.Add($"\"{names[k]}\": {{\"format\": {KindFormat[k]}, \"valid\": {(SlotValid[k, s] ? "true" : "false")}}}");
        }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        File.WriteAllText(Path.Combine(DumpDir, $"dump_{v}.json"),
            "{" + $"\"frame\": {v}, \"w\": {_w}, \"h\": {_h}, \"renderW\": {c.RenderW}, \"renderH\": {c.RenderH}, " +
            string.Format(inv, "\"jitter\": [{0}, {1}], \"near\": {2}, \"far\": {3}, ", c.JitterX, c.JitterY, c.Near, c.Far) +
            "\"clipToPrevClip\": [" + string.Join(", ", Mat(c.ClipToPrevClip, inv)) + "], \"viewToClip\": [" + string.Join(", ", Mat(c.ViewToClip, inv)) + "], " +
            $"\"reset\": {c.Reset}, " + string.Join(", ", meta) + "}");
        Native.Log($"bridge: dumped slot {s} frame {v} to {DumpDir}");
    }

    private static string[] Mat(float* m, System.Globalization.CultureInfo inv)
    {
        var r = new string[16];
        for (int i = 0; i < 16; i++) r[i] = m[i].ToString("R", inv);
        return r;
    }
#endif

    // ------------------------------------------------------------------ resize / pacing
    public static void BeforeUnityResize()
    {
        Com.SafeRelease(ref _unityBb); // Unity's ResizeBuffers fails while we hold its buffer
    }

    public static void AfterUnityResize(uint w, uint h)
    {
        if (w == 0 || h == 0) return;
        if (w == _w && h == _h) return;
        // DLSS-G must be off while the swapchain is resized (DLSS-G guide 12.0) and SL must drop its references to our textures
        if (Fg.Enabled && Fg.Loaded && Fg.Mode != 0 && OurSwapChain != IntPtr.Zero)
        {
            // DLSS-G off and let its pacer process that (re-present the last frame) BEFORE the swapchain is resized
            try
            {
                Fg.SetMode(0, 0, 0, _w, _h);
                for (int i = 0; i < 3; i++) ((delegate* unmanaged<IntPtr, uint, uint, int>)Com.Fn(OurSwapChain, Com.SC_Present))(OurSwapChain, 0, 0);
                Native.Log("bridge: DLSS-G off + 3 presents before resize");
            }
            catch (Exception e) { Native.Log("fg pre-resize: " + e.Message); }
        }
        if (Fg.Enabled) { try { if (Fg.Mode != 0) Fg.SetMode(0, 0, 0, _w, _h); Fg.ClearTags(); } catch (Exception e) { Native.Log("fg resize: " + e.Message); } }
        if (UseFsr) Fsr.BeforeResize();   // generation off + context destroyed (display size changes)
        if (OurSwapChain == IntPtr.Zero) { _w = w; _h = h; DummyWindow.Resize(DummyHwnd, (int)w, (int)h); return; }
        WaitIdle();
        ReleaseSizeResources();
        _w = w; _h = h;
        UnhookDisplay();
        int hr = ((delegate* unmanaged<IntPtr, uint, uint, uint, int, uint, int>)Com.Fn(OurSwapChain, Com.SC_ResizeBuffers))(OurSwapChain, Ring, w, h, Fmt, _ourFlags);
        Native.Log($"bridge: our ResizeBuffers({w}x{h}) hr=0x{hr:x8}");
        HookDisplay();
        CreateSizeResources();
        if (UseFsr) Fsr.AfterResize(_dev12, w, h);
        DummyWindow.Resize(DummyHwnd, (int)w, (int)h);
    }

    public static IntPtr Waitable => _waitable;
    /// <summary>Size of our swapchain (= the final image on screen), packed (w &lt;&lt; 32) | h; 0 if not active.</summary>
    public static long SizePacked => Active ? ((long)_w << 32) | _h : 0;
}

/// <summary>Hidden top-level window that receives Unity's D3D11 swapchain.</summary>
internal static unsafe class DummyWindow
{
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(WNDCLASSEXW* wc);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize, style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground, lpszMenuName, lpszClassName, hIconSm;
    }

    private static bool _registered;
    private static IntPtr _className;

    public static IntPtr Create(int w, int h)
    {
        if (!_registered)
        {
            _className = Marshal.StringToHGlobalUni("SotfPerfOverhaulDummy");
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = Native.GetProcAddress(Native.GetModuleHandleW("user32.dll"), "DefWindowProcW"),
                hInstance = GetModuleHandleW(null),
                lpszClassName = _className,
            };
            if (RegisterClassExW(&wc) == 0) { Native.Log($"dummy: RegisterClassEx failed {Marshal.GetLastWin32Error()}"); }
            _registered = true;
        }
        // WS_POPUP, not visible; WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE so it never shows up or takes focus
        return CreateWindowExW(0x80 | 0x08000000, "SotfPerfOverhaulDummy", "SotfPerfOverhaul dummy", 0x80000000, 0, 0, w, h, IntPtr.Zero, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
    }

    public static void Resize(IntPtr hwnd, int w, int h) => SetWindowPos(hwnd, IntPtr.Zero, 0, 0, w, h, 0x0002 | 0x0004 | 0x0010); // NOMOVE|NOZORDER|NOACTIVATE
}
