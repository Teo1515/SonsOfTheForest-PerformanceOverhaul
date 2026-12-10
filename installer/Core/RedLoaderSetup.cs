using System.IO.Compression;

namespace SotfPerfInstaller.Core;

/// <summary>
/// RedLoader 0.8.6 (LGPL-2.1, github.com/ToniMacaroni/RedLoader): installs the official, unmodified release zip into the game root when
/// it is missing. Files it overwrites are backed up in &lt;Game&gt;\SotfPerfOverhaul.backup\redloader-&lt;stamp&gt;\ (never pruned).
/// RedLoader is never uninstalled by this setup (other mods use it) and a different installed version is never replaced unless the
/// caller passes allowReplace (the UI asks; the silent mode refuses).
/// </summary>
public static class RedLoaderSetup
{
    public const string Version = "0.8.6";
    private static readonly string[] AllowedTop = { "version.dll", "doorstop_config.ini", "_Redloader/", "Mods/" };
    public static readonly Txt FirstStartNote = new(
        "Первый запуск игры после установки RedLoader идёт заметно дольше (RedLoader один раз готовит сборки игры, до нескольких минут) — это нормально.",
        "The first game start after installing RedLoader takes noticeably longer (RedLoader prepares the game assemblies once, up to several minutes) — this is normal.");

    /// <summary>Returns false if a compatible RedLoader (0.8.x) is already installed (nothing done).</summary>
    public static bool Install(string gameDir, string zipPath, bool allowReplace, Action<string> log, string? processName = null)
    {
        var game = Path.GetFullPath(gameDir);
        if (!File.Exists(Path.Combine(game, GameLocator.ExeName)))
            throw new InstallerException($"Нет {GameLocator.ExeName} — это не папка Sons of the Forest / not a Sons of the Forest folder: {game}", "not-sotf");
        if (GameLocator.IsRunning(processName)) throw new InstallerException(ModInstaller.RunningMessage, "game-running");
        var c = GameLocator.Check(game);
        if (c.RedLoader == RedLoaderState.Ok) { log($"RedLoader {c.RedLoaderVersion} уже установлен / already installed"); return false; }
        if (c.RedLoader != RedLoaderState.Missing && !allowReplace)
            throw new InstallerException($"Установлен другой RedLoader ({c.RedLoaderVersion ?? "версия неизвестна / unknown version"}) — без явного подтверждения он не заменяется / " +
                                         "a different RedLoader is installed — it is not replaced without explicit confirmation", "redloader-other");
        if (Hash.File(zipPath) != Downloads.RedLoaderZipSha256)
            throw new InstallerException($"Это не официальный архив RedLoader {Version} (SHA-256 не совпадает) / not the official RedLoader {Version} release zip (SHA-256 mismatch): {zipPath}", "redloader-zip");
        ModInstaller.CheckWritable(game);
        log($"RedLoader {Version}: установка в / installing into {game}");
        using var zip = ZipFile.OpenRead(zipPath);
        var tx = new Transaction(game, Transaction.RedLoaderPrefix + Transaction.NewStamp(), log);
        try
        {
            int written = 0, same = 0;
            foreach (var e in zip.Entries)
            {
                var name = e.FullName.Replace('\\', '/');
                if (!AllowedTop.Any(a => a.EndsWith("/") ? name.StartsWith(a, StringComparison.OrdinalIgnoreCase) : name.Equals(a, StringComparison.OrdinalIgnoreCase)))
                    throw new InstallerException($"Неожиданный файл в архиве RedLoader / unexpected entry in the RedLoader zip: {name}");
                var rel = ModInstaller.SafeRel(game, name.TrimEnd('/').Replace('/', '\\'));
                if (name.EndsWith("/")) { tx.EnsureDirectory(rel); continue; }
                var dst = tx.Full(rel);
                if (File.Exists(dst) && new FileInfo(dst).Length == e.Length && SameContent(e, dst)) { same++; continue; }
                var backup = tx.Place(rel, tmp => e.ExtractToFile(tmp, true));
                if (backup != null) log($"  прежний файл сохранён / previous file saved: {rel} -> {backup}");
                written++;
            }
            tx.Commit(Array.Empty<string?>(), keepStamps: 0);
            log($"RedLoader {Version} установлен / installed: {written} файлов / files{(same > 0 ? $" ({same} уже совпадали / already identical)" : "")}. " +
                "Лицензия / license: LGPL-2.1, github.com/ToniMacaroni/RedLoader");
            log(FirstStartNote.Ru + " / " + FirstStartNote.En);
            return true;
        }
        catch (Exception e)
        {
            log($"ОШИБКА / ERROR: {e.Message} — откат / rolling back");
            tx.Rollback();
            if (e is InstallerException) throw;
            throw new InstallerException($"Установка RedLoader отменена / RedLoader install aborted: {e.Message}");
        }
    }

    private static bool SameContent(ZipArchiveEntry e, string file)
    {
        using var a = e.Open();
        using var b = File.OpenRead(file);
        using var sa = System.Security.Cryptography.SHA256.Create();
        using var sb = System.Security.Cryptography.SHA256.Create();
        return sa.ComputeHash(a).AsSpan().SequenceEqual(sb.ComputeHash(b));
    }
}
