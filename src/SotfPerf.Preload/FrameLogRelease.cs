#if !SOTF_DEV
using System.Diagnostics;

namespace SotfPerf.Preload;

/// <summary>Release builds: the frame-statistics capture is a developer tool and is not compiled in ([Conditional] calls vanish).</summary>
internal static class FrameLog
{
    [Conditional("SOTF_DEV")] public static void OnDisplayPresent() { }
    [Conditional("SOTF_DEV")] public static void OnEngineFrame() { }
    [Conditional("SOTF_DEV")] public static void StopFlipPolling() { }
}
#endif
