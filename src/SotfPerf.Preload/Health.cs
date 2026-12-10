namespace SotfPerf.Preload;

/// <summary>
/// Crash sentinel = automatic safe rollback of a faulty prototype (files next to the patcher DLL):
///  - <c>SotfPerfOverhaul.running</c> exists only while a session with our hooks runs; a clean quit removes it.
///  - A leftover marker at start = the previous session ended uncleanly (crash, hang, forced kill):
///      marker "started" (died before 600 good frames) -> early failure; marker "healthy" (died later) -> late failure.
///  - 2 early failures in a row, or 3 late failures in a row -> AUTO-DISABLED: no hooks at all (original pipeline) until the
///    user selects FRAME GENERATION again in the game menu (<see cref="Reset"/>) or deletes <c>SotfPerfOverhaul.autodisabled</c>.
///  - <c>SotfPerfOverhaul.health</c> = "early late" counters (plain text).
/// </summary>
internal static class Health
{
    public static string HealthFile, Marker, AutoFile;
    public static int Early, Late;
    public static bool AutoDisabled;
    public static string Reason = "";
    private static bool _healthyReported;

    public static void Init(string dir)
    {
        HealthFile = Path.Combine(dir, "SotfPerfOverhaul.health");
        Marker = Path.Combine(dir, "SotfPerfOverhaul.running");
        AutoFile = Path.Combine(dir, "SotfPerfOverhaul.autodisabled");
    }

    /// <summary>Returns false if the bridge must NOT be installed this session (auto-disabled).</summary>
    public static bool OnStart(string mode)
    {
        Read();
        if (File.Exists(AutoFile))
        {
            AutoDisabled = true;
            try { Reason = File.ReadAllLines(AutoFile).FirstOrDefault() ?? "auto-disabled"; } catch { Reason = "auto-disabled"; }
            return false;
        }
        if (File.Exists(Marker))
        {
            string m = "";
            try { m = File.ReadAllText(Marker); } catch { }
            if (m.StartsWith("healthy")) Late++; else Early++;
            Native.Log($"health: previous session did not end cleanly (marker '{m.Trim()}') -> early={Early} late={Late}");
        }
        Write();
        if (Early >= 2 || Late >= 3)
        {
            AutoDisabled = true;
            Reason = Early >= 2
                ? $"AUTO-DISABLED: {Early} sessions in a row failed during start-up (requested '{mode}')"
                : $"AUTO-DISABLED: {Late} sessions in a row did not end cleanly (requested '{mode}')";
            try { File.WriteAllText(AutoFile, Reason + Environment.NewLine + DateTime.Now.ToString("O") + Environment.NewLine); } catch { }
            try { File.Delete(Marker); } catch { }
            return false;
        }
        try { File.WriteAllText(Marker, "started " + DateTime.Now.ToString("O")); } catch { }
        return true;
    }

    /// <summary>600 clean frames: start-up works; a later crash counts as a late failure.</summary>
    public static void OnHealthy()
    {
        if (Marker == null || _healthyReported) return;
        _healthyReported = true;
        Early = 0;
        Write();
        try { File.WriteAllText(Marker, "healthy " + DateTime.Now.ToString("O")); } catch { }
        Native.Log("health: 600 clean frames (start-up failure counter reset)");
    }

    public static void OnCleanQuit()
    {
        if (Marker == null) return;
        Early = 0; Late = 0;
        Write();
        try { File.Delete(Marker); } catch { }
        Native.Log("health: clean quit, session marker removed, counters reset");
    }

    /// <summary>User explicitly selected FRAME GENERATION again: clear the auto-disable state (takes effect at next start).</summary>
    public static void Reset()
    {
        if (HealthFile == null) return;
        Early = 0; Late = 0;
        Write();
        try { File.Delete(AutoFile); } catch { }
        Native.Log("health: reset by the user (menu)");
    }

    private static void Read()
    {
        Early = 0; Late = 0;
        try
        {
            if (!File.Exists(HealthFile)) return;
            var parts = File.ReadAllText(HealthFile).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0) int.TryParse(parts[0], out Early);
            if (parts.Length > 1) int.TryParse(parts[1], out Late);
        }
        catch { }
    }

    private static void Write()
    {
        try { File.WriteAllText(HealthFile, $"{Early} {Late}"); } catch { }
    }
}
