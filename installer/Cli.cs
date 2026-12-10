using System.Text;
using SotfPerfInstaller.Core;

namespace SotfPerfInstaller;

/// <summary>
/// Silent mode for automated end-to-end tests — never shows UI, never asks:
///   SonsOfTheForestPerformanceOverhaul_Setup.exe --silent --game "&lt;dir&gt;" --action install|update|repair|uninstall|rollback051|status
///       [--generator Off|DLSSG|FSR] [--multiplier 2|3|4|auto] [--streamline-zip "&lt;local SDK zip or folder&gt;"] [--redloader-zip "&lt;Redloader.zip&gt;"]
///       [--no-download] [--accept-nvidia-license] [--log "&lt;file&gt;"]
/// --accept-nvidia-license: required before NVIDIA Streamline files are downloaded (NVIDIA RTX SDKs / Reflex / MIT licenses, see THIRD_PARTY.txt).
/// install/update/rollback051/repair: a missing RedLoader is installed (official 0.8.6 download or --redloader-zip); a DIFFERENT installed
/// RedLoader version is never replaced (refused, exit 1). --generator/--multiplier are written to the cfg (otherwise an existing cfg is kept).
/// status: JSON on stdout (and in the log): installed version, files ok/missing/corrupt, generator, RedLoader version, GPU + technologies.
/// Exit codes: 0 success, 1 refused / failed (reason in the log, "[code]"), 2 bad arguments, 3 unexpected error,
///             4 installed but the requested generator is not available (e.g. DLSSG without Streamline) - cfg set to Off.
/// </summary>
internal static class Cli
{
    private static readonly string[] Actions = { "install", "update", "repair", "uninstall", "rollback051", "status" };

    public static int Silent(string[] args, TextWriter? output = null)
    {
        output ??= new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        string? Opt(string name) { int i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase)); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        bool Has(string name) => args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        StreamWriter? logFile = null;
        try { if (Opt("--log") is { } lf) logFile = new StreamWriter(lf, true, new UTF8Encoding(false)) { AutoFlush = true }; }
        catch (Exception e) { output.WriteLine($"cannot open log file: {e.Message}"); return 2; }
        void Log(string s) { var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {s}"; output.WriteLine(line); logFile?.WriteLine(line); }
        try
        {
            var game = Opt("--game"); var action = Opt("--action")?.ToLowerInvariant();
            var gen = Opt("--generator"); var mul = Opt("--multiplier");
            if (game == null || action == null || !Actions.Contains(action) ||
                (gen != null && !ModConfig.Modes.Contains(gen, StringComparer.OrdinalIgnoreCase)) ||
                (mul != null && ModConfig.NormalizeMultiplier(mul) != mul.Trim().ToLowerInvariant().TrimStart('x')))
            {
                Log("usage: --silent --game \"<dir>\" --action install|update|repair|uninstall|rollback051|status [--generator Off|DLSSG|FSR] " +
                    "[--multiplier 2|3|4|auto] [--streamline-zip \"<zip>\"] [--redloader-zip \"<zip>\"] [--no-download] [--accept-nvidia-license] [--log \"<file>\"]");
                return 2;
            }
            Log($"Sons of the Forest Performance Overhaul setup {ModInstaller.AppVersion}: --action {action} --game \"{game}\"");
            if (action == "status")
            {
                var json = StatusReport.Json(game);
                output.WriteLine(json); logFile?.WriteLine(json);
                return 0;
            }
            using var ctx = SetupContext.Create(Opt("--package-root"));
            if (ctx.Error != null) { Log("ERROR [no-package]: " + ctx.Error); return 1; }
            var inst = ctx.Installer(Log);
            if (action == "uninstall") { inst.Uninstall(game); Log("OK"); return 0; }

            var info = ModInstaller.Detect(Path.GetFullPath(game));
            if (action == "update" && !info.Present) { Log("ERROR [not-installed]: nothing to update (use --action install)"); return 1; }
            if (action == "repair" && !info.Present) { Log("ERROR [not-installed]: nothing to repair"); return 1; }
            EnsureRedLoader(game, Opt("--redloader-zip"), !Has("--no-download"), Log);
            var (dlss, _) = Gpu.Evaluate(Gpu.Adapters(), Gpu.Hags());
            var o = new InstallOptions
            {
                GameDir = game, Variant = action == "rollback051" ? Variant.Rollback051 : Variant.Current,
                StreamlineSource = Opt("--streamline-zip"), StreamlineDownload = !Has("--no-download"), WantStreamline = dlss.Available,
                NvidiaLicenseAccepted = Has("--accept-nvidia-license"),
                FrameGeneration = gen ?? ModConfig.ReadFrameGeneration(game) ?? "Off", FrameMultiplier = mul ?? ModConfig.ReadFrameMultiplier(game) ?? "2",
                ApplySettings = gen != null || mul != null,
            };
            var r = action == "repair" ? inst.Repair(o) : inst.Install(o);
            if (gen != null && !ModConfig.Normalize(gen).Equals(r.FrameGeneration, StringComparison.OrdinalIgnoreCase))
            {
                Log($"WARNING [generator-unavailable]: requested {gen}, set {r.FrameGeneration}. {r.DlssReason?.En}");
                return 4;
            }
            Log($"OK: {r.Version}, frame_generation = {r.FrameGeneration}, NVIDIA DLSS {(r.DlssAvailable ? "available" : "unavailable" + (r.DlssReason != null ? ": " + r.DlssReason.En : ""))}");
            return 0;
        }
        catch (InstallerException e) { Log($"ERROR [{e.Code ?? "failed"}]: {e.Message}"); return 1; }
        catch (Exception e) { Log("UNEXPECTED ERROR: " + e); return 3; }
        finally { logFile?.Dispose(); }
    }

    /// <summary>Missing RedLoader -> install 0.8.6 (local zip or official download); a different version -> refused (never replaced silently).</summary>
    private static void EnsureRedLoader(string game, string? zip, bool download, Action<string> log)
    {
        var c = GameLocator.Check(Path.GetFullPath(game));
        if (!c.IsSotf || c.RedLoader != RedLoaderState.Missing) return;   // not SotF / other version: the install preflight refuses with the reason
        string? temp = null;
        try
        {
            if (zip == null)
            {
                if (!download) throw new InstallerException("RedLoader not installed and downloads are disabled (--no-download); pass --redloader-zip", "redloader-missing");
                temp = Path.Combine(Path.GetTempPath(), "SotfPerfSetup-rl-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temp);
                zip = Downloads.DownloadRedLoader(temp, log);
            }
            RedLoaderSetup.Install(game, zip, allowReplace: false, log);
        }
        finally { if (temp != null) try { Directory.Delete(temp, true); } catch { } }
    }
}
