using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using SotfPerfInstaller.Core;
using SotfPerfInstaller.Ui;

namespace SotfPerfInstaller;

/// <summary>
/// SonsOfTheForestPerformanceOverhaul_Setup.exe --selftest &lt;NEW empty folder&gt; [--sl-zip &lt;streamline-sdk-v2.14.16.zip&gt;]
///     [--rl-zip &lt;Redloader.zip&gt;] [--dev1-dir &lt;0.6.0-dev.1 package payload&gt;] [--online]
/// Hermetic: fake Steam games (path with Cyrillic and spaces), fake RedLoader / other mods / Russian localization / AdvancedSettings /
/// LocalLow save, simulated GPUs, a local HTTP test server (Range on/off) instead of GitHub. --online adds ONE real download of the
/// official Streamline (via Range) and RedLoader assets. Never touches a real game folder. Exit 0 = all checks passed.
/// </summary>
internal static class SelfTest
{
    private static readonly StreamWriter Out = new(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
    private static StreamWriter? _file;
    private static readonly List<(string Name, int Pass, int Fail, int Skip)> Summary = new();
    private const string Unreachable = "http://127.0.0.1:9/";
    private static readonly List<GpuAdapter> Rtx4090 = Gpu.ParseSimulation("NVIDIA GeForce RTX 4090|10DE|24564");
    private static string _root = "", _localLow = "";
    private static SetupContext _ctx = null!;

    public static int Run(string[] args)
    {
        string? Opt(string n) { int i = Array.FindIndex(args, a => a.Equals(n, StringComparison.OrdinalIgnoreCase)); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var dir = Opt("--selftest");
        if (dir == null || dir.StartsWith("--")) { Out.WriteLine("usage: --selftest <new empty folder> [--sl-zip <zip>] [--rl-zip <zip>] [--dev1-dir <dir>] [--online]"); return 2; }
        _root = Path.GetFullPath(dir);
        if (Directory.Exists(_root) && Directory.EnumerateFileSystemEntries(_root).Any()) { Out.WriteLine($"refused: {_root} is not empty — the self-test only runs in a NEW empty folder"); return 2; }
        Directory.CreateDirectory(_root);
        _file = new StreamWriter(Path.Combine(_root, "selftest.log"), false, new UTF8Encoding(false)) { AutoFlush = true };
        Say($"SonsOfTheForestPerformanceOverhaul_Setup {ModInstaller.AppVersion} self-test in {_root}");
        using (_ctx = SetupContext.Create(Opt("--package-root")))
        {
            try { Tests(Opt("--sl-zip"), Opt("--rl-zip"), Opt("--dev1-dir"), args.Contains("--online", StringComparer.OrdinalIgnoreCase)); }
            catch (Exception e) { Check("unexpected exception: " + e, false); }
        }
        Say("\n==================== SUMMARY ====================");
        foreach (var (n, p, f, s) in Summary) Say($"  {(f == 0 ? "OK  " : "FAIL")}  {n,-58} pass {p,3}  fail {f,2}{(s > 0 ? $"  skip {s}" : "")}");
        int tp = Summary.Sum(x => x.Pass), tf = Summary.Sum(x => x.Fail), ts = Summary.Sum(x => x.Skip);
        Say($"SELFTEST {(tf == 0 ? "PASSED" : "FAILED")}: {tp} passed, {tf} failed, {ts} skipped");
        _file.Dispose();
        return tf == 0 ? 0 : 1;
    }

    private static void Tests(string? slZip, string? rlZip, string? dev1, bool online)
    {
        void Log(string s) => Say("      | " + s);
        var self = Process.GetCurrentProcess().ProcessName;
        GameLocator.GameProcess = "SotfPerfSelfTest-no-such-process";   // a real game running on this PC must not matter for the fake games
        Gpu.SimulatedAdapters = Rtx4090; Gpu.SimulatedHags = 2;
        Downloads.OverrideForTests(Unreachable + "streamline-sdk-v2.14.16.zip", Unreachable + "Redloader.zip");
        _localLow = Path.Combine(_root, @"LocalLow\Endnight\SonsOfTheForest");
        W(Path.Combine(_localLow, "SonsGameSettings.cfg"), "graphics settings of the user");
        W(Path.Combine(_localLow, @"Saves\76561190000000000\SinglePlayer\0000000001\GameStateSaveData.json"), "{ \"fake\": \"save\" }");
        var slCache = Path.Combine(_root, @"cache\sl");
        if (slZip != null) using (var z = ZipFile.OpenRead(slZip)) StreamlineSdk.Extract(z, slCache);

        // ------------------------------------------------------------------------------------------------
        Scenario("Build: EXE version resource + embedded packages");
        var vi = FileVersionInfo.GetVersionInfo(Environment.ProcessPath!);
        Check($"version resource: '{vi.ProductName}' / '{vi.CompanyName}' / {vi.FileVersion} / {vi.ProductVersion}",
            vi.ProductName == "Sons of the Forest Performance Overhaul" && vi.CompanyName == "TEO" && vi.FileVersion == "0.6.0.3" && vi.ProductVersion == "0.6.0-beta.3");
        Check("embedded packages: 0.6.0-beta.3 + rollback 0.5.1", _ctx.Current?.Version == "0.6.0-beta.3" && _ctx.Rollback?.Version == "0.5.1", _ctx.Error);
        if (_ctx.Current == null || _ctx.Rollback == null) return;
        var cur = _ctx.Current.VerifyPayload(Log); var rb = _ctx.Rollback.VerifyPayload(Log);
        Check("0.6.0-beta.3 payload: Preload e3c13733…, FrameGen e8842def…, 2 AMD DLLs pinned",
            cur[Package.CorePatcher] == KnownBuilds.PreloadCurrentSha && cur[@"Mods\SotfPerfOverhaul.FrameGen.dll"].StartsWith("e8842def") &&
            ThirdParty.FsrFiles.All(n => cur[Path.Combine(ThirdParty.FfxFolder, n)] == ThirdParty.FsrHashes()[n]));
        Check("rollback payload: 0.5.1 public rebuild Preload 8be94d21…, FrameGen 64290968…",
            rb[Package.CorePatcher] == KnownBuilds.PreloadRollbackSha && rb[@"Mods\SotfPerfOverhaul.FrameGen.dll"].StartsWith("64290968"));
        Check("release DLLs contain no developer paths / switches (G:\\, T:\\, devroot, request files)",
            new[] { _ctx.Current, _ctx.Rollback }.All(pkg => new[] { Package.CorePatcher, @"Mods\SotfPerfOverhaul.FrameGen.dll" }.All(rel =>
                NoDevStrings(File.ReadAllBytes(Path.Combine(pkg!.PayloadDir, rel))))));
        Check("no NVIDIA binary anywhere in the embedded packages",
            !cur.Keys.Concat(rb.Keys).Any(ThirdParty.IsNvidiaBinary) && !cur.Keys.Concat(rb.Keys).Any(k => k.EndsWith(".dll") && k.Contains("nvngx", StringComparison.OrdinalIgnoreCase)));
        Check("licenses embedded (MIT of the mod, AMD, Streamline MIT, NVIDIA RTX SDKs + Reflex, RedLoader LGPL notice)", new[] { "SotfPerfOverhaul_LICENSE_MIT.txt", "NVIDIA_RTX_SDKs_LICENSE.txt", "NVIDIA_Reflex_SDK_LICENSE.txt", "AMD_FSR_SDK_license.md", "Streamline_SDK_license_MIT.txt", "RedLoader_LGPL-2.1_NOTICE.txt" }
            .All(n => SetupContext.LicenseNames().Contains(n)));
        Check("README RU + EN embedded", SetupContext.Doc("README_RU.md")?.Length > 500 && SetupContext.Doc("README_EN.md")?.Length > 500);

        // ------------------------------------------------------------------------------------------------
        Scenario("GPU / technology rules (simulated adapters)");
        (TechState d, TechState f) E(string spec, int hags = 2) => Gpu.Evaluate(Gpu.ParseSimulation(spec), hags);
        var r4090 = E("NVIDIA GeForce RTX 4090|10DE|24564");
        Check("RTX 4090: DLSS x2 only, FSR x2", r4090.d.Available && r4090.d.Multipliers.SequenceEqual(new[] { "2" }) && r4090.f.Available && r4090.f.Multipliers.SequenceEqual(new[] { "2" }));
        var r5090 = E("NVIDIA GeForce RTX 5090|10DE|32607");
        Check("RTX 5090: DLSS 2/3/4/auto, 'confirmed by Streamline at the first start'", r5090.d.Multipliers.SequenceEqual(new[] { "2", "3", "4", "auto" }) && r5090.d.Status.En.Contains("confirmed by Streamline"));
        foreach (var spec in new[] { "AMD Radeon RX 7900 XTX|1002|24560", "Intel(R) Arc(TM) A770 Graphics|8086|16032", "NVIDIA GeForce GTX 1080 Ti|10DE|11264", "NVIDIA GeForce RTX 3080|10DE|10240" })
        {
            var t = E(spec);
            Check($"{spec.Split('|')[0]}: DLSS locked with reason, FSR offered (x2, 'not tested on real hardware')",
                !t.d.Available && t.d.Status.En.Contains("needs a GeForce RTX 40/50") && t.d.Status.En.Contains(spec.Split('|')[0]) && t.f.Available && t.f.Note.En.Contains("not been tested"), t.d.Status.En);
        }
        var hagsOff = E("NVIDIA GeForce RTX 4080|10DE|16376", 1);
        Check("RTX 4080 with HAGS off: DLSS locked (HAGS reason)", !hagsOff.d.Available && hagsOff.d.Status.En.Contains("HAGS"));
        var laptop = E("Intel(R) UHD Graphics 770|8086|128;NVIDIA GeForce RTX 4060 Laptop GPU|10DE|8188");
        Check("laptop iGPU + RTX 4060 Laptop: DLSS x2 available", laptop.d.Available && laptop.d.Status.En.Contains("4060"));
        var noDx12 = E("Old GPU|1002|1024|nod3d12");
        Check("no D3D12 adapter: FSR locked", !noDx12.f.Available);
        Check("no adapters detected: not claimed as verified", E("").d.Status.En.Contains("not detected"));

        // ------------------------------------------------------------------------------------------------
        Scenario("Clean install (local Streamline SDK zip) -> verify");
        var gA = FakeGame("A clean");
        var baseA = Snapshot(gA); var protA = Protected(gA);
        var inst = _ctx.Installer(Log);
        Refused("refused while the game is running", () => inst.Install(new() { GameDir = gA, ProcessName = self }), gA);
        Refused("simulated failure after 2 file operations: everything rolled back", () => inst.Install(new() { GameDir = gA, FailAfterSteps = 2, StreamlineDownload = false }), gA);
        if (slZip == null) Skip("needs --sl-zip");
        else
        {
            var r = inst.Install(new() { GameDir = gA, StreamlineSource = slZip, FrameGeneration = "DLSSG", FrameMultiplier = "2", ApplySettings = true });
            var info = ModInstaller.Detect(gA);
            Check("installed 0.6.0-beta.3 by this setup", info.IsCurrent && info.Source == "setup" && r.Version == "0.6.0-beta.3");
            Check("Streamline 6 DLLs from the local SDK zip (pinned SHA-256 + NVIDIA signature)", r.DlssAvailable && ThirdParty.StreamlineFiles.All(n => File.Exists(Path.Combine(gA, ThirdParty.SlFolder, n))));
            Check("AMD FSR DLLs + licenses installed", ThirdParty.FsrFiles.All(n => File.Exists(Path.Combine(gA, ThirdParty.FfxFolder, n))) && File.Exists(Path.Combine(gA, @"_Redloader\Patchers\SotfPerfOverhaul.licenses\THIRD_PARTY.txt")));
            Check("cfg: DLSSG, x2", ModConfig.ReadFrameGeneration(gA) == "DLSSG" && ModConfig.ReadFrameMultiplier(gA) == "2");
            var v = ModInstaller.VerifyDetailed(gA);
            Check($"verify: {v.Ok} files OK, none missing / corrupt", v.Missing.Count + v.Corrupt.Count == 0 && v.Ok >= 12);
            var st = JsonDocument.Parse(StatusReport.Json(gA)).RootElement;
            Check("status JSON: version, files, generator, RedLoader, GPU technologies",
                st.GetProperty("installed").GetProperty("version").GetString() == "0.6.0-beta.3" && st.GetProperty("files").GetProperty("missing").GetArrayLength() == 0 &&
                st.GetProperty("frameGeneration").GetString() == "DLSSG" && st.GetProperty("redLoader").GetProperty("version").GetString() == "0.8.6" &&
                st.GetProperty("gpu").GetProperty("nvidiaDlssFrameGeneration").GetProperty("available").GetBoolean());
            var man = File.ReadAllText(Path.Combine(gA, InstallManifest.RelPath));
            Check("manifest round-trips the Cyrillic path with spaces", JsonDocument.Parse(man).RootElement.GetProperty("gameDir").GetString() == Path.GetFullPath(gA) && gA.Contains("Игры Steam"));

            Scenario("Re-install (nothing changes)");
            var before = Snapshot(gA, skipBackups: true);
            var r2 = inst.Install(new() { GameDir = gA, StreamlineDownload = false });
            Check("re-install: 0 files changed, Streamline kept", r2.Changed == 0 && r2.DlssAvailable, $"changed {r2.Changed}, unchanged {r2.Unchanged}");
            Check("re-install: mod files identical, cfg kept", Diff(before, Snapshot(gA, skipBackups: true)).All(x => x.EndsWith("SotfPerfOverhaul.install.json")));
            CheckProtected(gA, protA);

            Scenario("Repair after deleting / corrupting files (Streamline via HTTP Range)");
            File.Delete(Path.Combine(gA, @"Mods\SotfPerfOverhaul.FrameGen.dll"));
            File.AppendAllText(Path.Combine(gA, Package.CorePatcher), "corrupt");
            File.Delete(Path.Combine(gA, ThirdParty.SlFolder, "nvngx_dlssg.dll"));
            var vb = ModInstaller.VerifyDetailed(gA);
            Check("verify finds 2 missing + 1 corrupt", vb.Missing.Count == 2 && vb.Corrupt.Count == 1, string.Join(", ", vb.Missing.Concat(vb.Corrupt)));
            using (var srv = new TestHttpServer(slZip))
            {
                Downloads.OverrideForTests(srv.Url("redirect/streamline-sdk-v2.14.16.zip"), Unreachable + "Redloader.zip");
                var rr = inst.Repair(new() { GameDir = gA, WantStreamline = true, NvidiaLicenseAccepted = true });
                Check($"repair: Streamline re-acquired through a redirect + Range ({srv.Served / 1048576.0:F1} MB of 263 MB served, {srv.Requests} requests)",
                    rr.DlssAvailable && srv.Served < 30L << 20 && srv.Served > 0);
                Downloads.OverrideForTests(Unreachable + "streamline-sdk-v2.14.16.zip", Unreachable + "Redloader.zip");
            }
            var va = ModInstaller.VerifyDetailed(gA);
            Check("verify after repair: all OK", va.Missing.Count + va.Corrupt.Count == 0 && va.Ok == v.Ok);
            CheckProtected(gA, protA);

            Scenario("Uninstall (byte-identical to before)");
            var patchers = Path.Combine(gA, ModInstaller.PatchersRel);
            W(Path.Combine(patchers, "SotfPerfOverhaul.health"), "0 0"); W(Path.Combine(patchers, "SotfPerfOverhaul.caps.json"), "{}");
            W(Path.Combine(patchers, "SotfPerfOverhaul.running"), "x"); W(Path.Combine(patchers, @"SotfPerfOverhaul.logs\preload\preload_1.log"), "log");
            W(ModInstaller.OffPath(gA), "");
            Refused("uninstall refused while the game is running", () => inst.Uninstall(gA, self), gA);
            inst.Uninstall(gA);
            var diff = Diff(baseA, Snapshot(gA));
            Check("game folder byte-identical to before the install (state files, logs, backups gone; RedLoader kept)", diff.Count == 0, string.Join("; ", diff));
            CheckProtected(gA, protA);
        }

        // ------------------------------------------------------------------------------------------------
        Scenario("Update from the alpha 0.5.1 layout (install.ps1 manifest)");
        if (slZip == null) Skip("needs --sl-zip");
        else
        {
            var gB = FakeGame("B alpha051");
            var cleanB = Snapshot(gB);
            AlphaLayout(gB, slCache);
            var protB = Protected(gB);
            var d0 = ModInstaller.Detect(gB);
            // the simulated alpha install uses the embedded 0.5.1 files (public rebuild); a real alpha install (Preload d6389a22) is "0.5.1-alpha"
            Check($"detected: {d0.Version} by install.ps1", (d0.Version == "0.5.1" || d0.Version == "0.5.1-alpha") && d0.Source == "install.ps1");
            var r = inst.Install(new() { GameDir = gB, StreamlineDownload = false });
            Check("updated to 0.6.0-beta.3; Streamline from the alpha install kept (re-verified)", ModInstaller.Detect(gB).IsCurrent && r.DlssAvailable);
            Check("cfg kept (DLSSG) and adopted into the manifest", ModConfig.ReadFrameGeneration(gB) == "DLSSG" && InstallManifest.TryLoad(gB)!.Files.Any(f => f.IsConfig));
            var bk = Directory.GetFiles(Path.Combine(gB, Transaction.BackupRoot), "*", SearchOption.AllDirectories);
            Check("backup: old 0.5.1 patcher + cfg copy in SotfPerfOverhaul.backup\\<stamp>",
                bk.Any(b => b.EndsWith("SotfPerfOverhaul.Preload.dll") && Hash.File(b) == KnownBuilds.PreloadRollbackSha) && bk.Any(b => b.EndsWith("SotfPerfOverhaul.cfg")));
            Check("verify OK", ModInstaller.Verify(gB).Count == 0);
            CheckProtected(gB, protB);
            inst.Uninstall(gB);
            var diff = Diff(cleanB, Snapshot(gB));
            Check("uninstall after update: no mod file left (folder = game without the mod)", diff.Count == 0, string.Join("; ", diff));
            CheckProtected(gB, protB);
        }

        // ------------------------------------------------------------------------------------------------
        Scenario("Update from the 0.6.0-dev.1 switcher layout (.devbuild, no manifest)");
        {
            var gC = FakeGame("C switcher");
            var cleanC = Snapshot(gC);
            SwitcherLayout(gC, dev1, slZip != null ? slCache : null);
            var protC = Protected(gC);
            var d0 = ModInstaller.Detect(gC);
            Check("detected: 0.6.0-dev.1 by the switcher, no manifest", d0.Version == "0.6.0-dev.1" && d0.Source == "switcher" && d0.Manifest == null);
            var r = inst.Install(new() { GameDir = gC, StreamlineDownload = false });
            var p = Path.Combine(gC, ModInstaller.PatchersRel);
            Check("updated; .devbuild, caps cache, crash state, .off removed",
                ModInstaller.Detect(gC).IsCurrent && !File.Exists(Path.Combine(p, ModInstaller.SwitcherMarker)) && !File.Exists(Path.Combine(p, "SotfPerfOverhaul.caps.json"))
                && !File.Exists(Path.Combine(p, "SotfPerfOverhaul.health")) && !ModInstaller.IsEmergencyDisabled(gC));
            Check("cfg kept: FSR, frame_multiplier 2, user comment line", ModConfig.ReadFrameGeneration(gC) == "FSR" && ModConfig.ReadFrameMultiplier(gC) == "2" && File.ReadAllText(Path.Combine(gC, ModConfig.RelPath)).Contains("# user note"));
            // the AMD DLLs are identical in every 0.6 layout; the 0.6.0-dev.1 FrameGen is a developer build and is replaced by the
            // release build (no developer code since 0.6.0-beta.2), so it is not expected among the unchanged files
            Check($"identical files left alone (AMD DLLs): unchanged {r.Unchanged}", r.Unchanged >= 2);
            Check(slZip != null ? "Streamline kept" : "Streamline: none available offline -> DLSS unavailable, install OK", slZip != null ? r.DlssAvailable : !r.DlssAvailable);
            Check("verify OK", ModInstaller.Verify(gC).Count == 0);
            CheckProtected(gC, protC);
            inst.Uninstall(gC);
            var diff = Diff(cleanC, Snapshot(gC));
            Check("uninstall: folder = game without the mod", diff.Count == 0, string.Join("; ", diff));
            CheckProtected(gC, protC);
        }

        // ------------------------------------------------------------------------------------------------
        Scenario("Roll back to 0.5.1 (and forward again)");
        {
            var gG = FakeGame("G rollback");
            var protG = Protected(gG);
            inst.Install(new() { GameDir = gG, StreamlineSource = slZip, StreamlineDownload = false, FrameGeneration = "FSR", ApplySettings = true });
            File.AppendAllText(Path.Combine(gG, ModConfig.RelPath), "# keep me\n");
            var r = inst.Install(new() { GameDir = gG, Variant = Variant.Rollback051, StreamlineDownload = false });
            Check("0.5.1 files (public rebuild): Preload 8be94d21…, FrameGen 64290968…",
                Hash.File(Path.Combine(gG, Package.CorePatcher)) == KnownBuilds.PreloadRollbackSha && Hash.File(Path.Combine(gG, @"Mods\SotfPerfOverhaul.FrameGen.dll")).StartsWith("64290968"));
            Check("detected as rollback 0.5.1; AMD FSR DLLs removed", ModInstaller.Detect(gG).IsRollback && !Directory.Exists(Path.Combine(gG, ThirdParty.FfxFolder)));
            Check("cfg: FSR -> Off (0.5.1 has no FSR), other lines kept", ModConfig.ReadFrameGeneration(gG) == "Off" && File.ReadAllText(Path.Combine(gG, ModConfig.RelPath)).Contains("# keep me"));
            Check(slZip != null ? "Streamline kept for 0.5.1 DLSS" : "(no Streamline in this run)", slZip == null || r.DlssAvailable);
            Check("verify OK", ModInstaller.Verify(gG).Count == 0);
            var rr = inst.Repair(new() { GameDir = gG, StreamlineDownload = false });
            Check("repair keeps 0.5.1", ModInstaller.Detect(gG).IsRollback && rr.Changed == 0);
            inst.Install(new() { GameDir = gG, StreamlineDownload = false });
            Check("update back to 0.6.0-beta.3", ModInstaller.Detect(gG).IsCurrent && ModInstaller.Verify(gG).Count == 0 && File.Exists(Path.Combine(gG, ThirdParty.FfxFolder, ThirdParty.FsrFiles[1])));
            CheckProtected(gG, protG);
        }

        // ------------------------------------------------------------------------------------------------
        Scenario("Offline: Streamline download unreachable");
        {
            var gH = FakeGame("H offline");
            var protH = Protected(gH);
            var r = inst.Install(new() { GameDir = gH, WantStreamline = true, FrameGeneration = "DLSSG", ApplySettings = true, NvidiaLicenseAccepted = true });
            Check("install succeeded without Streamline", ModInstaller.Detect(gH).IsCurrent && ModInstaller.Verify(gH).Count == 0);
            Check($"DLSS unavailable with a clear reason: {r.DlssReason?.En}", !r.DlssAvailable && r.DlssReason!.En.Contains("server not reachable") && r.DlssReason.En.Contains("Repair"));
            Check("cfg: DLSSG requested -> Off; AMD FSR DLLs present", ModConfig.ReadFrameGeneration(gH) == "Off" && ThirdParty.FsrFiles.All(n => File.Exists(Path.Combine(gH, ThirdParty.FfxFolder, n))));
            inst.SaveSettings(gH, "FSR", "2");
            Check("FSR selectable offline", ModConfig.ReadFrameGeneration(gH) == "FSR");
            if (slZip != null)
                using (var srv = new TestHttpServer(slZip))
                {
                    Downloads.OverrideForTests(srv.Url(), Unreachable + "Redloader.zip");
                    var none = inst.Repair(new() { GameDir = gH, WantStreamline = true });
                    Check($"NVIDIA license not accepted -> nothing downloaded ({srv.Requests} requests), clear reason",
                        !none.DlssAvailable && srv.Requests == 0 && none.DlssReason!.En.Contains("NVIDIA license terms not accepted"));
                    bool asked = false;
                    var declined = inst.Repair(new() { GameDir = gH, WantStreamline = true, ConfirmNvidiaDownload = () => { asked = true; return false; } });
                    Check("UI callback asked; declined -> nothing downloaded", asked && !declined.DlssAvailable && srv.Requests == 0);
                    var rr = inst.Repair(new() { GameDir = gH, WantStreamline = true, ConfirmNvidiaDownload = () => true });
                    Check("later Repair (back online) acquires Streamline", rr.DlssAvailable && ThirdParty.StreamlineFiles.All(n => File.Exists(Path.Combine(gH, ThirdParty.SlFolder, n))));
                    Downloads.OverrideForTests(Unreachable + "streamline-sdk-v2.14.16.zip", Unreachable + "Redloader.zip");
                }
            CheckProtected(gH, protH);
        }

        // ------------------------------------------------------------------------------------------------
        Scenario("No RedLoader (offline refusal / local zip / other version)");
        {
            var gI = FakeGame("I noredloader", redLoader: false);
            var protI = Protected(gI);
            Refused("mod install refused: RedLoader missing (code redloader-missing)", () => inst.Install(new() { GameDir = gI, StreamlineDownload = false }), gI, "redloader-missing");
            var tmp = Path.Combine(_root, "tmp"); Directory.CreateDirectory(tmp);
            Refused("offline: RedLoader download refused with a clear reason", () => RedLoaderSetup.Install(gI, Downloads.DownloadRedLoader(tmp, Log), false, Log), gI, "redloader-download");
            var bogus = Path.Combine(tmp, "Redloader.zip"); File.WriteAllText(bogus, "not the release");
            Refused("a zip that is not the official release is refused (SHA-256)", () => RedLoaderSetup.Install(gI, bogus, false, Log), gI, "redloader-zip");
            if (rlZip == null) Skip("needs --rl-zip");
            else
            {
                RedLoaderSetup.Install(gI, rlZip, false, Log);
                var c = GameLocator.Check(gI);
                Check("RedLoader 0.8.6 installed from the local zip (version.dll, doorstop_config.ini, _Redloader, Mods)",
                    c.RedLoader == RedLoaderState.Ok && c.RedLoaderVersion == "0.8.6" && File.Exists(Path.Combine(gI, "version.dll")) && File.Exists(Path.Combine(gI, "doorstop_config.ini")));
                CheckProtected(gI, protI);
                var rlFiles = Snapshot(gI).Where(k => k.Key.StartsWith("_Redloader\\", StringComparison.OrdinalIgnoreCase) && !k.Key.Contains("Patchers") || k.Key is "version.dll" or "doorstop_config.ini").ToDictionary(k => k.Key, k => k.Value);
                inst.Install(new() { GameDir = gI, StreamlineDownload = false });
                inst.Uninstall(gI);
                var after = Snapshot(gI);
                Check("mod uninstall keeps RedLoader untouched", rlFiles.All(k => after.TryGetValue(k.Key, out var h) && h == k.Value));
                var gI2 = FakeGame("I2 otherredloader");
                File.WriteAllText(Path.Combine(gI2, @"_Redloader\info.json"), "{\"version\":\"0.7.0\"}");
                Refused("a different RedLoader (0.7.0) is never replaced without confirmation", () => RedLoaderSetup.Install(gI2, rlZip, false, Log), gI2, "redloader-other");
                Refused("mod install refused on RedLoader 0.7.0", () => inst.Install(new() { GameDir = gI2, StreamlineDownload = false }), gI2, "redloader-other");
                RedLoaderSetup.Install(gI2, rlZip, allowReplace: true, Log);
                var rlb = Directory.GetDirectories(Path.Combine(gI2, Transaction.BackupRoot), Transaction.RedLoaderPrefix + "*");
                Check("with explicit confirmation: replaced, old files backed up in SotfPerfOverhaul.backup\\redloader-*",
                    GameLocator.Check(gI2).RedLoaderVersion == "0.8.6" && rlb.Length == 1 && File.ReadAllText(Path.Combine(rlb[0], @"_Redloader\info.json")).Contains("0.7.0"));
            }
        }

        // ------------------------------------------------------------------------------------------------
        Scenario("Unsupported GPU (simulated AMD / Intel / GTX)");
        foreach (var spec in new[] { "AMD Radeon RX 7900 XTX|1002|24560", "Intel(R) Arc(TM) A770 Graphics|8086|16032", "NVIDIA GeForce GTX 1080 Ti|10DE|11264" })
        {
            Gpu.SimulatedAdapters = Gpu.ParseSimulation(spec);
            var g = FakeGame("J " + spec.Split('|')[0].Split(' ')[0] + " " + spec.Split('|')[1]);
            var prot = Protected(g);
            var lines = new List<string>();
            var (dl, fs) = Gpu.Evaluate(Gpu.Adapters(), Gpu.Hags());
            var r = _ctx.Installer(s => { lines.Add(s); Log(s); }).Install(new() { GameDir = g, WantStreamline = dl.Available, FrameGeneration = "DLSSG", ApplySettings = true });
            Check($"{spec.Split('|')[0]}: no Streamline download attempted, DLSS locked, cfg Off, FSR DLLs installed",
                !dl.Available && fs.Available && !lines.Any(l => l.Contains("downloading")) && !r.DlssAvailable && ModConfig.ReadFrameGeneration(g) == "Off"
                && ThirdParty.FsrFiles.All(n => File.Exists(Path.Combine(g, ThirdParty.FfxFolder, n))));
            var st = JsonDocument.Parse(StatusReport.Json(g)).RootElement.GetProperty("gpu");
            Check("status JSON: DLSS unavailable (reason), FSR available", !st.GetProperty("nvidiaDlssFrameGeneration").GetProperty("available").GetBoolean()
                && st.GetProperty("amdFsrFrameGeneration").GetProperty("available").GetBoolean());
            CheckProtected(g, prot);
        }
        Gpu.SimulatedAdapters = Rtx4090;

        // ------------------------------------------------------------------------------------------------
        Scenario("Streamline download: Range / no Range / wrong file (local test server)");
        if (slZip == null) Skip("needs --sl-zip");
        else
        {
            using (var srv = new TestHttpServer(slZip))
            {
                Downloads.OverrideForTests(srv.Url(), null);
                var d = Downloads.FetchStreamline(Path.Combine(_root, "tmp", "range"), Log);
                Check($"Range: 6 DLLs verified, {d.Bytes / 1048576.0:F1} MB transferred in {d.Requests} requests (zip is 263 MB)", d.Ok && d.UsedRange && d.Bytes < 30L << 20 && d.Items.Count == 6, d.Reason.En);
                srv.RangeSupported = false;
                var full = Downloads.FetchStreamline(Path.Combine(_root, "tmp", "full"), Log);
                Check("no Range support: full download, zip SHA-256 checked, 6 DLLs verified", full.Ok && !full.UsedRange && full.Bytes == Downloads.StreamlineZipSize, full.Reason.En);
            }
            if (rlZip != null)
                using (var wrong = new TestHttpServer(rlZip))
                {
                    Downloads.OverrideForTests(wrong.Url(), null);
                    var w = Downloads.FetchStreamline(Path.Combine(_root, "tmp", "wrong"), Log);
                    Check("a different file at the URL is refused (size / hashes)", !w.Ok, w.Reason.En);
                }
            Downloads.OverrideForTests(Unreachable + "streamline-sdk-v2.14.16.zip", Unreachable + "Redloader.zip");
        }

        // ------------------------------------------------------------------------------------------------
        Scenario("Silent command line (--silent)");
        {
            var gL = FakeGame("L silent");
            var protL = Protected(gL);
            var logPath = Path.Combine(_root, "silent.log");
            int Silent(params string[] a) { var sw = new StringWriter(); int code = SotfPerfInstaller.Cli.Silent(new[] { "--silent", "--game", gL, "--log", logPath }.Concat(a).ToArray(), sw); Log("exit " + code + ": " + sw.ToString().Trim().Split('\n').Last()); return code; }
            Check("bad arguments -> exit 2", Silent("--action", "explode") == 2 && Silent("--action", "install", "--generator", "Turbo") == 2);
            Check("status (not installed) -> exit 0", Silent("--action", "status") == 0);
            Check("update when not installed -> exit 1", Silent("--action", "update") == 1);
            Check("install --generator FSR --multiplier 2 --no-download -> exit 0", Silent("--action", "install", "--generator", "FSR", "--multiplier", "2", "--no-download") == 0 && ModConfig.ReadFrameGeneration(gL) == "FSR");
            Check("install --generator DLSSG without Streamline -> exit 4 (generator unavailable, cfg Off)", Silent("--action", "install", "--generator", "DLSSG", "--no-download") == 4 && ModConfig.ReadFrameGeneration(gL) == "Off");
            if (slZip != null) Check("repair --streamline-zip -> exit 0, DLSS available", Silent("--action", "repair", "--streamline-zip", slZip) == 0 && File.Exists(Path.Combine(gL, ThirdParty.SlFolder, "sl.interposer.dll")));
            Check("rollback051 -> exit 0", Silent("--action", "rollback051", "--no-download") == 0 && ModInstaller.Detect(gL).IsRollback);
            Check("update -> exit 0 (back to 0.6.0-beta.3)", Silent("--action", "update", "--no-download") == 0 && ModInstaller.Detect(gL).IsCurrent);
            Check("uninstall -> exit 0", Silent("--action", "uninstall") == 0 && !ModInstaller.Detect(gL).Present);
            var gL2 = FakeGame("L2 silent otherredloader");
            File.WriteAllText(Path.Combine(gL2, @"_Redloader\info.json"), "{\"version\":\"0.7.1\"}");
            var before = Snapshot(gL2);
            Check("different RedLoader -> exit 1, nothing changed", SotfPerfInstaller.Cli.Silent(new[] { "--silent", "--game", gL2, "--action", "install", "--no-download" }, new StringWriter()) == 1 && Diff(before, Snapshot(gL2)).Count == 0);
            Check("log file written", File.ReadAllText(logPath).Contains("--action uninstall"));
            CheckProtected(gL, protL);
            // the real EXE, out of process: exit code + JSON on stdout
            var psi = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
            foreach (var a in new[] { "--silent", "--game", gL, "--action", "status", "--simulate-gpu", "AMD Radeon RX 7900 XTX|1002|24560" }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEnd(); p.WaitForExit(60000);
            var json = stdout[stdout.IndexOf('{')..];
            Check("EXE --silent status: exit 0, JSON on stdout (simulated AMD: DLSS unavailable)", p.ExitCode == 0 &&
                !JsonDocument.Parse(json).RootElement.GetProperty("gpu").GetProperty("nvidiaDlssFrameGeneration").GetProperty("available").GetBoolean());
        }

        // ------------------------------------------------------------------------------------------------
        Scenario("UI smoke test (RU + EN, window built, not shown)");
        foreach (var ru in new[] { true, false })
        {
            L.Ru = ru;
            var gU = FakeGame("U ui " + (ru ? "ru" : "en"));
            using var f = new MainForm(_ctx, gU, autoDetect: false);
            f.CreateControl(); f.RefreshState();
            Check($"MainForm builds ({(ru ? "RU" : "EN")})", f.Controls.Count > 10);
        }

        // ------------------------------------------------------------------------------------------------
        Scenario("Online: real official downloads (GitHub)");
        if (!online) Skip("offline run (use --online for the one real download test)");
        else
        {
            Downloads.OverrideForTests(null, null);
            var d = Downloads.FetchStreamline(Path.Combine(_root, "tmp", "online"), Log);
            Check($"Streamline from github.com via {(d.UsedRange ? "HTTP Range" : "full download")}: {d.Bytes / 1048576.0:F1} MB, {d.Requests} requests, 6 DLLs SHA-256 + NVIDIA signature", d.Ok, d.Reason.En);
            var tmp = Path.Combine(_root, "tmp", "online-rl"); Directory.CreateDirectory(tmp);
            try
            {
                var zip = Downloads.DownloadRedLoader(tmp, Log);
                Check("RedLoader 0.8.6 from github.com: size + SHA-256 match the pinned values", Hash.File(zip) == Downloads.RedLoaderZipSha256);
                var gP = FakeGame("P online", redLoader: false);
                RedLoaderSetup.Install(gP, zip, false, Log);
                Check("downloaded RedLoader installs", GameLocator.Check(gP).RedLoader == RedLoaderState.Ok);
            }
            catch (InstallerException e) { Check("RedLoader download", false, e.Message); }
            Downloads.OverrideForTests(Unreachable + "streamline-sdk-v2.14.16.zip", Unreachable + "Redloader.zip");
        }
    }

    // ---------------------------------------------------------------- fake layouts
    private static string FakeGame(string name, bool redLoader = true)
    {
        var g = Path.Combine(_root, "Игры Steam", name, "Sons Of The Forest Тест");
        W(Path.Combine(g, GameLocator.ExeName), "fake game exe");
        W(Path.Combine(g, @"SonsOfTheForest_Data\globalgamemanagers"), "game data");
        if (redLoader)
        {
            W(Path.Combine(g, GameLocator.RedLoaderDll), "fake RedLoader");
            W(Path.Combine(g, @"_Redloader\info.json"), "{\"version\":\"0.8.6\"}");
            W(Path.Combine(g, "version.dll"), "fake doorstop");
            W(Path.Combine(g, "doorstop_config.ini"), "[General]\nenabled=true\n");
            W(Path.Combine(g, @"_Redloader\Patchers\OtherMod.Patcher.dll"), "another patcher");
            W(Path.Combine(g, @"_Redloader\Patchers\SonsOfTheForestRU.Patcher.dll"), "RU localization patcher");
        }
        W(Path.Combine(g, @"Mods\OtherMod.dll"), "another mod");
        W(Path.Combine(g, @"Mods\OtherMod\manifest.json"), "{ \"id\": \"OtherMod\" }");
        W(Path.Combine(g, @"Mods\SonsOfTheForestRU.dll"), "RU localization");
        W(Path.Combine(g, @"Mods\SonsOfTheForestRU\voice\line_0001.ogg"), "RU voice line");
        W(Path.Combine(g, @"UserData\AdvancedSettings.cfg"), "[AdvancedSettings]\nfov = 90\n");
        W(Path.Combine(g, @"UserData\OtherMod.cfg"), "other = 1");
        return g;
    }

    private static void AlphaLayout(string game, string slCache)
    {
        Screenshots.InstallAlpha051(game, _ctx);   // 0.5.1 files + install.ps1 manifest + cfg
        foreach (var n in ThirdParty.StreamlineFiles) { var d = Path.Combine(game, ThirdParty.SlFolder, n); Directory.CreateDirectory(Path.GetDirectoryName(d)!); File.Copy(Path.Combine(slCache, n), d); }
        var man = InstallManifest.TryLoad(game)!;   // re-write the alpha manifest with the Streamline entries (as install.ps1 did)
        var entries = man.Files.Select(f => (f.Path, f.Sha256 ?? "")).Concat(ThirdParty.StreamlineFiles.Select(n => (Path.Combine(ThirdParty.SlFolder, n), Hash.File(Path.Combine(game, ThirdParty.SlFolder, n)))));
        File.WriteAllText(Path.Combine(game, InstallManifest.RelPath), "{ \"product\": \"SotF Performance Overhaul\", \"version\": \"0.5.1-alpha\", \"installed\": \"2026-12-09T11:49:00.0000000+03:00\", " +
            $"\"gameDir\": \"{Esc(game)}\", \"files\": [ {string.Join(", ", entries.Select(e => $"{{ \"path\": \"{Esc(e.Item1)}\", \"sha256\": \"{e.Item2}\" }}"))} ] }}", new UTF8Encoding(true));
    }

    /// <summary>tools\fg_switch.ps1 "Dev06FSR" result: dev.1 files, AMD DLLs, caps cache, .devbuild marker, crash state, .off, cfg — no install.json.</summary>
    private static void SwitcherLayout(string game, string? dev1Payload, string? slCache)
    {
        var p = Path.Combine(game, ModInstaller.PatchersRel);
        if (dev1Payload != null)
            foreach (var f in Directory.GetFiles(dev1Payload, "*", SearchOption.AllDirectories))
            { var d = Path.Combine(game, Path.GetRelativePath(dev1Payload, f)); Directory.CreateDirectory(Path.GetDirectoryName(d)!); File.Copy(f, d, true); }
        else
        {
            W(Path.Combine(game, Package.CorePatcher), "fake 0.6.0-dev.1 patcher");
            W(Path.Combine(game, @"Mods\SotfPerfOverhaul.FrameGen.dll"), "fake 0.6.0-dev.1 FrameGen");
            W(Path.Combine(game, @"Mods\SotfPerfOverhaul.FrameGen\manifest.json"), "{ \"version\": \"0.6.0\" }");
            foreach (var n in ThirdParty.FsrFiles) { var d = Path.Combine(game, ThirdParty.FfxFolder, n); Directory.CreateDirectory(Path.GetDirectoryName(d)!); File.Copy(Path.Combine(_ctx.Current!.PayloadDir, ThirdParty.FfxFolder, n), d); }
        }
        if (slCache != null) foreach (var n in ThirdParty.StreamlineFiles) { var d = Path.Combine(game, ThirdParty.SlFolder, n); Directory.CreateDirectory(Path.GetDirectoryName(d)!); File.Copy(Path.Combine(slCache, n), d, true); }
        W(Path.Combine(p, "SotfPerfOverhaul.caps.json"), "{ \"gpu\": \"dev cache\" }");
        W(Path.Combine(p, ModInstaller.SwitcherMarker), "0.6.0-dev.1 installed by the user's switcher 2026-12-09T15:00:00; restore: tools\\fg_switch.ps1 -Mode Verified051\n");
        W(Path.Combine(p, "SotfPerfOverhaul.health"), "0 0");
        W(ModInstaller.OffPath(game), "");
        W(Path.Combine(game, ModConfig.RelPath), "[SotfPerfOverhaul]\n# Frame Generation: \"Off\", \"DLSSG\" or \"FSR\" (FSR only with the 0.6 build). Set in-game: Options > Graphics.\nframe_generation = \"FSR\"\nframe_multiplier = 2\n# user note\n");
    }

    // ---------------------------------------------------------------- helpers
    /// <summary>Files that must never change: other mods, RU localization, RedLoader, AdvancedSettings, OtherMod.cfg, game data, LocalLow save + settings.</summary>
    private static Dictionary<string, string> Protected(string game)
    {
        var d = Snapshot(game).Where(k => k.Value != "<dir>" && !KnownBuilds.IsModOwned(k.Key) && !k.Key.StartsWith(Transaction.BackupRoot, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(k => k.Key, k => k.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in Snapshot(_localLow)) d["LocalLow\\" + k] = v;
        return d;
    }

    private static void CheckProtected(string game, Dictionary<string, string> before)
    {
        var now = Protected(game);
        var bad = before.Where(k => !now.TryGetValue(k.Key, out var h) || h != k.Value).Select(k => k.Key).ToList();
        Check($"other mods, SonsOfTheForestRU*, AdvancedSettings.cfg, RedLoader, LocalLow save + SonsGameSettings.cfg byte-identical ({before.Count} files)", bad.Count == 0, string.Join("; ", bad));
    }

    private static void Refused(string name, Action act, string dir, string? code = null)
    {
        var before = Snapshot(dir);
        string msg = ""; string? got = null;
        try { act(); } catch (InstallerException e) { msg = e.Message; got = e.Code; }
        var diff = Diff(before, Snapshot(dir));
        Check(name, msg.Length > 0 && diff.Count == 0 && (code == null || got == code),
            msg.Length == 0 ? "NOT refused" : diff.Count > 0 ? "folder changed: " + string.Join("; ", diff) : $"-> [{got}] {msg}");
    }

    private static SortedDictionary<string, string> Snapshot(string dir, bool skipBackups = false)
    {
        var d = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(dir)) return d;
        foreach (var e in Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(dir, e);
            if (skipBackups && rel.StartsWith(Transaction.BackupRoot, StringComparison.OrdinalIgnoreCase)) continue;
            d[rel] = Directory.Exists(e) ? "<dir>" : Hash.File(e);
        }
        return d;
    }

    private static List<string> Diff(IDictionary<string, string> a, IDictionary<string, string> b)
    {
        var r = new List<string>();
        foreach (var (k, h) in a) if (!b.TryGetValue(k, out var h2)) r.Add("-" + k); else if (h != h2) r.Add("~" + k);
        foreach (var k in b.Keys) if (!a.ContainsKey(k)) r.Add("+" + k);
        return r;
    }

    private static void Scenario(string name) { Summary.Add((name, 0, 0, 0)); Say("\n== " + name); }

    /// <summary>Release DLLs must not contain developer paths, test switches or request-file names (public build rule).</summary>
    private static bool NoDevStrings(byte[] b)
    {
        foreach (var t in new[] { "G:\\", "T:\\", "devroot", "request.json", "request.txt", "trace.on", "bridge.on", "nounload", "fsr.async", "legacy_menu_scan", "DevUiTest", "dump.request", "RequestWatcher" })
            foreach (var enc in new[] { System.Text.Encoding.ASCII, System.Text.Encoding.Unicode })
                if (b.AsSpan().IndexOf(enc.GetBytes(t)) >= 0) { Say("      | dev string found: " + t); return false; }
        return true;
    }

    private static void Check(string name, bool ok, string? detail = null)
    {
        if (Summary.Count == 0) Summary.Add(("(setup)", 0, 0, 0));
        var s = Summary[^1];
        Summary[^1] = ok ? (s.Name, s.Pass + 1, s.Fail, s.Skip) : (s.Name, s.Pass, s.Fail + 1, s.Skip);
        Say($"  {(ok ? "PASS" : "FAIL")}  {name}{(string.IsNullOrEmpty(detail) ? "" : "   " + detail)}");
    }

    private static void Skip(string name) { var s = Summary[^1]; Summary[^1] = (s.Name, s.Pass, s.Fail, s.Skip + 1); Say($"  SKIP  {name}"); }
    private static void Say(string s) { Out.WriteLine(s); _file?.WriteLine(s); }
    private static void W(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, text); }
    private static string Esc(string p) => p.Replace("\\", "\\\\");
}

/// <summary>Minimal local HTTP/1.1 file server for the self-test: Range on/off, "/redirect/..." -> 302, counts bytes served.</summary>
internal sealed class TestHttpServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly string _file;
    private long _served; private int _requests;
    public bool RangeSupported { get; set; } = true;
    public long Served => Interlocked.Read(ref _served);
    public int Requests => _requests;

    public TestHttpServer(string file)
    {
        _file = file;
        _listener.Start();
        new Thread(() => { while (true) { TcpClient c; try { c = _listener.AcceptTcpClient(); } catch { return; } ThreadPool.QueueUserWorkItem(_ => Handle(c)); } }) { IsBackground = true }.Start();
    }

    public string Url(string path = "streamline-sdk-v2.14.16.zip") => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/{path}";

    private void Handle(TcpClient client)
    {
        using var c = client;
        try
        {
            using var s = c.GetStream();
            var head = new StringBuilder();
            for (int b; !head.ToString().EndsWith("\r\n\r\n");) { if ((b = s.ReadByte()) < 0) return; head.Append((char)b); }
            Interlocked.Increment(ref _requests);
            var lines = head.ToString().Split("\r\n");
            var path = lines[0].Split(' ')[1];
            if (path.StartsWith("/redirect/")) { Send(s, $"HTTP/1.1 302 Found\r\nLocation: /{path["/redirect/".Length..]}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"); return; }
            long len = new FileInfo(_file).Length, from = 0, to = len - 1;
            var range = lines.FirstOrDefault(l => l.StartsWith("Range:", StringComparison.OrdinalIgnoreCase));
            bool partial = RangeSupported && range != null;
            if (partial)
            {
                var spec = range!.Split('=')[1].Trim().Split('-');
                from = long.Parse(spec[0]); to = spec[1].Length > 0 ? Math.Min(long.Parse(spec[1]), len - 1) : len - 1;
            }
            Send(s, (partial ? $"HTTP/1.1 206 Partial Content\r\nContent-Range: bytes {from}-{to}/{len}\r\n" : "HTTP/1.1 200 OK\r\n") +
                    $"Content-Length: {to - from + 1}\r\nAccept-Ranges: {(RangeSupported ? "bytes" : "none")}\r\nContent-Type: application/zip\r\nConnection: close\r\n\r\n");
            using var f = File.OpenRead(_file);
            f.Position = from;
            var buf = new byte[1 << 16];
            for (long left = to - from + 1; left > 0;)
            {
                int n = f.Read(buf, 0, (int)Math.Min(buf.Length, left));
                if (n <= 0) break;
                s.Write(buf, 0, n); left -= n; Interlocked.Add(ref _served, n);
            }
        }
        catch (IOException) { /* client closed early (e.g. the Range probe of a server without Range) */ }
    }

    private static void Send(Stream s, string text) { var b = Encoding.ASCII.GetBytes(text); s.Write(b, 0, b.Length); }
    public void Dispose() => _listener.Stop();
}
