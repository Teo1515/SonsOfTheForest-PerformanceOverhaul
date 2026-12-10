#if SOTF_DEV
// Developer measurement tool (frame statistics capture / request files): compiled ONLY into developer builds (-p:SotfDev=1).
using System.Text.Json;

namespace SotfPerf.Preload;

/// <summary>
/// Developer request files (FrameLog capture, buffer dump) are checked by this background thread twice per second; the render
/// thread only reads the flags (0.5.1: no file-system calls on frame-critical threads; on the developer PC the files are on a
/// hard disk). Started with the bridge; idle cost: two File.Exists calls per 0.5 s on a background thread.
/// </summary>
internal static class RequestWatcher
{
    public static volatile bool DumpRequested;
    private static (int seconds, string label)? _bench;
    private static readonly object Lock = new();
    private static Thread _thread;

    public static void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Loop) { IsBackground = true, Name = "SotfPerf request watcher", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public static (int seconds, string label)? TakeBench()
    {
        if (_bench == null) return null;
        lock (Lock) { var b = _bench; _bench = null; return b; }
    }

    private static void Loop()
    {
        while (true)
        {
            try
            {
                if (!DumpRequested && File.Exists(Bridge.DumpRequest)) DumpRequested = true;
                if (_bench == null && File.Exists(FrameLog.Request))
                {
                    int seconds = 20; string label = "capture";
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(FrameLog.Request));
                        if (doc.RootElement.TryGetProperty("seconds", out var s)) seconds = Math.Clamp(s.GetInt32(), 2, 600);
                        label = doc.RootElement.TryGetProperty("label", out var l) ? (l.GetString() ?? "capture") : "capture";
                    }
                    catch { }
                    try { File.Move(FrameLog.Request, Path.Combine(FrameLog.Dir, $"request.taken_{DateTime.Now:yyyyMMdd_HHmmss}.json"), true); } catch { }
                    lock (Lock) _bench = (seconds, label);
                }
            }
            catch { }
            Thread.Sleep(500);
        }
    }
}

#endif
