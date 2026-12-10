using System.Runtime.InteropServices;

namespace SotfPerf.Preload;

/// <summary>Per-frame camera data sent by the managed mod (layout shared with SotfPerf.FrameGen.FrameConstants).
/// Matrices are already in Streamline convention (row-major, row-vector, no jitter) = Unity's column-major memory order.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct FrameConstants
{
    public fixed float ViewToClip[16];
    public fixed float ClipToView[16];
    public fixed float ClipToPrevClip[16];
    public fixed float PrevClipToClip[16];
    public fixed float CameraPos[3], CameraUp[3], CameraRight[3], CameraFwd[3];
    public float JitterX, JitterY;            // pixels
    public float Near, Far, VFov, Aspect;     // VFov in radians
    public int RenderW, RenderH, SourceW, SourceH;   // actual render size / allocated size of the source RTs
    public int Reset, CameraFrame;
    public IntPtr DepthTex, MvTex;            // ID3D11Texture2D* of the mod's own depth R32F / MV RG16F RTHandles
    public IntPtr HudlessTex;                 // ID3D11Texture2D* of the mod's HUD-less RT (filled at endCameraRendering, before uGUI)
    public IntPtr Token;                      // sl::FrameToken* of this frame (from Api.BeginFrame on the main thread)
    public int HudlessW, HudlessH;            // size of HudlessTex (copied only if it equals the swapchain size)
}

/// <summary>First-person overlay camera inputs of this frame (its own depth R32F / MV RG16F copies, render size).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct FpData
{
    public IntPtr DepthTex, MvTex;
    public int RenderW, RenderH;
}

/// <summary>Entry points used (via reflection) by the managed mod SotfPerfOverhaul.FrameGen.</summary>
public static unsafe class Api
{
    public const int EvtConstants = 0x5F02, EvtFpOverlay = 0x5F03;
    public const uint MarkerSimEnd = 1, MarkerRenderSubmitStart = 2, MarkerRenderSubmitEnd = 3;

    /// <summary>void (int eventId, void* data) — for CommandBuffer.IssuePluginEventAndData: FrameConstants* for this frame.</summary>
    public static IntPtr ConstantsEventFunc => (IntPtr)(delegate* unmanaged<int, IntPtr, void>)&OnConstants;

    public static bool BridgeActive => Bridge.Active;
    /// <summary>Swapchain (= final image) size, (w &lt;&lt; 32) | h. The HUD-less copy must have exactly this size.</summary>
    public static long SwapchainSize => Bridge.SizePacked;
    public static bool FgEnabled => Fg.Enabled && !Fg.Broken;
    /// <summary>DLSS-G currently loaded in Streamline (false after the user switched it off at runtime).</summary>
    public static bool FgLoaded => Fg.Loaded;
    public static string Status => Bridge.Status + (Fg.Enabled ? $" | DLSS-G {(Fg.Loaded ? (Fg.Mode == 1 ? "ON" : "off") : "unloaded")} status=0x{Fg.Status:x} presented/frame={Fg.NumFramesActuallyPresented} vram={Fg.VramEstimate / 1048576}MB{(Fg.Broken ? " BROKEN: " + Fg.LastError : "")}" : "") + (Bridge.UseFsr ? " | " + Fsr.StatusText : "");
    public static string StartupMode => PreloadPatcher.ModeSummary;
    /// <summary>The crash sentinel switched frame generation off for this session (see Health.cs).</summary>
    public static bool AutoDisabled => Health.AutoDisabled;
    public static string AutoDisabledReason => Health.Reason;

    /// <summary>Main thread, start of the frame: new SL frame token + Reflex sleep + simulation-start marker.</summary>
    public static IntPtr BeginFrame(uint index) { try { return Fg.BeginFrame(index); } catch { return IntPtr.Zero; } }
    public static void Marker(uint marker, IntPtr token) { try { Fg.Marker(marker, token); } catch { } }

    /// <summary>User toggle while the game runs, applied to the backend this session started with (DLSS-G: off also unloads it;
    /// FSR: generation off, AMD's swapchain keeps presenting). Switching between DLSS-G and FSR needs a restart.</summary>
    public static void SetFgWanted(bool on) { Fg.WantOn = on; Fsr.WantOn = on; }

    // ---- 0.6: backends, multiplier and capabilities for the in-game menu
    /// <summary>off | bridge | dlssg | fsr — the backend this game session started with.</summary>
    public static string Backend => PreloadPatcher.StartupBackend;
    /// <summary>Frame generation of the running backend is usable (DLSS-G or FSR).</summary>
    public static bool GenActive => (Fg.Enabled && !Fg.Broken) || (Fsr.Enabled && !Fsr.Broken);
    /// <summary>Requested multiplier: 2, 3, 4 ... or 0 = dynamic. DLSS-G applies it live, clamped to numFramesToGenerateMax.</summary>
    public static int Multiplier => Fg.Multiplier;
    public static void SetMultiplier(int m) => Fg.Multiplier = m;
    /// <summary>Multiplier currently applied by the running backend (0 if none).</summary>
    public static int AppliedMultiplier => Fg.Enabled && Fg.Mode == 1 ? Fg.AppliedGenerated + 1 : Fsr.Enabled && Fsr.On ? Fsr.MaxMultiplier : 0;
    /// <summary>Highest DLSS-G multiplier Streamline reported for this GPU (2 on RTX 40, 4+ on RTX 50); -1 = not verified yet.</summary>
    public static int DlssgMaxMultiplier => Caps.DlssgMaxGenerated > 0 ? Caps.DlssgMaxGenerated + 1 : -1;
    /// <summary>1 supported / 0 not supported / -1 not verified (only Streamline can verify).</summary>
    public static int DlssgSupported => Caps.DlssgSupported;
    public static bool DynamicMfg => Caps.DynamicMfg == 1;
    public static bool StreamlineInstalled => Caps.SlFiles;
    public static bool FsrInstalled => Caps.FsrFiles;
    public static int FsrMaxMultiplier => Fsr.MaxMultiplier;
    /// <summary>Windows hardware-accelerated GPU scheduling: 2 on, 1 off, -1 unknown (read only; DLSS-G requires it).</summary>
    public static int Hags => Caps.Hags;
    public static uint GpuVendorId => Caps.VendorId;
    public static string GpuName => Caps.GpuName;
    public static string CapsSummary => Caps.Summary;

    /// <summary>User selected FRAME GENERATION again after an automatic fallback: allow the bridge at the next start.</summary>
    public static void ResetHealth() { try { Health.Reset(); } catch { } }

    /// <summary>Clean shutdown on application quit: DLSS-G off, release SL, stop bridging.</summary>
    public static void Shutdown()
    {
        lock (Bridge.Lock)
        {
            try { FrameLog.FinishOnExit(); } catch (Exception e) { Native.Log("shutdown: framelog " + e.Message); }
            try { Fg.Shutdown(); } catch (Exception e) { Native.Log("shutdown: " + e.Message); }
            Fsr.WantOn = false;   // FSR: generation off for the last frames; AMD's objects go away with the process
            try { Health.OnCleanQuit(); } catch { }
        }
    }

    [UnmanagedCallersOnly]
    private static void OnConstants(int id, IntPtr data)
    {
        if (data == IntPtr.Zero || !Bridge.Active) return;
        lock (Bridge.Lock)
        {
            try
            {
                if (id == EvtConstants) Bridge.SetConstants((FrameConstants*)data);
                else if (id == EvtFpOverlay) Bridge.OverlayFp((FpData*)data);
            }
            catch (Exception e) { Native.Log("render event failed: " + e.Message); }
        }
    }
}
