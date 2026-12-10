using System.Diagnostics;
using System.Reflection;

namespace SotfPerfInstaller.Core;

public enum Variant { Current, Rollback051 }

public sealed class InstallOptions
{
    public string GameDir { get; set; } = "";
    public Variant Variant { get; set; } = Variant.Current;
    public string? StreamlineSource { get; set; }                    // user-picked local Streamline SDK 2.14.16 zip or folder (optional)
    public bool StreamlineDownload { get; set; } = true;             // official download when the DLLs are not present / not given
    // NVIDIA's license terms must be accepted before NVIDIA files are downloaded: silent mode --accept-nvidia-license, UI: dialog
    public bool NvidiaLicenseAccepted { get; set; }
    public Func<bool>? ConfirmNvidiaDownload { get; set; }           // UI callback (asked only when a download is really needed)
    public bool WantStreamline { get; set; } = true;                 // false when the GPU cannot run DLSS FG (no download then)
    public string? FfxDir { get; set; }                              // optional AMD FSR SDK folder instead of the bundled DLLs
    public string FrameGeneration { get; set; } = "Off";             // Off / DLSSG / FSR
    public string FrameMultiplier { get; set; } = "2";               // 2 / 3 / 4 / auto
    public bool ApplySettings { get; set; }                          // also write generator + multiplier into an existing cfg
    public string ProcessName { get; set; } = GameLocator.GameProcess;   // self-test: its own process name (= "game is running")
    public int FailAfterSteps { get; set; } = -1;                    // self-test: simulated failure after N file operations
}

public sealed class InstallResult
{
    public string Version = "", FrameGeneration = "Off", Streamline = "";
    public bool DlssAvailable;
    public Txt? DlssReason;
    public int Changed, Unchanged, Removed;
}

/// <summary>What is installed now (setup manifest, alpha install.ps1 manifest, the user's 0.6 switcher marker, or bare files).</summary>
public sealed record InstalledInfo(string? Version, string Source, InstallManifest? Manifest, bool SwitcherMarker)
{
    public bool Present => Version != null;
    public bool IsCurrent => Version == KnownBuilds.Current;
    public bool IsRollback => Version == KnownBuilds.Rollback && Source == "setup";
}

/// <summary>Install / update / repair / rollback / uninstall / verify / emergency switch. All game-folder changes go through <see cref="Transaction"/>.</summary>
public sealed class ModInstaller
{
    public const string PatchersRel = @"_Redloader\Patchers", OffSwitch = "SotfPerfOverhaul.Preload.off", LogsDir = "SotfPerfOverhaul.logs";
    public const string SwitcherMarker = "SotfPerfOverhaul.devbuild";
    public const string RunningMessage = "Игра запущена — закройте Sons of the Forest и повторите / the game is running — close Sons of the Forest and retry";
    /// <summary>Mod-named folders, removed when empty (also for older installs whose manifest has no createdDirs).</summary>
    private static readonly string[] OwnDirs = { ThirdParty.SlFolder, ThirdParty.FfxFolder, @"_Redloader\Patchers\SotfPerfOverhaul.licenses", @"Mods\SotfPerfOverhaul.FrameGen" };
    public static string AppVersion => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    private readonly Package? _current, _rollback;
    private readonly Action<string> _log;
    public Action<double>? Progress { get; set; }
    public ModInstaller(Package? current, Package? rollback, Action<string> log) { _current = current; _rollback = rollback; _log = log; }

    // ------------------------------------------------------------------ detection
    public static InstalledInfo Detect(string game)
    {
        InstallManifest? man = null;
        try { man = InstallManifest.TryLoad(game); } catch (InstallerException) { }
        var pre = Path.Combine(game, Package.CorePatcher);
        string? onDisk = null;
        if (File.Exists(pre))
            onDisk = KnownBuilds.ByPreloadHash(Hash.File(pre)) ?? (FileVersionInfo.GetVersionInfo(pre).ProductVersion is { Length: > 0 } pv ? pv + " (?)" : "?");
        var marker = Path.Combine(game, PatchersRel, SwitcherMarker);
        if (File.Exists(marker))
        {
            var first = File.ReadAllText(marker).Split(' ', '\n', '\r').FirstOrDefault(s => s.Length > 0);
            return new(first != null && char.IsDigit(first[0]) ? first : onDisk ?? "0.6.0-dev", "switcher", man, true);
        }
        if (man != null) return new(onDisk != null && !onDisk.EndsWith("?") ? onDisk : man.Version, man.Installer != null ? "setup" : "install.ps1", man, false);
        return onDisk != null ? new(onDisk, "files", null, false) : new(null, "none", null, false);
    }

    // ------------------------------------------------------------------ install / update / repair / rollback
    public InstallResult Install(InstallOptions o)
    {
        var pkg = (o.Variant == Variant.Rollback051 ? _rollback : _current)
            ?? throw new InstallerException("Пакет мода не найден в установщике / mod package missing in the setup", "no-package");
        var game = Path.GetFullPath(o.GameDir);
        Preflight(game, o.ProcessName);
        var before = Detect(game);
        _log($"{(o.Variant == Variant.Rollback051 ? "Откат на / Rolling back to" : "Установка / Installing")} Sons of the Forest Performance Overhaul {pkg.Version} -> {game}" +
             (before.Present ? $" (сейчас / now: {before.Version}, {before.Source})" : ""));
        var staging = Path.Combine(Path.GetTempPath(), "SotfPerfSetup-" + Guid.NewGuid().ToString("N"));
        var result = new InstallResult { Version = pkg.Version };
        try
        {
            var plan = BuildPlan(pkg, game, o, staging, result);   // every check happens here, before the game folder is touched
            var fg = ModConfig.Normalize(o.FrameGeneration);
            if (fg == "DLSSG" && !result.DlssAvailable) { _log("ВНИМАНИЕ / WARNING: NVIDIA DLSS недоступен / unavailable -> frame_generation = Off"); fg = "Off"; }
            if (fg == "FSR" && !plan.Any(p => p.Kind == "fsr")) { _log("ВНИМАНИЕ / WARNING: AMD FSR недоступен в этой версии / not available in this version -> frame_generation = Off"); fg = "Off"; }
            var tx = new Transaction(game, Transaction.NewStamp(), _log, o.FailAfterSteps);
            try
            {
                var man = Apply(tx, game, pkg, plan, before, fg, ModConfig.NormalizeMultiplier(o.FrameMultiplier), o, result);
                tx.Commit(man.Files.Select(f => f.Backup));
                foreach (var d in OwnDirs) Transaction.DeleteEmptyDirs(Path.Combine(game, d));   // e.g. SotfPerfOverhaul.ffx after a rollback to 0.5.1
                result.FrameGeneration = ModConfig.ReadFrameGeneration(game) ?? fg;
                _log($"Готово / Done: {pkg.Version}; изменено / changed {result.Changed}, без изменений / unchanged {result.Unchanged}, удалено старых / old removed {result.Removed}; " +
                     $"NVIDIA DLSS: {(result.DlssAvailable ? "OK" : "недоступен / unavailable")}; frame_generation = {result.FrameGeneration}. " +
                     $"Резервные копии / backups: {tx.JournalRel}");
                return result;
            }
            catch (Exception e)
            {
                _log($"ОШИБКА / ERROR: {e.Message} — откат / rolling back");
                _log(tx.Rollback() ? "Откат выполнен, папка игры в исходном состоянии / rolled back, game folder unchanged"
                                   : "Откат выполнен НЕ полностью / rollback INCOMPLETE — see the messages above");
                if (e is InstallerException) throw;
                throw new InstallerException($"Установка отменена / install aborted: {e.Message}");
            }
        }
        finally { try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { } }
    }

    /// <summary>Repair: same version again — only missing / damaged files are rewritten, Streamline re-acquired if needed.</summary>
    public InstallResult Repair(InstallOptions o)
    {
        var info = Detect(Path.GetFullPath(o.GameDir));
        if (!info.Present) throw new InstallerException("Мод не установлен — нечего восстанавливать / mod not installed — nothing to repair", "not-installed");
        o.Variant = info.IsRollback ? Variant.Rollback051 : Variant.Current;
        o.FrameGeneration = ModConfig.ReadFrameGeneration(o.GameDir) ?? o.FrameGeneration;
        o.ApplySettings = false;
        var problems = Verify(o.GameDir);
        _log(problems.Count == 0 ? "Проверка: файлы в порядке / check: files OK" : "Проверка / check: " + string.Join("; ", problems));
        return Install(o);
    }

    private InstallManifest Apply(Transaction tx, string game, Package pkg, List<PlanItem> plan, InstalledInfo before, string fg, string mul, InstallOptions o, InstallResult r)
    {
        var old = before.Manifest;
        var man = new InstallManifest { Version = pkg.Version, Installer = "SonsOfTheForestPerformanceOverhaul_Setup " + AppVersion, Installed = DateTime.Now, GameDir = game };
        var planned = new HashSet<string>(plan.Select(p => p.Target), StringComparer.OrdinalIgnoreCase);
        ManifestFile? Old(string rel) => old?.Files.FirstOrDefault(f => f.Path.Equals(rel, StringComparison.OrdinalIgnoreCase));

        // 1. files of the previous manifest that are no longer part of the mod (a replaced foreign original comes back)
        foreach (var f in old?.Files ?? new())
        {
            var rel = SafeRel(game, f.Path);
            if (f.IsConfig || planned.Contains(rel)) continue;
            tx.Delete(rel); r.Removed++;
            if (f.Backup != null && File.Exists(tx.Full(SafeRel(game, f.Backup)))) tx.Copy(tx.Full(SafeRel(game, f.Backup)), rel, null);
        }
        // 2. this version's files (identical files are left alone)
        foreach (var it in plan)
        {
            var prev = Old(it.Target);
            if (File.Exists(tx.Full(it.Target)) && Hash.File(tx.Full(it.Target)) == it.Sha256)
            {
                r.Unchanged++;
                man.Files.Add(new ManifestFile { Path = it.Target, Sha256 = it.Sha256, Kind = it.Kind, Backup = prev?.Backup });
                continue;
            }
            var saved = tx.Copy(it.Source, it.Target, it.Sha256);
            var foreign = prev?.Backup ?? (saved != null && prev == null && !KnownBuilds.IsModOwned(it.Target) ? saved : null);
            man.Files.Add(new ManifestFile { Path = it.Target, Sha256 = it.Sha256, Kind = it.Kind, Backup = foreign });
            r.Changed++;
            _log($"  + {it.Target}");
        }
        // 3. leftovers of older versions of this mod: switcher marker, caps cache, dev switches, crash/emergency state, files no longer used
        foreach (var rel in ModFilesOnDisk(game).Where(f => !planned.Contains(f) && !KeepOnUpdate(f)))
        {
            tx.Delete(rel); r.Removed++;
            _log($"  - {rel}");
        }
        // 4. the user's settings
        var cfg = ModConfig.RelPath;
        if (File.Exists(tx.Full(cfg)))
        {
            man.ConfigBackup = tx.Snapshot(cfg);
            var text = File.ReadAllText(tx.Full(cfg));
            var updated = o.ApplySettings ? ModConfig.WithSettings(text, fg, mul) : text;
            var cfgGen = ModConfig.Read(updated, "frame_generation") is { } g ? ModConfig.Normalize(g) : "Off";
            if ((cfgGen == "FSR" && !plan.Any(p => p.Kind == "fsr")) || (cfgGen == "DLSSG" && !r.DlssAvailable))
            {
                updated = ModConfig.WithSettings(updated, "Off", ModConfig.Read(updated, "frame_multiplier") ?? "2");
                _log(cfgGen == "FSR" ? "  cfg: FSR -> Off (в этой версии нет AMD FSR / no AMD FSR in this version)"
                                     : "  cfg: DLSSG -> Off (NVIDIA DLSS недоступен / unavailable)");
            }
            if (updated != text) tx.WriteText(cfg, updated);
            if (old?.Files.Any(f => f.IsConfig) == true || before.Present) man.Files.Add(new ManifestFile { Path = cfg, Kind = "config" });
            _log($"  {cfg}: сохранён / kept (frame_generation = {ModConfig.Read(updated, "frame_generation") ?? "?"}, frame_multiplier = {ModConfig.Read(updated, "frame_multiplier") ?? "?"}); копия / copy: {man.ConfigBackup}");
        }
        else
        {
            tx.WriteText(cfg, ModConfig.DefaultText(fg, mul));
            man.Files.Add(new ManifestFile { Path = cfg, Kind = "config" });
            _log($"  + {cfg} (frame_generation = \"{fg}\", frame_multiplier = {mul})");
        }
        man.CreatedDirs = (old?.CreatedDirs ?? new()).Concat(tx.CreatedDirs).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        tx.WriteText(InstallManifest.RelPath, man.ToJson());
        return man;
    }

    /// <summary>Files of any version of this mod that are on disk now (relative paths).</summary>
    public static List<string> ModFilesOnDisk(string game)
    {
        var list = new List<string>();
        void Add(string full) => list.Add(Path.GetRelativePath(game, full));
        var patchers = Path.Combine(game, PatchersRel);
        if (Directory.Exists(patchers))
        {
            foreach (var f in Directory.GetFiles(patchers, "SotfPerfOverhaul.*")) Add(f);
            foreach (var d in Directory.GetDirectories(patchers, "SotfPerfOverhaul.*")) foreach (var f in Directory.GetFiles(d, "*", SearchOption.AllDirectories)) Add(f);
        }
        var mods = Path.Combine(game, "Mods");
        if (Directory.Exists(mods))
        {
            foreach (var f in Directory.GetFiles(mods, "SotfPerfOverhaul.FrameGen*")) Add(f);
            foreach (var d in Directory.GetDirectories(mods, "SotfPerfOverhaul.FrameGen*")) foreach (var f in Directory.GetFiles(d, "*", SearchOption.AllDirectories)) Add(f);
        }
        return list;
    }

    private static bool KeepOnUpdate(string rel) =>
        rel.Equals(InstallManifest.RelPath, StringComparison.OrdinalIgnoreCase) ||
        rel.StartsWith(Path.Combine(PatchersRel, LogsDir) + "\\", StringComparison.OrdinalIgnoreCase);   // logs: evidence, removed only by uninstall

    private List<PlanItem> BuildPlan(Package pkg, string game, InstallOptions o, string staging, InstallResult r)
    {
        var plan = new List<PlanItem>();
        var sums = pkg.VerifyPayload(_log);   // SHA256SUMS.txt of the embedded package: refuse a damaged package
        foreach (var (full, rel) in pkg.PayloadFiles())
        {
            if (!rel.StartsWith(PatchersRel + "\\", StringComparison.OrdinalIgnoreCase) && !rel.StartsWith("Mods\\", StringComparison.OrdinalIgnoreCase))
                throw new InstallerException($"Недопустимый файл в пакете / payload may only contain _Redloader\\Patchers\\ and Mods\\ files: {rel}");
            if (ThirdParty.IsNvidiaBinary(rel))
                throw new InstallerException($"Библиотеки NVIDIA не должны входить в пакет / NVIDIA binaries must not be bundled (NVIDIA RTX SDK license): {rel}");
            bool ffx = ThirdParty.IsFfxFile(rel);
            if (ffx) ThirdParty.CheckBundledFsr(full, rel, sums[rel]);   // bundled AMD DLLs: pinned SHA-256 + AMD signature
            plan.Add(new PlanItem(full, rel, ffx ? "fsr" : "payload", sums[rel]));
        }
        if (!string.IsNullOrWhiteSpace(o.FfxDir) && o.Variant == Variant.Current)
        {
            var fsr = ThirdParty.VerifyFsr(o.FfxDir.Trim(), _log);
            plan.RemoveAll(p => fsr.Any(f => f.Target.Equals(p.Target, StringComparison.OrdinalIgnoreCase)));
            plan.AddRange(fsr);
        }
        var sl = AcquireStreamline(game, o, staging, r);
        plan.AddRange(sl);
        return plan;
    }

    /// <summary>
    /// NVIDIA Streamline 2.14.16 runtime DLLs, never bundled: 1) already installed and valid -> kept; 2) the user's local SDK zip/folder;
    /// 3) official download (HTTP Range); otherwise DLSS is unavailable with the reason (the install itself continues, AMD FSR unaffected).
    /// </summary>
    private List<PlanItem> AcquireStreamline(string game, InstallOptions o, string staging, InstallResult r)
    {
        var reasons = new List<Txt>();
        var installed = Path.Combine(game, ThirdParty.SlFolder);
        if (ThirdParty.StreamlineFiles.All(n => File.Exists(Path.Combine(installed, n))))
        {
            var copy = Path.Combine(staging, "sl-installed");   // copied: the update may move the old files away before copying
            Directory.CreateDirectory(copy);
            foreach (var n in ThirdParty.StreamlineFiles) File.Copy(Path.Combine(installed, n), Path.Combine(copy, n));
            try { var items = ThirdParty.VerifyStreamline(copy, _log); return Ok(items, "установлены, проверены / installed, verified"); }
            catch (InstallerException e) { reasons.Add(new("установленные DLL не прошли проверку: " + e.Message, "installed DLLs failed the check: " + e.Message)); _log("Streamline: " + e.Message); }
        }
        else if (Directory.Exists(installed)) reasons.Add(new("установлены не все DLL", "installed DLLs incomplete"));
        if (!o.WantStreamline && string.IsNullOrWhiteSpace(o.StreamlineSource))
            return None(new("не загружается: видеокарта не поддерживает DLSS Frame Generation", "not downloaded: the GPU does not support DLSS Frame Generation"));
        if (!string.IsNullOrWhiteSpace(o.StreamlineSource))
        {
            try { return Ok(StreamlineSdk.FromLocal(o.StreamlineSource.Trim(), staging, _log), "из локального SDK / from the local SDK"); }
            catch (Exception e) { var t = Downloads.Describe(e); reasons.Add(new("локальный SDK: " + t.Ru, "local SDK: " + t.En)); _log("Streamline: " + t.En); }
        }
        if (o.StreamlineDownload && !o.NvidiaLicenseAccepted && !(o.ConfirmNvidiaDownload?.Invoke() ?? false))
        {
            reasons.Add(new("условия лицензии NVIDIA не приняты — ничего не загружено", "NVIDIA license terms not accepted - nothing downloaded"));
            _log("Streamline: " + ThirdParty.NvidiaLicenseNotice.En + " -> NOT accepted (silent mode: add --accept-nvidia-license).");
        }
        else if (o.StreamlineDownload)
        {
            _log("Streamline: " + ThirdParty.NvidiaLicenseNotice.Ru + " -> принято / accepted.");
            var d = Downloads.FetchStreamline(staging, _log, Progress);
            if (d.Ok) return Ok(d.Items, d.UsedRange ? $"загружены с GitHub (частично, {d.Bytes / 1048576.0:F1} MB) / downloaded from GitHub (partial, {d.Bytes / 1048576.0:F1} MB)"
                                                     : "загружены с GitHub (полный архив) / downloaded from GitHub (full archive)");
            reasons.Add(new("загрузка: " + d.Reason.Ru, "download: " + d.Reason.En));
            _log("Streamline: " + d.Reason.Ru + " / " + d.Reason.En);
        }
        if (reasons.Count == 0) reasons.Add(new("нет источника", "no source"));
        return None(new($"NVIDIA DLSS недоступен: {string.Join("; ", reasons.Select(x => x.Ru))}. AMD FSR можно использовать; «Восстановить» повторит попытку позже.",
                        $"NVIDIA DLSS unavailable: {string.Join("; ", reasons.Select(x => x.En))}. AMD FSR can be used; \"Repair\" retries later."));

        List<PlanItem> Ok(List<PlanItem> items, string how) { r.DlssAvailable = true; r.Streamline = how; _log("Streamline 2.14.16: " + how); return items; }
        List<PlanItem> None(Txt reason) { r.DlssAvailable = false; r.DlssReason = reason; r.Streamline = reason.En; _log("Streamline: " + reason.Ru + " / " + reason.En); return new(); }
    }

    // ------------------------------------------------------------------ uninstall
    public void Uninstall(string gameDir, string? processName = null)
    {
        var game = Path.GetFullPath(gameDir);
        if (GameLocator.IsRunning(processName)) throw new InstallerException(RunningMessage, "game-running");
        var info = Detect(game);
        var man = info.Manifest;
        if (!info.Present && man == null)
            throw new InstallerException("Мод не установлен / mod not installed", "not-installed");
        CheckWritable(game);
        _log($"Удаление / Uninstalling Sons of the Forest Performance Overhaul {info.Version} ({info.Source}) <- {game}");
        var errors = new List<string>();
        int removed = 0, restored = 0;
        foreach (var f in man?.Files ?? new())
            try
            {
                var p = Path.Combine(game, SafeRel(game, f.Path));
                if (File.Exists(p))
                {
                    if (!string.IsNullOrEmpty(f.Sha256) && Hash.File(p) != f.Sha256) _log($"  ! {f.Path}: изменён после установки / modified since install");
                    File.Delete(p); removed++; _log($"  - {f.Path}");
                }
                if (f.Backup == null) continue;
                var b = Path.Combine(game, SafeRel(game, f.Backup));
                if (!File.Exists(b)) throw new IOException($"нет резервной копии / backup missing: {f.Backup}");
                File.Copy(b, p, true); restored++; _log($"  * {f.Path} (оригинал восстановлен / original restored)");
            }
            catch (Exception e) { errors.Add($"{f.Path}: {e.Message}"); }
        // everything else of this mod: state files, markers, caps cache, logs, leftovers of older versions (never RedLoader / other mods)
        bool cfgIsMods = man == null || man.Files.Any(f => f.IsConfig);   // a cfg the user had before the first install is kept
        foreach (var rel in ModFilesOnDisk(game).Concat(cfgIsMods && File.Exists(Path.Combine(game, ModConfig.RelPath)) ? new[] { ModConfig.RelPath } : Array.Empty<string>()))
            try { File.Delete(Path.Combine(game, rel)); removed++; _log($"  - {rel}"); }
            catch (Exception e) { errors.Add($"{rel}: {e.Message}"); }
        foreach (var d in OwnDirs.Append(Path.Combine(PatchersRel, LogsDir)))   // the mod's own folders (incl. empty sub-folders)
            try { Transaction.DeleteEmptyDirs(Path.Combine(game, d)); } catch (Exception e) { errors.Add($"{d}: {e.Message}"); }
        foreach (var d in (man?.CreatedDirs ?? new()).OrderByDescending(d => d.Length))   // folders the setup created: only if empty
            try { var p = Path.Combine(game, SafeRel(game, d)); if (Directory.Exists(p) && !Directory.EnumerateFileSystemEntries(p).Any()) Directory.Delete(p); }
            catch (Exception e) { errors.Add($"{d}: {e.Message}"); }
        if (errors.Count > 0)
        {
            foreach (var e in errors) _log("  ОШИБКА / ERROR: " + e);
            throw new InstallerException("Удаление не завершено; резервные копии сохранены — закройте программы, использующие файлы, и повторите / " +
                                         "uninstall incomplete; backups kept — close programs using the files and run Uninstall again");
        }
        var backups = Path.Combine(game, Transaction.BackupRoot);   // the mod's backups go; RedLoader's (redloader-*) stay
        if (Directory.Exists(backups))
            foreach (var d in Directory.GetDirectories(backups).Where(d => !Path.GetFileName(d).StartsWith(Transaction.RedLoaderPrefix, StringComparison.OrdinalIgnoreCase)))
                Directory.Delete(d, true);
        Transaction.DeleteEmptyDirs(backups);
        _log($"Готово / Done: удалено / removed {removed}, восстановлено оригиналов / originals restored {restored}. RedLoader, другие моды, " +
             "локализация, настройки графики и сохранения не тронуты / RedLoader, other mods, localization, graphics settings and saves untouched.");
    }

    // ------------------------------------------------------------------ verify / emergency switch / setting
    public sealed record VerifyReport(int Ok, List<string> Missing, List<string> Corrupt);

    public static VerifyReport VerifyDetailed(string game)
    {
        var man = InstallManifest.TryLoad(game);
        var r = new VerifyReport(0, new(), new());
        if (man == null) return r;
        int ok = 0;
        foreach (var f in man.Files)
        {
            var p = Path.Combine(game, f.Path);
            if (!File.Exists(p)) r.Missing.Add(f.Path);
            else if (!string.IsNullOrEmpty(f.Sha256) && Hash.File(p) != f.Sha256) r.Corrupt.Add(f.Path);
            else ok++;
        }
        return r with { Ok = ok };
    }

    /// <summary>Problems of the current installation (empty list = every manifest file present with its recorded SHA-256).</summary>
    public static List<string> Verify(string game)
    {
        if (InstallManifest.TryLoad(game) == null) return new() { "нет манифеста установки / no install manifest" };
        var r = VerifyDetailed(game);
        return r.Missing.Select(m => "нет файла / missing: " + m).Concat(r.Corrupt.Select(c => "изменён / modified: " + c)).ToList();
    }

    public static string OffPath(string game) => Path.Combine(game, PatchersRel, OffSwitch);
    public static bool IsEmergencyDisabled(string game) => File.Exists(OffPath(game));

    /// <summary>As disable_emergency.ps1: the patcher installs no hooks at all at the next game start; frame_generation = Off.</summary>
    public void EmergencyDisable(string game)
    {
        if (!Directory.Exists(Path.Combine(game, PatchersRel))) throw new InstallerException($"Нет папки / folder missing: {Path.Combine(game, PatchersRel)}");
        File.WriteAllBytes(OffPath(game), Array.Empty<byte>());
        bool cfg = ModConfig.SetFrameGeneration(game, "Off");
        _log($"Мод аварийно отключён / mod emergency-disabled: {PatchersRel}\\{OffSwitch}{(cfg ? ", frame_generation = Off" : "")}. " +
             "Следующий запуск игры — без хуков / next game start: no hooks.");
    }

    public void EmergencyEnable(string game)
    {
        if (File.Exists(OffPath(game))) File.Delete(OffPath(game));
        _log($"Мод снова включён / mod re-enabled ({OffSwitch} удалён / removed). Генерация кадров / frame generation: {ModConfig.ReadFrameGeneration(game) ?? "Off"}.");
    }

    /// <summary>Writes frame_generation + frame_multiplier into the cfg, keeping every other line.</summary>
    public void SaveSettings(string game, string mode, string multiplier)
    {
        mode = ModConfig.Normalize(mode); multiplier = ModConfig.NormalizeMultiplier(multiplier);
        if (!ModConfig.SetSettings(game, mode, multiplier))
        {
            var man = InstallManifest.TryLoad(game) ?? throw new InstallerException("Мод не установлен — выбор применится при установке / mod not installed — the choice is applied on install", "not-installed");
            Directory.CreateDirectory(Path.Combine(game, "UserData"));
            File.WriteAllText(Path.Combine(game, ModConfig.RelPath), ModConfig.DefaultText(mode, multiplier), ModConfig.Utf8);
            man.Files.Add(new ManifestFile { Path = ModConfig.RelPath, Kind = "config" });
            File.WriteAllText(Path.Combine(game, InstallManifest.RelPath), man.ToJson(), ModConfig.Utf8);
        }
        _log($"{ModConfig.RelPath}: frame_generation = \"{mode}\", frame_multiplier = {multiplier} (действует со следующего запуска игры / applies from the next game start)");
    }

    // ------------------------------------------------------------------ checks
    private void Preflight(string game, string processName)
    {
        if (!Directory.Exists(game)) throw new InstallerException($"Папка не найдена / folder not found: {game}", "no-folder");
        var c = GameLocator.Check(game);
        if (!c.IsSotf) throw new InstallerException($"Нет {GameLocator.ExeName} — это не папка Sons of the Forest / not a Sons of the Forest folder: {game}", "not-sotf");
        if (c.RedLoader == RedLoaderState.Missing)
            throw new InstallerException($"RedLoader не установлен / RedLoader not installed ({GameLocator.RedLoaderDll}). Установите RedLoader {RedLoaderSetup.Version} (кнопка «Установить RedLoader») / " +
                                         $"install RedLoader {RedLoaderSetup.Version} first (\"Install RedLoader\").", "redloader-missing");
        if (c.RedLoader == RedLoaderState.WrongVersion) throw new InstallerException(c.RedLoaderText, "redloader-other");
        _log(c.RedLoaderText);
        if (GameLocator.IsRunning(processName)) throw new InstallerException(RunningMessage, "game-running");
        CheckWritable(game);
    }

    public static void CheckWritable(string game)
    {
        var probe = Path.Combine(game, $".sotfperf-write-test-{Guid.NewGuid():N}");
        try { File.WriteAllText(probe, ""); File.Delete(probe); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            throw new InstallerException($"Нет прав на запись в папку игры / no write access to the game folder ({e.Message}). " +
                                         "Перезапустите установщик от имени администратора / restart the setup as administrator.", "not-writable");
        }
    }

    /// <summary>A manifest / archive path, guaranteed to stay inside the game folder (a damaged/edited manifest cannot reach anything else).</summary>
    public static string SafeRel(string game, string rel)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(game)) + "\\";
        var full = Path.GetFullPath(Path.Combine(root, rel));
        if (Path.IsPathRooted(rel) || !full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InstallerException($"Путь вне папки игры / path outside the game folder: {rel}");
        return Path.GetRelativePath(root, full);
    }
}
