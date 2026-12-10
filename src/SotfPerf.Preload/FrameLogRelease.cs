#if !SOTF_DEV
using System.Diagnostics;

namespace SotfPerf.Preload;

/// <summary>Release builds: the frame-statistics capture is a developer tool and is not compiled in. Calls to these methods are
/// removed by the compiler ([Conditional]) - no request files are watched, nothing is sampled.</summary>
internal static class FrameLog
{
    [Conditional("SOTF_DEV")] public static void OnDisplayPresent() { }
    [Conditional("SOTF_DEV")] public static void OnEngineFrame() { }
    [Conditional("SOTF_DEV")] public static void SampleFsr(IntPtr sc) { }
    [Conditional("SOTF_DEV")] public static void StopFlipPolling() { }
    [Conditional("SOTF_DEV")] internal static void FinishOnExit() { }
}
#endif
