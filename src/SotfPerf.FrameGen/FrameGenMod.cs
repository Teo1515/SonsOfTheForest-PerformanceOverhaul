using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using RedLoader;
using SonsSdk;
using SonsSdk.Attributes;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SotfPerf.FrameGen;

/// <summary>Same layout as SotfPerf.Preload.FpData.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct FpData
{
    public IntPtr DepthTex, MvTex;
    public int RenderW, RenderH;
}

/// <summary>Same layout as SotfPerf.Preload.FrameConstants (native side of the bridge).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct FrameConstants
{
    public fixed float ViewToClip[16];      // SL convention (row-major, row-vector) == Unity column-major memory of the column-vector matrix
    public fixed float ClipToView[16];
    public fixed float ClipToPrevClip[16];
    public fixed float PrevClipToClip[16];
    public fixed float CameraPos[3], CameraUp[3], CameraRight[3], CameraFwd[3];
    public float JitterX, JitterY;
    public float Near, Far, VFov, Aspect;
    public int RenderW, RenderH, SourceW, SourceH;
    public int Reset, CameraFrame;
    public IntPtr DepthTex, MvTex;
    public IntPtr HudlessTex;
    public IntPtr Token;                    // sl::FrameToken* of this frame
    public int HudlessW, HudlessH;          // size of HudlessTex
}

/// <summary>
/// Managed side of frame generation (Stage 3): feeds the D3D11->D3D12 bridge (RedLoader patcher SotfPerfOverhaul.Preload) with
/// the exact HDRP inputs: depth + motion vectors (custom pass, BeforePostProcess), HUD-less colour (camera target blitted at
/// endCameraRendering, i.e. before Screen-Space-Overlay uGUI) and camera constants. Does nothing if the bridge is not active.
/// </summary>
public class FrameGenMod : SonsMod, IOnUpdateReceiver
{
    internal const string Tag = "[SotfPerf.FG]";
    internal static IntPtr ConstantsFn;
    internal static int EvtConstants;
    private static Func<bool> _bridgeActive, _fgEnabled;
    private static Func<long> _swapchainSize;
    private static Func<uint, IntPtr> _beginFrame;
    private static Action<uint, IntPtr> _marker;
    private static Action _shutdown;
    internal static IntPtr CurrentToken;
    private static uint _frameIndex;
    private static Func<string> _bridgeStatus;
    private static CustomPassVolume _volume, _volumeFp;
    internal static Camera MainCam;        // last camera rendering to the screen (HUD-less = its output before uGUI)
    internal static Camera WorldCam;       // first camera rendering to the screen (world: depth, MV, camera constants)
    internal static Camera OverlayCam;     // first-person camera drawn over the world (arms / held items), if any
    private GameObject _hostFp;
    /// <summary>Where the WORLD depth/MV are copied (BeforePostProcess: complete opaque depth + motion vectors of the frame).
    /// Checked in the world 2026-12-09: depth is filled everywhere, the game's own passes do not clear the camera depth.</summary>
    internal static CustomPassInjectionPoint WorldInjection = CustomPassInjectionPoint.BeforePostProcess;
    internal static CustomPassVolume WorldVolume => _volume;
    private GameObject _host;
    private float _nextLog, _nextCamCheck;
    private static CommandBuffer _hudlessCmd;
    internal static RenderTexture HudlessRT;
    private static int _hudlessBlits;
    // Replaced HUD-less RTs are destroyed only several frames later: their native pointer may still be on its way to the
    // render thread (captured by this frame's custom pass) - releasing it at once = use-after-free in the bridge's copy.
    private static readonly List<(RenderTexture rt, int frame)> Retired = new();
    internal static bool InWorld;

    protected override void OnInitializeMod()
    {
        try
        {
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "SotfPerfOverhaul.Preload");
            var api = asm?.GetType("SotfPerf.Preload.Api");
            if (api == null) { RLog.Msg($"{Tag} bridge patcher not loaded - frame generation inactive"); return; }
            ConstantsFn = (IntPtr)api.GetProperty("ConstantsEventFunc")!.GetValue(null)!;
            EvtConstants = (int)api.GetField("EvtConstants")!.GetValue(null)!;
            _bridgeActive = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), api.GetProperty("BridgeActive")!.GetGetMethod()!);
            _bridgeStatus = (Func<string>)Delegate.CreateDelegate(typeof(Func<string>), api.GetProperty("Status")!.GetGetMethod()!);
            _fgEnabled = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), api.GetProperty("FgEnabled")!.GetGetMethod()!);
            _swapchainSize = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), api.GetProperty("SwapchainSize")!.GetGetMethod()!);
            _beginFrame = (Func<uint, IntPtr>)Delegate.CreateDelegate(typeof(Func<uint, IntPtr>), api.GetMethod("BeginFrame")!);
            _marker = (Action<uint, IntPtr>)Delegate.CreateDelegate(typeof(Action<uint, IntPtr>), api.GetMethod("Marker")!);
            _shutdown = (Action)Delegate.CreateDelegate(typeof(Action), api.GetMethod("Shutdown")!);
            FrameGenMenu.StartupMode = (string)api.GetProperty("StartupMode")!.GetValue(null)!;
            FrameGenMenu.SetFgWanted = (Action<bool>)Delegate.CreateDelegate(typeof(Action<bool>), api.GetMethod("SetFgWanted")!);
            FrameGenMenu.BridgeActive = _bridgeActive;
            FrameGenMenu.FgEnabled = _fgEnabled;
            FrameGenMenu.AutoDisabled = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), api.GetProperty("AutoDisabled")!.GetGetMethod()!);
            FrameGenMenu.ResetHealth = (Action)Delegate.CreateDelegate(typeof(Action), api.GetMethod("ResetHealth")!);
            // 0.6 (optional: an older patcher simply offers fewer options)
            T Get<T>(string name) where T : Delegate
            {
                var g = api.GetProperty(name)?.GetGetMethod();
                return g == null ? null : (T)Delegate.CreateDelegate(typeof(T), g);
            }
            FrameGenMenu.Backend = Get<Func<string>>("Backend");
            FrameGenMenu.GenActive = Get<Func<bool>>("GenActive") ?? _fgEnabled;
            FrameGenMenu.DlssgMaxMultiplier = Get<Func<int>>("DlssgMaxMultiplier");
            FrameGenMenu.DlssgSupported = Get<Func<int>>("DlssgSupported");
            FrameGenMenu.FsrMaxMultiplier = Get<Func<int>>("FsrMaxMultiplier");
            FrameGenMenu.Hags = Get<Func<int>>("Hags");
            FrameGenMenu.DynamicMfg = Get<Func<bool>>("DynamicMfg");
            FrameGenMenu.StreamlineInstalled = Get<Func<bool>>("StreamlineInstalled");
            FrameGenMenu.FsrInstalled = Get<Func<bool>>("FsrInstalled") ?? (() => false);
            FrameGenMenu.GpuVendorId = Get<Func<uint>>("GpuVendorId");
            FrameGenMenu.GpuName = Get<Func<string>>("GpuName");
            var setMul = api.GetMethod("SetMultiplier");
            if (setMul != null) FrameGenMenu.SetMultiplier = (Action<int>)Delegate.CreateDelegate(typeof(Action<int>), setMul);
            FrameGenMenu.InstallHook(HarmonyInstance);
            RLog.Msg($"{Tag} startup mode: {FrameGenMenu.StartupMode}");
            var caps = api.GetProperty("CapsSummary")?.GetValue(null);
            if (caps != null) RLog.Msg($"{Tag} capabilities: {caps}");
            // Il2CppInterop resolves nested IL2CPP types without the declaring type's namespace ("CustomPass+Version, <asm>"):
            // register every nested type of CustomPass under that name so the base vtable can be mapped.
            foreach (var nt in typeof(CustomPass).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                ClassInjector.CustomTypeResolver[$"CustomPass+{nt.Name}, Unity.RenderPipelines.HighDefinition.Runtime"] = nt;
            ClassInjector.RegisterTypeInIl2Cpp<CapturePass>();
            RLog.Msg($"{Tag} bridge API found; bridge active={_bridgeActive()}");
        }
        catch (Exception e) { RLog.Error($"{Tag} init failed: {e}"); }
    }

    protected override void OnSdkInitialized()
    {
        try
        {
            if (_bridgeActive == null || !_bridgeActive()) { RLog.Msg($"{Tag} bridge inactive - nothing to do"); return; }
            _host = new GameObject("SotfPerfOverhaul.FrameGen");
            UnityEngine.Object.DontDestroyOnLoad(_host);
            _volume = _host.AddComponent<CustomPassVolume>();
            _volume.m_IsGlobal = true;
            _volume.injectionPoint = WorldInjection;
            _volume.priority = 1000f;
            var pass = new CapturePass();
            pass.name = "SotfPerf capture (depth+MV+constants)";
            pass.enabled = true;   // injected objects skip the IL2CPP base constructor: field initialisers did not run
            pass.clearFlags = ClearFlag.None;
            pass.targetColorBuffer = CustomPass.TargetBuffer.None;
            pass.targetDepthBuffer = CustomPass.TargetBuffer.None;
            _volume.customPasses.Add(pass);
            // second volume for the first-person overlay camera (same pass class; Execute decides by camera)
            _hostFp = new GameObject("SotfPerfOverhaul.FrameGen.FP");
            UnityEngine.Object.DontDestroyOnLoad(_hostFp);
            _volumeFp = _hostFp.AddComponent<CustomPassVolume>();
            _volumeFp.m_IsGlobal = true;
            _volumeFp.injectionPoint = CustomPassInjectionPoint.BeforePostProcess;
            _volumeFp.priority = 1000f;
            var passFp = new CapturePass();
            passFp.name = "SotfPerf capture (first-person overlay)";
            passFp.enabled = true;
            passFp.clearFlags = ClearFlag.None;
            passFp.targetColorBuffer = CustomPass.TargetBuffer.None;
            passFp.targetDepthBuffer = CustomPass.TargetBuffer.None;
            _volumeFp.customPasses.Add(passFp);
            CapturePass.OverlayPassPtr = passFp.Pointer;
            _volumeFp.useTargetCamera = true;
            _volumeFp.targetCamera = null;
            _volumeFp.enabled = false;
            RenderPipelineManager.add_beginContextRendering(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Il2CppSystem.Collections.Generic.List<Camera>>>(
                new Action<ScriptableRenderContext, Il2CppSystem.Collections.Generic.List<Camera>>((_, _) =>
                {
                    if (CurrentToken == IntPtr.Zero) return;
                    _marker(1 /*SimEnd*/, CurrentToken);
                    _marker(2 /*RenderSubmitStart*/, CurrentToken);
                })));
            RenderPipelineManager.add_endContextRendering(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Il2CppSystem.Collections.Generic.List<Camera>>>(
                new Action<ScriptableRenderContext, Il2CppSystem.Collections.Generic.List<Camera>>((_, _) =>
                {
                    if (CurrentToken != IntPtr.Zero) _marker(3 /*RenderSubmitEnd*/, CurrentToken);
                })));
#if SOTF_DEV
            if (DevUiTest.Enabled)
                RenderPipelineManager.add_beginCameraRendering(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>(
                    new Action<ScriptableRenderContext, Camera>((_, cam) => DevUiTest.SpinBeforeRender(cam))));
#endif
            RenderPipelineManager.add_endCameraRendering(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>(
                new Action<ScriptableRenderContext, Camera>(OnEndCameraRendering)));
            RLog.Msg($"{Tag} capture pass + HUD-less hook installed");
        }
        catch (Exception e) { RLog.Error($"{Tag} setup failed: {e}"); }
    }

    /// <summary>Game cameras rendering to the screen, in render order (depth). Menu: one camera. World: the world camera and
    /// the first-person camera ('MainCameraFP') drawn on top of it.</summary>
    private static List<Camera> ScreenCameras()
    {
        var list = new List<Camera>();
        foreach (var c in Camera.allCameras)
            if (c != null && c.isActiveAndEnabled && c.cameraType == CameraType.Game && c.targetTexture == null) list.Add(c);
        list.Sort((x, y) => x.depth.CompareTo(y.depth));
        return list;
    }

    private static void Target(CustomPassVolume v, GameObject host, Camera cam)
    {
        v.useTargetCamera = true;
        v.targetCamera = cam;
        v.enabled = cam != null;   // HDRP still runs a volume whose target camera is null: switch it off instead
        if (cam == null) return;
        var hdd = cam.GetComponent<HDAdditionalCameraData>();
        int mask = hdd != null ? hdd.volumeLayerMask.value : -1;
        for (int l = 0; l < 32; l++) if ((mask & (1 << l)) != 0) { host.layer = l; break; }
    }

    private static void OnEndCameraRendering(ScriptableRenderContext ctx, Camera cam)
    {
        long t0 = Stopwatch.GetTimestamp();
        try { OnEndCameraRenderingInner(ctx, cam); }
        finally { SecEnd(7, t0); }
    }

    private static void OnEndCameraRenderingInner(ScriptableRenderContext ctx, Camera cam)
    {
        try
        {
            if (cam == null || cam != MainCam) return;
            // HUD-less must match the FINAL image (our swapchain), not the camera: below the display resolution in borderless
            // fullscreen Unity renders e.g. 1920x1080 and scales it to the 2560x1440 backbuffer at present -> scale the same way
            int w = cam.pixelWidth, h = cam.pixelHeight;
            long sz = _swapchainSize != null ? _swapchainSize() : 0;
            if (sz != 0) { w = (int)(sz >> 32); h = (int)(sz & 0xffffffff); }
            if (HudlessRT == null || HudlessRT.width != w || HudlessRT.height != h)
            {
                if (HudlessRT != null) Retired.Add((HudlessRT, Time.frameCount));
                HudlessRT = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "SotfPerf_HudLess", hideFlags = HideFlags.HideAndDontSave };
                HudlessRT.Create();
                RLog.Msg($"{Tag} HUD-less RT {w}x{h}");
            }
            _hudlessCmd ??= new CommandBuffer { name = "SotfPerf HUD-less copy" };
            _hudlessCmd.Clear();
            _hudlessCmd.Blit(new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget), new RenderTargetIdentifier(HudlessRT));
            ctx.ExecuteCommandBuffer(_hudlessCmd);
            ctx.Submit();
            _hudlessBlits++;
        }
        catch (Exception e) { RLog.Error($"{Tag} endCameraRendering: {e.Message}"); }
    }

    protected override void OnApplicationQuit()
    {
        try { _shutdown?.Invoke(); RLog.Msg($"{Tag} clean shutdown"); } catch (Exception e) { RLog.Error($"{Tag} shutdown: {e.Message}"); }
    }

    protected override void OnGameStart() { InWorld = true; RLog.Msg($"{Tag} in world (OnGameStart)"); }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        RLog.Msg($"{Tag} scene loaded: {buildIndex} '{sceneName}'");
        if (sceneName.Contains("Title", StringComparison.OrdinalIgnoreCase)) InWorld = false;
    }

    private static void DestroyRetired()
    {
        for (int i = Retired.Count - 1; i >= 0; i--)
        {
            if (Time.frameCount - Retired[i].frame < 10) continue;   // >= 10 frames: long past any in-flight use (ring = 3)
            var rt = Retired[i].rt;
            Retired.RemoveAt(i);
            if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); }
        }
    }

    // ---- timing of this mod's own per-frame work (0.5.1): maxima per 30 s in the status line, sections > 4 ms logged at once
    internal static readonly string[] SecNames = { "retired RTs", "menu", "devui", "frame token + Reflex sleep", "camera check", "status log", "capture pass", "HUD-less copy" };
    internal static readonly double[] SecMax = new double[8];
    internal static readonly int[] SecSlow = new int[8];
    private static int _secLogs;
    private static long _secT;
    internal static void SecEnd(int i, long t0)
    {
        double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        if (ms > SecMax[i]) SecMax[i] = ms;
        if (ms > 4.0 && i != 3)   // Reflex sleep waits on purpose
        {
            SecSlow[i]++;
            if (_secLogs++ < 40) RLog.Msg($"{Tag} perf: '{SecNames[i]}' took {ms:F1} ms (frame {Time.frameCount})");
        }
    }
    private static void Sec(int i) { long now = Stopwatch.GetTimestamp(); SecEnd(i, _secT); _secT = now; }
    private static string PerfSummary()
    {
        var s = string.Join(", ", SecNames.Select((n, i) => $"{n} max {SecMax[i]:F2} ms{(SecSlow[i] > 0 ? $" ({SecSlow[i]}x >4 ms)" : "")}"));
        Array.Clear(SecMax); Array.Clear(SecSlow);
        return s;
    }

    public void OnUpdate()
    {
        _secT = Stopwatch.GetTimestamp();
        if (Retired.Count > 0) DestroyRetired();
        Sec(0);
        if (_bridgeActive != null) FrameGenMenu.Tick();   // Options > Graphics > FRAME GENERATION (also when FG is off; event-driven since 0.5.1)
        Sec(1);
#if SOTF_DEV
        if (DevUiTest.Enabled) { DevUiTest.Tick(); DevUiTest.SpinTick(); }   // developer self-test only (developer builds)
#endif
        Sec(2);
        if (_volume == null) return;
        // start of the frame on the main thread: SL frame token + Reflex sleep + simulation-start marker
        CurrentToken = _fgEnabled() ? _beginFrame(++_frameIndex) : IntPtr.Zero;
        Sec(3);
        var now = Time.realtimeSinceStartup;
        if (now >= _nextCamCheck)
        {
            _nextCamCheck = now + 1f;
            var cams = ScreenCameras();
            var last = cams.Count > 0 ? cams[cams.Count - 1] : null;
            var first = cams.Count > 0 ? cams[0] : null;
            // a separate first-person camera drawn on top (not used by Sons of the Forest: one camera 'MainCameraFP' renders world + arms)
            var overlay = cams.Count >= 2 ? last : null;
            if (last != null && (last != MainCam || first != WorldCam || overlay != OverlayCam))
            {
                MainCam = last; WorldCam = first; OverlayCam = overlay;
                Target(_volume, _host, WorldCam);
                Target(_volumeFp, _hostFp, OverlayCam);
                RLog.Msg($"{Tag} cameras: world '{WorldCam.name}' (depth {WorldCam.depth}, fov {WorldCam.fieldOfView:F0}), overlay '{(OverlayCam != null ? OverlayCam.name : "-")}', HUD-less from '{MainCam.name}' ({MainCam.pixelWidth}x{MainCam.pixelHeight}); all: {string.Join(", ", cams.Select(c => $"{c.name}@{c.depth}"))}");
            }
        }
        Sec(4);
        if (now >= _nextLog)
        {
            _nextLog = now + 30f;
            RLog.Msg($"{Tag} bridge: {_bridgeStatus?.Invoke()} | capture: {CapturePass.Stats} | hudless blits {_hudlessBlits} | mod CPU per section (30 s): {PerfSummary()}");
        }
        Sec(5);
    }
}

/// <summary>HDRP custom pass (BeforePostProcess): copies depth + motion vectors of the main game camera into persistent RTs
/// and sends this frame's camera constants to the bridge (render thread, in command-buffer order).</summary>
public class CapturePass : CustomPass
{
    public CapturePass(IntPtr ptr) : base(ptr) { }
    public CapturePass() : base(ClassInjector.DerivedConstructorPointer<CapturePass>()) => ClassInjector.DerivedConstructorBody(this);

    private static RTHandle _depthHandle, _mvHandle;
    private static IntPtr _depthPtr, _mvPtr, _hudlessPtr;
    private static int _mvRtId, _hudlessRtId, _hudlessW, _hudlessH, _srcW, _srcH;
    private static IntPtr _ring;
    private static int _ringPos, _frames, _errors, _calls, _skipped;
    private static Matrix4x4 _prevViewProj;
    private static bool _havePrev;
    private static int _diagFrames;
    private static int _oldCalls;
    internal static string Stats => $"{_calls} calls (old {_oldCalls}), {_frames} world frames, {_fpFrames} first-person frames, {_skipped} skipped, {_errors} errors, src {_srcW}x{_srcH}";
    private const int RingSize = 8;

    private static readonly Dictionary<string, int> Exec = new();
    internal static int ExecCount(string cam) => Exec.TryGetValue(cam, out var n) ? n : 0;

    public override void Execute(CustomPassContext ctx)
    {
        long t0 = Stopwatch.GetTimestamp();
        try { ExecuteInner(ctx); }
        finally { FrameGenMod.SecEnd(6, t0); }
    }

    private unsafe void ExecuteInner(CustomPassContext ctx)
    {
        _calls++;
        try { var cn = ctx.hdCamera?.camera?.name ?? "?"; Exec[cn] = ExecCount(cn) + 1; } catch { }
        try
        {
            var hd = ctx.hdCamera;
            var cam = hd?.camera;
            if (cam == null) { _skipped++; return; }
            // once per camera and frame, whichever volume calls (constants must not be set twice in a frame - DLSS-G checklist)
            if (Pointer == OverlayPassPtr)
            {
                if (cam != FrameGenMod.OverlayCam || _lastFpFrame == Time.frameCount) return;
                _lastFpFrame = Time.frameCount; Overlay(ctx); return;
            }
            if (cam != FrameGenMod.WorldCam || _lastWorldFrame == Time.frameCount) { _skipped++; return; }
            _lastWorldFrame = Time.frameCount;
            var mv = ctx.cameraMotionVectorsBuffer;
            var depth = ctx.cameraDepthBuffer;
            if (mv == null || depth == null || mv.rt == null || depth.rt == null) { _skipped++; return; }
            int sw = mv.rt.width, sh = mv.rt.height;
            _srcW = sw; _srcH = sh;
            // IMPORTANT: the bridge only ever receives native pointers of textures OWNED by this mod. HDRP may re-create its own
            // buffers at any time (same RenderTexture object, new native texture) - copying from a cached HDRP pointer crashed
            // the D3D11 driver (2026-12-08 23:24). Depth and MV are therefore blitted 1:1 into our own fixed-size RTHandles.
            if (_depthHandle == null || _depthHandle.rt == null || _depthHandle.rt.width != sw || _depthHandle.rt.height != sh || !_depthHandle.rt.IsCreated()
                || _mvHandle == null || _mvHandle.rt == null || !_mvHandle.rt.IsCreated())
            {
                if (_depthHandle != null) RTHandles.Release(_depthHandle);
                if (_mvHandle != null) RTHandles.Release(_mvHandle);
                _depthHandle = RTHandles.Alloc(sw, sh, 1, DepthBits.None, UnityEngine.Experimental.Rendering.GraphicsFormat.R32_SFloat,
                    FilterMode.Point, TextureWrapMode.Clamp, TextureXR.dimension, false, false, true, false, 1, 0f, MSAASamples.None, false, false,
                    RenderTextureMemoryless.None, VRTextureUsage.None, "SotfPerf_Depth");
                _mvHandle = RTHandles.Alloc(sw, sh, 1, DepthBits.None, UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16_SFloat,
                    FilterMode.Point, TextureWrapMode.Clamp, TextureXR.dimension, false, false, true, false, 1, 0f, MSAASamples.None, false, false,
                    RenderTextureMemoryless.None, VRTextureUsage.None, "SotfPerf_MV");
                _depthPtr = _depthHandle.rt.GetNativeTexturePtr();
                _mvPtr = _mvHandle.rt.GetNativeTexturePtr();
                RLog.Msg($"{FrameGenMod.Tag} capture RTHandles {sw}x{sh} depth R32F + MV RG16F dim={TextureXR.dimension}");
            }
            var hl = FrameGenMod.HudlessRT;
            if (hl != null && (hl.GetInstanceID() != _hudlessRtId || _hudlessPtr == IntPtr.Zero)) { _hudlessRtId = hl.GetInstanceID(); _hudlessPtr = hl.GetNativeTexturePtr(); _hudlessW = hl.width; _hudlessH = hl.height; }
            var cmd = ctx.cmd;
            // depth-stencil (Tex2DArray) -> R32F and MV -> RG16F, 1:1 into the top-left render-size region
            var region = new Rect(0, 0, hd.actualWidth, hd.actualHeight);
            HDUtils.BlitCameraTexture(cmd, depth, _depthHandle, region, 0f, false);
            HDUtils.BlitCameraTexture(cmd, mv, _mvHandle, region, 0f, false);

            if (_ring == IntPtr.Zero) _ring = Marshal.AllocHGlobal(sizeof(FrameConstants) * RingSize);
            var c = (FrameConstants*)_ring + (_ringPos++ % RingSize);
            *c = default;
            var v = hd.mainViewConstants;
            // HDRP's own matrices of this frame (camera-relative rendering; prevViewProj is already re-based to the current camera
            // position) = exactly what rendered the image and HDRP's motion vectors. Non-jittered.
            var vp = v.nonJitteredViewProjMatrix;
            var proj = vp * v.invViewMatrix;    // non-jittered GPU projection (reversed-Z, y-flip)
            // Streamline wants clip->prevClip: clipToPrevClip = clipToView * viewToViewPrev * viewToClipPrev (row-vector).
            // In Unity's column-vector math that is prevVP * inverse(VP); Unity's column-major memory is SL's row-major layout.
            var clipToPrev = (_havePrev && !hd.isFirstFrame) ? v.prevViewProjMatrix * vp.inverse : Matrix4x4.identity;
            Copy(proj, c->ViewToClip);
            Copy(proj.inverse, c->ClipToView);
            Copy(clipToPrev, c->ClipToPrevClip);
            Copy(clipToPrev.inverse, c->PrevClipToClip);
            var iv = v.invViewMatrix;           // camera axes (Unity view space looks down -Z)
            var right = ((Vector3)iv.GetColumn(0)).normalized; var up = ((Vector3)iv.GetColumn(1)).normalized; var fwd = -((Vector3)iv.GetColumn(2)).normalized;
            Set3(c->CameraPos, v.worldSpaceCameraPos); Set3(c->CameraUp, up); Set3(c->CameraRight, right); Set3(c->CameraFwd, fwd);
            if (_diagFrames++ % 3000 == 0)
            {
                // diagnostics: old method (transform read now) vs HDRP's frame matrices
                var pj = v.projMatrix; pj.m02 = 0f; pj.m12 = 0f;
                float dProj = 0f; for (int i = 0; i < 16; i++) dProj = Mathf.Max(dProj, Mathf.Abs(pj[i] - proj[i]));
                RLog.Msg($"{FrameGenMod.Tag} constants from HDRP view constants; |proj(jitter removed) - proj(HDRP non-jittered)| max {dProj:G3}; clipToPrev diag ({clipToPrev.m00:F4},{clipToPrev.m11:F4},{clipToPrev.m22:F4},{clipToPrev.m33:F4})");
            }
            c->JitterX = hd.taaJitter.x; c->JitterY = hd.taaJitter.y;
            c->Near = cam.nearClipPlane; c->Far = cam.farClipPlane; c->VFov = cam.fieldOfView * Mathf.Deg2Rad;
            c->RenderW = hd.actualWidth; c->RenderH = hd.actualHeight; c->SourceW = sw; c->SourceH = sh;
            c->Aspect = hd.actualHeight > 0 ? (float)hd.actualWidth / hd.actualHeight : 1f;
            c->Reset = (hd.isFirstFrame || hd.resetPostProcessingHistory || !_havePrev) ? 1 : 0;
            c->CameraFrame = (int)hd.cameraFrameCount;
            c->DepthTex = _depthPtr;
            c->MvTex = _mvPtr;          // our own MV copy (never HDRP's texture)
            c->HudlessTex = _hudlessPtr;
            c->HudlessW = _hudlessW; c->HudlessH = _hudlessH;
            c->Token = FrameGenMod.CurrentToken;
            cmd.IssuePluginEventAndData(FrameGenMod.ConstantsFn, FrameGenMod.EvtConstants, (IntPtr)c);
            _prevViewProj = vp; _havePrev = true;
            _frames++;
        }
        catch (Exception e)
        {
            if (_errors++ < 5) RLog.Error($"{FrameGenMod.Tag} capture pass: {e}");
        }
    }

    public override void Execute(ScriptableRenderContext renderContext, CommandBuffer cmd, HDCamera hdCamera, CullingResults cullingResult) => _oldCalls++;

    // ---- first-person overlay camera: its depth + MV (own copies) -> bridge composites them over the world's
    private static int _lastWorldFrame = -1, _lastFpFrame = -1;
    internal static IntPtr OverlayPassPtr;
    private static RTHandle _fpDepthHandle, _fpMvHandle;
    private static IntPtr _fpDepthPtr, _fpMvPtr, _fpRing;
    private static int _fpRingPos, _fpFrames;
    internal static int FpFrames => _fpFrames;

    private static unsafe void Overlay(CustomPassContext ctx)
    {
        var hd = ctx.hdCamera;
        var mv = ctx.cameraMotionVectorsBuffer;
        var depth = ctx.cameraDepthBuffer;
        if (hd == null || mv == null || depth == null || mv.rt == null || depth.rt == null) return;
        int sw = mv.rt.width, sh = mv.rt.height;
        if (_fpDepthHandle == null || _fpDepthHandle.rt == null || _fpDepthHandle.rt.width != sw || _fpDepthHandle.rt.height != sh || !_fpDepthHandle.rt.IsCreated()
            || _fpMvHandle == null || _fpMvHandle.rt == null || !_fpMvHandle.rt.IsCreated())
        {
            if (_fpDepthHandle != null) RTHandles.Release(_fpDepthHandle);
            if (_fpMvHandle != null) RTHandles.Release(_fpMvHandle);
            _fpDepthHandle = RTHandles.Alloc(sw, sh, 1, DepthBits.None, UnityEngine.Experimental.Rendering.GraphicsFormat.R32_SFloat,
                FilterMode.Point, TextureWrapMode.Clamp, TextureXR.dimension, false, false, true, false, 1, 0f, MSAASamples.None, false, false,
                RenderTextureMemoryless.None, VRTextureUsage.None, "SotfPerf_FpDepth");
            _fpMvHandle = RTHandles.Alloc(sw, sh, 1, DepthBits.None, UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16_SFloat,
                FilterMode.Point, TextureWrapMode.Clamp, TextureXR.dimension, false, false, true, false, 1, 0f, MSAASamples.None, false, false,
                RenderTextureMemoryless.None, VRTextureUsage.None, "SotfPerf_FpMV");
            _fpDepthPtr = _fpDepthHandle.rt.GetNativeTexturePtr();
            _fpMvPtr = _fpMvHandle.rt.GetNativeTexturePtr();
            RLog.Msg($"{FrameGenMod.Tag} first-person RTHandles {sw}x{sh}");
        }
        var cmd = ctx.cmd;
        var region = new Rect(0, 0, hd.actualWidth, hd.actualHeight);
        HDUtils.BlitCameraTexture(cmd, depth, _fpDepthHandle, region, 0f, false);
        HDUtils.BlitCameraTexture(cmd, mv, _fpMvHandle, region, 0f, false);
        if (_fpRing == IntPtr.Zero) _fpRing = Marshal.AllocHGlobal(sizeof(FpData) * RingSize);
        var f = (FpData*)_fpRing + (_fpRingPos++ % RingSize);
        f->DepthTex = _fpDepthPtr; f->MvTex = _fpMvPtr; f->RenderW = hd.actualWidth; f->RenderH = hd.actualHeight;
        cmd.IssuePluginEventAndData(FrameGenMod.ConstantsFn, 0x5F03 /*EvtFpOverlay*/, (IntPtr)f);
        _fpFrames++;
    }

    private static unsafe void Copy(Matrix4x4 m, float* dst)
    {
        // Unity stores column-major; for DirectX row-vector convention (v*M) the row-major storage of M^T is exactly this order.
        for (int i = 0; i < 16; i++) dst[i] = m[i];
    }

    private static unsafe void Set3(float* d, Vector3 v) { d[0] = v.x; d[1] = v.y; d[2] = v.z; }
}
