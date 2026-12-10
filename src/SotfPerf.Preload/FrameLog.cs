#if SOTF_DEV
// Developer measurement tool (frame statistics capture / request files): compiled ONLY into developer builds (-p:SotfDev=1).
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace SotfPerf.Preload;

/// <summary>
/// Built-in frame timing capture (no ETW / no admin rights needed):
///  - "engine" events  = Unity presents into the bridge (one per rendered game frame),
///  - "display" events = Present calls on the REAL DXGI swapchain owned by Streamline (every frame actually sent to the screen,
///    real + generated). These are CPU submit times (MsBetweenPresents-type numbers): with DLSS-G the generated and the real
///    frame are submitted back to back and paced later by the driver, so they say nothing about smoothness on screen;
///  - "flip" records (since 0.5.1) = IDXGISwapChainMedia::GetFrameStatisticsMedia of that real swapchain, polled every ~0.25 ms
///    on a background thread while a capture runs: which present was on screen since which QPC time (scan-out side, comparable
///    to PresentMon's display-change timing) + presentation mode (composed by DWM / independent flip / overlay).
/// Start: create runtime\bench\request.json  {"seconds": 20, "label": "name"}  -> runtime\bench\&lt;label&gt;_*.csv/_flips.csv/.json
/// Results are written on a worker thread (no file I/O on the render thread).
/// </summary>
internal static unsafe class FrameLog
{
    private const int Max = 1 << 18;   // 8+ min at ~340 presents/s with DLSS-G
    // allocated at the first capture only (~10 MB with the flip buffers; normal sessions never capture)
    private static long[] Engine, Display;
    private static byte[] EngineFg;
    private static int _ne, _nd;
    private static volatile bool _capturing;
    private static long _endTicks;
    private static string _label = "";
    public static readonly string Dir = Path.GetFullPath(Path.Combine(Native.LogDir, "..", "bench"));
    internal static readonly string Request = Path.Combine(Dir, "request.json");

    // ---- display side: frame statistics of the real swapchain
    private const int MaxFlips = 1 << 18;
    private static long[] FlipPoll, FlipQpc;
    private static uint[] FlipPc, FlipPrc, FlipSrc;
    private static byte[] FlipMode;
    private static int _nf;
    private static long _flipPolls, _flipErrors;
    private static int _flipLastHr;
    private static string _flipNote = "";
    private static Thread _flipThread;
    private static volatile bool _flipRun;
    private static IntPtr _media;
    private static readonly object FlipLock = new();
    private static readonly Guid IID_IDXGISwapChainMedia = new("dd95b90b-f05f-4f6a-bd65-25bfb264bd84");

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWaitableTimerExW(IntPtr attr, string name, uint flags, uint access);
    [DllImport("kernel32")] private static extern bool SetWaitableTimer(IntPtr h, long* due, int period, IntPtr fn, IntPtr arg, bool resume);
    [DllImport("kernel32")] private static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
    private static bool _plainStats;   // fallback: IDXGISwapChain::GetFrameStatistics (no presentation mode)

    public static void OnDisplayPresent()
    {
        if (!_capturing) return;
        int i = Interlocked.Increment(ref _nd) - 1;
        if (i < Max) Display[i] = Stopwatch.GetTimestamp();
    }

    /// <summary>Render thread, once per engine frame (inside Unity's Present).</summary>
    public static void OnEngineFrame()
    {
        if (_capturing)
        {
            var t = Stopwatch.GetTimestamp();
            int i = _ne++;
            if (i < Max) { Engine[i] = t; EngineFg[i] = (byte)(Fg.Enabled && Fg.Mode == 1 ? 1 : 0); }
            if (t >= _endTicks) Finish();
            return;
        }
        var req = RequestWatcher.TakeBench();   // read by the watcher thread (no file I/O here)
        if (req == null) return;
        int seconds = req.Value.seconds;
        _label = req.Value.label;
        if (Engine == null)
        {
            Engine = new long[Max]; Display = new long[Max]; EngineFg = new byte[Max];
            FlipPoll = new long[MaxFlips]; FlipQpc = new long[MaxFlips]; FlipPc = new uint[MaxFlips]; FlipPrc = new uint[MaxFlips]; FlipSrc = new uint[MaxFlips]; FlipMode = new byte[MaxFlips];
        }
        _ne = 0; _nd = 0;
        _endTicks = Stopwatch.GetTimestamp() + seconds * Stopwatch.Frequency;
        StartFlipPolling();
        _capturing = true;
        var fgw = GetForegroundWindow();
        Native.Log($"framelog: capture '{_label}' started for {seconds} s (flip statistics: {_flipNote}); foreground window 0x{fgw.ToInt64():x}, game window 0x{Bridge.RealHwnd.ToInt64():x}{(fgw == Bridge.RealHwnd ? " (game in focus)" : " (game NOT in focus: DLSS-G does not interpolate)")}");
    }

    // ------------------------------------------------------------------ flip statistics polling (capture only)
    private static void StartFlipPolling()
    {
        lock (FlipLock)
        {
            _nf = 0; _flipPolls = 0; _flipErrors = 0; _flipLastHr = 0;
            var sc = Bridge.DisplayNative;
            if (sc == IntPtr.Zero) { _flipNote = "no display swapchain"; return; }
            if (Bridge.UseFsr) { _fsrLastPc = uint.MaxValue; _fsrLastQ = -1; _flipNote = "FSR: AMD swapchain sampled on the render thread right after each Present (GetFrameStatistics, once per engine frame; no poller thread on AMD's object)"; return; }
            _plainStats = false;
            if (Com.QI(sc, IID_IDXGISwapChainMedia, out var media) != 0 || media == IntPtr.Zero)
            {
                // fallback: plain frame statistics of the same swapchain (own reference)
                ((delegate* unmanaged<IntPtr, uint>)Com.Fn(sc, 1))(sc);   // AddRef
                media = sc; _plainStats = true;
            }
            _media = media;
            _flipRun = true;
            _flipThread = new Thread(FlipLoop) { IsBackground = true, Name = "SotfPerf flip stats", Priority = ThreadPriority.AboveNormal };
            _flipThread.Start();
            _flipNote = _plainStats ? "polling IDXGISwapChain::GetFrameStatistics (IDXGISwapChainMedia not available)" : "polling IDXGISwapChainMedia::GetFrameStatisticsMedia";
        }
    }

    private static uint _fsrLastPc = uint.MaxValue;
    private static long _fsrLastQ = -1;

    /// <summary>FSR mode: AMD's swapchain is sampled on the render thread (the thread that presents), once per engine frame right after
    /// our Present, instead of a 4 kHz poller thread. Coarser (2 displayed frames per sample), mode 253 in *_flips.csv.</summary>
    public static void SampleFsr(IntPtr sc)
    {
        if (!_capturing || sc == IntPtr.Zero || FlipPoll == null) return;
        var st = stackalloc byte[40];
        new Span<byte>(st, 40).Clear();
        int hr = ((delegate* unmanaged<IntPtr, byte*, int>)Com.Fn(sc, 16))(sc, st);   // IDXGISwapChain::GetFrameStatistics
        _flipPolls++;
        if (hr != 0) { _flipErrors++; _flipLastHr = hr; return; }
        uint pc = *(uint*)st; long q = *(long*)(st + 16);
        if ((pc == _fsrLastPc && q == _fsrLastQ) || _nf >= MaxFlips) return;
        int i = _nf;
        FlipPoll[i] = Stopwatch.GetTimestamp(); FlipPc[i] = pc; FlipPrc[i] = *(uint*)(st + 4); FlipSrc[i] = *(uint*)(st + 8);
        FlipQpc[i] = q; FlipMode[i] = 253;
        _nf = i + 1;
        _fsrLastPc = pc; _fsrLastQ = q;
    }

    /// <summary>Stops the poller and drops its swapchain reference (also called by the bridge before a swapchain is released).</summary>
    public static void StopFlipPolling()
    {
        lock (FlipLock)
        {
            if (_flipThread == null) return;
            _flipRun = false;
            _flipThread.Join(500);
            _flipThread = null;
            Com.SafeRelease(ref _media);
            if (_capturing) _flipNote += " (stopped early: swapchain re-created)";
        }
    }

    private static void FlipLoop()
    {
        var media = _media;
        var timer = CreateWaitableTimerExW(IntPtr.Zero, null, 0x2 /*CREATE_WAITABLE_TIMER_HIGH_RESOLUTION*/, 0x1F0003);
        var st = stackalloc byte[40];   // DXGI_FRAME_STATISTICS_MEDIA
        uint lastPc = uint.MaxValue; long lastQ = -1;
        bool plain = _plainStats;
        var fn = (delegate* unmanaged<IntPtr, byte*, int>)Com.Fn(media, plain ? 16 : 3);   // GetFrameStatistics / GetFrameStatisticsMedia
        while (_flipRun)
        {
            new Span<byte>(st, 40).Clear();
            int hr = fn(media, st);
            _flipPolls++;
            if (hr == 0)
            {
                uint pc = *(uint*)st; long q = *(long*)(st + 16);
                if ((pc != lastPc || q != lastQ) && _nf < MaxFlips)
                {
                    int i = _nf;
                    FlipPoll[i] = Stopwatch.GetTimestamp(); FlipPc[i] = pc; FlipPrc[i] = *(uint*)(st + 4); FlipSrc[i] = *(uint*)(st + 8);
                    FlipQpc[i] = q; FlipMode[i] = plain ? (byte)255 : (byte)*(int*)(st + 32);
                    _nf = i + 1;
                    lastPc = pc; lastQ = q;
                }
            }
            else { _flipErrors++; _flipLastHr = hr; }
            if (timer != IntPtr.Zero) { long due = -2500; SetWaitableTimer(timer, &due, 0, IntPtr.Zero, IntPtr.Zero, false); WaitForSingleObject(timer, 5); }
            else Thread.Sleep(1);
        }
        if (timer != IntPtr.Zero) CloseHandle(timer);
    }

    // ------------------------------------------------------------------ finish: snapshot on the render thread, write on a worker
    /// <summary>The game quits during a capture: write what was recorded so far, synchronously (before SL shuts down).</summary>
    internal static void FinishOnExit()
    {
        if (!_capturing) return;
        _flipNote += " (cut short: game exit)";
        Finish(true);
    }

    private static void Finish(bool exiting = false)
    {
        _capturing = false;
        try
        {
            StopFlipPolling();
            int ne = Math.Min(_ne, Max), nd = Math.Min(_nd, Max), nf = _nf;
            var eng = Engine.AsSpan(0, ne).ToArray(); var engFg = EngineFg.AsSpan(0, ne).ToArray(); var disp = Display.AsSpan(0, nd).ToArray();
            var fPoll = FlipPoll.AsSpan(0, nf).ToArray(); var fQ = FlipQpc.AsSpan(0, nf).ToArray(); var fPc = FlipPc.AsSpan(0, nf).ToArray();
            var fPrc = FlipPrc.AsSpan(0, nf).ToArray(); var fSrc = FlipSrc.AsSpan(0, nf).ToArray(); var fMode = FlipMode.AsSpan(0, nf).ToArray();
            var dlssg = new Dictionary<string, object>
            {
                ["enabled"] = Fg.Enabled, ["mode"] = Fg.Mode, ["status"] = Fg.Status, ["numFramesActuallyPresented"] = Fg.NumFramesActuallyPresented,
                ["broken"] = Fg.Broken, ["lastError"] = Fg.LastError, ["reflexOffTestSwitch"] = Fg.ReflexOff, ["appliedMultiplier"] = Fg.Mode == 1 ? Fg.AppliedGenerated + 1 : 0, ["maxFramesToGenerate"] = Fg.MaxFramesToGenerate, ["fsr"] = Fsr.StatusText,
            };
            var reflex = Fg.ReflexLatencySummary();
            string label = _label, note = _flipNote; long polls = _flipPolls, errs = _flipErrors; int lastHr = _flipLastHr;
            if (exiting) Write(label, eng, engFg, disp, fPoll, fQ, fPc, fPrc, fSrc, fMode, dlssg, reflex, note, polls, errs, lastHr);
            else ThreadPool.QueueUserWorkItem(_ => Write(label, eng, engFg, disp, fPoll, fQ, fPc, fPrc, fSrc, fMode, dlssg, reflex, note, polls, errs, lastHr));
        }
        catch (Exception e) { Native.Log("framelog: finish failed " + e.Message); }
    }

    private static void Write(string label, long[] eng, byte[] engFg, long[] disp, long[] fPoll, long[] fQ, uint[] fPc, uint[] fPrc, uint[] fSrc, byte[] fMode,
                              Dictionary<string, object> dlssg, Dictionary<string, object> reflex, string flipNote, long polls, long errs, int lastHr)
    {
        try
        {
            int ne = eng.Length, nd = disp.Length, nf = fPoll.Length;
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var csv = new StringBuilder("kind,t_ms,fg_on\n");
            double f = 1000.0 / Stopwatch.Frequency;
            long t0 = ne > 0 ? eng[0] : 0;
            var ci = CultureInfo.InvariantCulture;
            for (int i = 0; i < ne; i++) csv.Append("engine,").Append(((eng[i] - t0) * f).ToString("F3", ci)).Append(',').Append(engFg[i]).Append('\n');
            for (int i = 0; i < nd; i++) csv.Append("display,").Append(((disp[i] - t0) * f).ToString("F3", ci)).Append(",\n");
            File.WriteAllText(Path.Combine(Dir, $"{label}_{stamp}.csv"), csv.ToString());
            // flips: poll time, present count shown since sync_qpc (scan-out side), mode 0=composed 1=overlay 2=none(independent flip) 3=failure
            var fc = new StringBuilder("poll_ms,present_count,present_refresh_count,sync_refresh_count,sync_qpc_ms,mode\n");
            for (int i = 0; i < nf; i++)
                fc.Append(((fPoll[i] - t0) * f).ToString("F3", ci)).Append(',').Append(fPc[i]).Append(',').Append(fPrc[i]).Append(',').Append(fSrc[i]).Append(',')
                  .Append(fQ[i] == 0 ? "" : ((fQ[i] - t0) * f).ToString("F3", ci)).Append(',').Append(fMode[i]).Append('\n');
            if (nf > 0) File.WriteAllText(Path.Combine(Dir, $"{label}_{stamp}_flips.csv"), fc.ToString());
            var modes = fMode.GroupBy(m => m).ToDictionary(g => g.Key switch { 0 => "composed", 1 => "overlay", 2 => "none(independent flip)", 3 => "composition failure", _ => g.Key.ToString() }, g => g.Count());
            var summary = new Dictionary<string, object>
            {
                ["label"] = label,
                ["time"] = DateTime.Now.ToString("O"),
                ["engine"] = Stats(eng, ne),
                ["display"] = Stats(disp, nd),
                ["displayPerEngineFrame"] = ne > 1 ? Math.Round((double)nd / ne, 3) : 0,
                ["fgOnFraction"] = ne > 0 ? Math.Round(engFg.Count(b => b == 1) / (double)ne, 3) : 0,
                ["flipStatistics"] = new Dictionary<string, object>
                {
                    ["note"] = flipNote, ["polls"] = polls, ["errors"] = errs, ["lastErrorHr"] = $"0x{lastHr:x8}", ["records"] = nf, ["presentationModes"] = modes,
                },
                ["dlssg"] = dlssg,
                ["reflex"] = reflex,
                ["note"] = "engine = Unity frames into the bridge; display = Present calls on the real (SL-owned) swapchain (CPU submit times); flips = frame statistics of that swapchain (see *_flips.csv). Times in ms.",
            };
            File.WriteAllText(Path.Combine(Dir, $"{label}_{stamp}.json"), JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
            Native.Log($"framelog: capture '{label}' written: engine {ne} frames, display {nd} presents, flip records {nf} ({polls} polls, {errs} errors)");
        }
        catch (Exception e) { Native.Log("framelog: write failed " + e.Message); }
    }

    private static Dictionary<string, object> Stats(long[] t, int n)
    {
        if (n < 3) return new Dictionary<string, object> { ["count"] = n };
        double f = 1000.0 / Stopwatch.Frequency;
        var dts = new double[n - 1];
        for (int i = 1; i < n; i++) dts[i - 1] = (t[i] - t[i - 1]) * f;
        double dur = (t[n - 1] - t[0]) * f;
        var sorted = dts.OrderBy(x => x).ToArray();
        double P(double p) => sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];
        double LowFps(double frac) { int k = Math.Max(1, (int)(sorted.Length * frac)); return 1000.0 / sorted.Skip(sorted.Length - k).Average(); }
        double avg = dts.Average();
        return new Dictionary<string, object>
        {
            ["count"] = n, ["durationMs"] = Math.Round(dur, 1), ["avgFps"] = Math.Round((n - 1) * 1000.0 / dur, 1),
            ["onePercentLowFps"] = Math.Round(LowFps(0.01), 1), ["pointOnePercentLowFps"] = Math.Round(LowFps(0.001), 1),
            ["frametimeAvgMs"] = Math.Round(avg, 3), ["p50Ms"] = Math.Round(P(0.5), 3), ["p90Ms"] = Math.Round(P(0.9), 3),
            ["p99Ms"] = Math.Round(P(0.99), 3), ["maxMs"] = Math.Round(sorted[^1], 3),
            ["stdevMs"] = Math.Round(Math.Sqrt(dts.Select(x => (x - avg) * (x - avg)).Average()), 3),
        };
    }
}

#endif
