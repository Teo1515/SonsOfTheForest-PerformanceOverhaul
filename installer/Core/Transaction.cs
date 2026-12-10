namespace SotfPerfInstaller.Core;

/// <summary>
/// File changes inside the game folder with an undo journal. Every replaced or deleted file is first MOVED into the journal folder
/// &lt;Game&gt;\SotfPerfOverhaul.backup\&lt;stamp&gt;\ (configs are COPIED there with <see cref="Snapshot"/>), so <see cref="Rollback"/> can put
/// everything back exactly. After <see cref="Commit"/> the journal stays as the backup of every overwritten file; older mod backups are
/// pruned (RedLoader backups "redloader-*" are never pruned).
/// </summary>
public sealed class Transaction
{
    public const string BackupRoot = "SotfPerfOverhaul.backup";   // game root: RedLoader never scans it (Patchers\ and Mods\ are scanned)
    public const string RedLoaderPrefix = "redloader-";
    private readonly string _game, _journal;
    private readonly Action<string> _log;
    private readonly List<Action> _undo = new();
    private readonly int _failAfter;
    private int _steps;
    public List<string> CreatedDirs { get; } = new();
    public string JournalRel => _journal;

    public Transaction(string game, string stamp, Action<string> log, int failAfterSteps = -1)
    {
        _game = game; _log = log; _failAfter = failAfterSteps;
        var j = Path.Combine(BackupRoot, stamp);
        for (int n = 2; Directory.Exists(Full(j)); n++) j = Path.Combine(BackupRoot, $"{stamp}-{n}");
        _journal = j;
    }

    public static string NewStamp() => DateTime.Now.ToString("yyyyMMdd-HHmmss");
    public string Full(string rel) => Path.Combine(_game, rel);

    /// <summary>Places a file (written by <paramref name="write"/> to a temp path, then moved in). Returns the journal path of the file it replaced.</summary>
    public string? Place(string rel, Action<string> write, string? expectSha = null)
    {
        Step();
        var dst = Full(rel); var tmp = dst + ".sotfperf-tmp";
        EnsureDirectory(Path.GetDirectoryName(rel) ?? "");   // before our undo entry: folders are removed after the file
        string? saved = null; bool placed = false;
        _undo.Add(() => { Del(tmp); if (placed) Del(dst); if (saved != null) File.Move(Full(saved), dst, true); });
        if (File.Exists(dst)) saved = Save(rel);
        write(tmp);
        placed = true;
        File.Move(tmp, dst);
        if (expectSha != null && Hash.File(dst) != expectSha) throw new IOException($"Проверка копии не прошла / copy verification failed: {rel}");
        return saved;
    }

    public string? Copy(string src, string rel, string? sha) => Place(rel, tmp => File.Copy(src, tmp, true), sha);
    public string? WriteText(string rel, string text) => Place(rel, tmp => File.WriteAllText(tmp, text, ModConfig.Utf8));

    public void Delete(string rel)
    {
        if (!File.Exists(Full(rel))) return;
        Step();
        string? saved = null;
        _undo.Add(() => { if (saved != null) File.Move(Full(saved), Full(rel), true); });
        saved = Save(rel);
    }

    /// <summary>Copies a file into the journal without changing it (backup of a config that is kept). Returns the journal path.</summary>
    public string? Snapshot(string rel)
    {
        if (!File.Exists(Full(rel))) return null;
        var j = JournalPath(rel);
        Directory.CreateDirectory(Path.GetDirectoryName(Full(j))!);
        File.Copy(Full(rel), Full(j));
        return j;
    }

    /// <summary>Creates missing folders one level at a time (each one recorded, undone deepest first).</summary>
    public void EnsureDirectory(string rel)
    {
        if (rel.Length == 0 || Directory.Exists(Full(rel))) return;
        EnsureDirectory(Path.GetDirectoryName(rel) ?? "");
        Directory.CreateDirectory(Full(rel));
        CreatedDirs.Add(rel);
        _undo.Add(() => { if (Directory.Exists(Full(rel)) && !Directory.EnumerateFileSystemEntries(Full(rel)).Any()) Directory.Delete(Full(rel)); });
    }

    private string JournalPath(string rel)
    {
        var j = Path.Combine(_journal, rel);
        for (int n = 1; File.Exists(Full(j)); n++) j = Path.Combine(_journal, rel + "." + n);
        return j;
    }

    /// <summary>Moves a game file into the journal; returns its journal path (relative to the game folder).</summary>
    private string Save(string rel)
    {
        var j = JournalPath(rel);
        Directory.CreateDirectory(Path.GetDirectoryName(Full(j))!);
        File.Move(Full(rel), Full(j));
        return j;
    }

    private void Step()
    {
        if (_failAfter >= 0 && ++_steps > _failAfter) throw new IOException($"simulated failure after {_failAfter} steps (self-test)");
    }

    /// <summary>
    /// Success: this journal is kept as the backup of every overwritten file. Other mod backups are pruned to the newest
    /// <paramref name="keepStamps"/> folders, except files listed in <paramref name="keepRefs"/> (originals still referenced by the manifest).
    /// </summary>
    public void Commit(IEnumerable<string?> keepRefs, int keepStamps = 3)
    {
        _undo.Clear();
        var root = Full(BackupRoot);
        if (!Directory.Exists(root)) return;
        var keep = new HashSet<string>(keepRefs.Where(b => b != null).Select(b => Path.GetFullPath(Full(b!))), StringComparer.OrdinalIgnoreCase);
        var own = Path.GetFullPath(Full(_journal));
        if (keepStamps <= 0) { DeleteEmptyDirs(root); return; }   // e.g. RedLoader install: never prunes the mod's backups
        var others = Directory.GetDirectories(root)
            .Where(d => !Path.GetFileName(d).StartsWith(RedLoaderPrefix, StringComparison.OrdinalIgnoreCase) && !Path.GetFullPath(d).Equals(own, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal).Skip(Math.Max(0, keepStamps - 1));
        foreach (var dir in others)
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                if (!keep.Contains(Path.GetFullPath(f))) try { File.Delete(f); } catch (Exception e) { _log($"  (не удалено / not deleted {f}: {e.Message})"); }
        DeleteEmptyDirs(root);
    }

    /// <summary>Undoes every change in reverse order. Returns false if something could not be restored (journal is then kept).</summary>
    public bool Rollback()
    {
        bool ok = true;
        for (int i = _undo.Count - 1; i >= 0; i--)
            try { _undo[i](); } catch (Exception e) { ok = false; _log($"  ОТКАТ: ошибка / ROLLBACK step failed: {e.Message}"); }
        _undo.Clear();
        if (ok)
        {
            try { if (Directory.Exists(Full(_journal))) Directory.Delete(Full(_journal), true); } catch { }   // only snapshot copies are left
            DeleteEmptyDirs(Full(BackupRoot));
        }
        else _log($"  Сохранённые файлы оставлены в / saved files kept in: {Full(_journal)}");
        return ok;
    }

    public static void DeleteEmptyDirs(string dir)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var d in Directory.GetDirectories(dir)) DeleteEmptyDirs(d);
        if (!Directory.EnumerateFileSystemEntries(dir).Any()) try { Directory.Delete(dir); } catch { }
    }

    private static void Del(string p) { if (File.Exists(p)) File.Delete(p); }
}
