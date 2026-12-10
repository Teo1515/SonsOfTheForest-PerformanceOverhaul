using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SotfPerfInstaller.Core;

/// <summary>User-facing error: shown as-is in the UI / self-test log.</summary>
public sealed class InstallerException : Exception
{
    public InstallerException(string m, string? code = null) : base(m) { Code = code; }
    /// <summary>Machine-readable reason for the UI / silent mode: redloader-missing, redloader-other, not-writable, game-running, ...</summary>
    public string? Code { get; }
}

/// <summary>One file the installer will place into the game folder.</summary>
public sealed record PlanItem(string Source, string Target, string Kind, string Sha256);

public static class Hash
{
    public static string File(string path)
    {
        using var s = System.IO.File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(s)).ToLowerInvariant();
    }

    /// <summary>sha256sum format "&lt;hex&gt; *path". Keys: relative path with '\' and without a leading ".\" (or the file name only).</summary>
    public static Dictionary<string, string> ParseSums(string text, bool fileNameOnly)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(text, @"^([0-9a-fA-F]{64})\s+\*?(.+?)\s*$", RegexOptions.Multiline))
        {
            var p = m.Groups[2].Value.Replace('/', '\\');
            while (p.StartsWith(".\\")) p = p[2..];
            d[fileNameOnly ? Path.GetFileName(p) : p] = m.Groups[1].Value.ToLowerInvariant();
        }
        return d;
    }

    /// <summary>A pinned list compiled into the EXE (payload_meta\*.sha256): file name -> SHA-256.</summary>
    public static Dictionary<string, string> Embedded(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InstallerException($"internal: resource {name} missing");
        return ParseSums(new StreamReader(s).ReadToEnd(), fileNameOnly: true);
    }
}

/// <summary>
/// The mod package next to the EXE: payload\ has the same relative layout as the game folder (= the alpha package "files\"),
/// SHA256SUMS.txt lists every package file ("&lt;hex&gt; *./payload/...", written by make_package.ps1).
/// </summary>
public sealed class Package
{
    public const string CorePatcher = @"_Redloader\Patchers\SotfPerfOverhaul.Preload.dll", SumsFile = "SHA256SUMS.txt";
    public string Root { get; }
    public string PayloadDir => Path.Combine(Root, "payload");
    public string Version { get; }

    private Package(string root, string version) { Root = root; Version = version; }

    public static Package Load(string root)
    {
        root = Path.GetFullPath(root);
        if (!File.Exists(Path.Combine(root, "payload", CorePatcher)))
            throw new InstallerException($"Пакет мода не найден / mod package not found: {Path.Combine(root, "payload", CorePatcher)}");
        return new Package(root, ReadVersion(root));
    }

    /// <summary>Version: VERSION.txt next to payload\, else Mods\SotfPerfOverhaul.FrameGen\manifest.json "version", else "unknown".</summary>
    private static string ReadVersion(string root)
    {
        try
        {
            var vt = Path.Combine(root, "VERSION.txt");
            if (File.Exists(vt)) return File.ReadAllText(vt).Trim();
            var mf = Path.Combine(root, "payload", "Mods", "SotfPerfOverhaul.FrameGen", "manifest.json");
            if (File.Exists(mf) && JsonDocument.Parse(File.ReadAllText(mf)).RootElement.TryGetProperty("version", out var v)) return v.GetString() ?? "unknown";
        }
        catch { }
        return "unknown";
    }

    public IEnumerable<(string Full, string Rel)> PayloadFiles() =>
        Directory.EnumerateFiles(PayloadDir, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Select(f => (f, Path.GetRelativePath(PayloadDir, f)));

    /// <summary>
    /// Every payload file must be listed in SHA256SUMS.txt with the same SHA-256 and every listed payload file must exist.
    /// Returns payload-relative path -> SHA-256. Throws (nothing installed) on any difference.
    /// </summary>
    public Dictionary<string, string> VerifyPayload(Action<string> log)
    {
        var sumsPath = Path.Combine(Root, SumsFile);
        if (!File.Exists(sumsPath))
            throw new InstallerException($"Нет {SumsFile} рядом с EXE — пакет неполный / {SumsFile} missing next to the EXE — incomplete package");
        var sums = Hash.ParseSums(File.ReadAllText(sumsPath), fileNameOnly: false);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (full, rel) in PayloadFiles())
        {
            if (!sums.TryGetValue(Path.Combine("payload", rel), out var want))
                throw new InstallerException($"Файл не указан в {SumsFile} / not listed in {SumsFile}: payload\\{rel}");
            var sha = Hash.File(full);
            if (sha != want)
                throw new InstallerException($"SHA-256 не совпадает с {SumsFile} — пакет повреждён или изменён / SHA-256 differs from {SumsFile} — package damaged or modified: payload\\{rel}");
            result[rel] = sha;
        }
        var missing = sums.Keys.Where(k => k.StartsWith("payload\\", StringComparison.OrdinalIgnoreCase) && !result.ContainsKey(k[8..])).ToList();
        if (missing.Count > 0) throw new InstallerException($"Нет файлов пакета / package files missing: {string.Join(", ", missing)}");
        log($"{SumsFile}: {result.Count} файлов пакета проверено / payload files verified");
        return result;
    }
}

/// <summary>Third-party runtime DLLs: verified (pinned SHA-256 + Authenticode publisher) before anything is copied into the game.</summary>
public static class ThirdParty
{
    public const string SlFolder = @"_Redloader\Patchers\SotfPerfOverhaul.sl", FfxFolder = @"_Redloader\Patchers\SotfPerfOverhaul.ffx";
    public const string NvidiaSigner = "NVIDIA Corporation", AmdSigner = "Advanced Micro Devices";
    public const string StreamlineVersion = "2.14.16", FsrSdkVersion = "2.4.0";
    public static readonly string[] StreamlineFiles = { "sl.interposer.dll", "sl.common.dll", "sl.dlss_g.dll", "sl.reflex.dll", "sl.pcl.dll", "nvngx_dlssg.dll" };
    public static readonly string[] FsrFiles = { "amd_fidelityfx_loader_dx12.dll", "amd_fidelityfx_framegeneration_dx12.dll" };
    // pinned lists: payload_meta\*.sha256, compiled into the EXE (see SotfPerfInstaller.csproj)
    public static Dictionary<string, string> StreamlineHashes() => Hash.Embedded("nvidia_streamline_2.14.16.sha256");
    public static Dictionary<string, string> FsrHashes() => Hash.Embedded("amd_fsr_sdk_2.4.0.sha256");
    private static readonly string SlHint = $"Нужен / required: NVIDIA Streamline SDK {StreamlineVersion} (github.com/NVIDIA-RTX/Streamline, release v{StreamlineVersion}).";

    /// <summary>Shown before NVIDIA files are downloaded (UI dialog / silent-mode log). The license texts are installed with the mod
    /// (SotfPerfOverhaul.licenses) and shown by the setup's "Licenses" button.</summary>
    public static readonly Txt NvidiaLicenseNotice = new(
        "Для NVIDIA DLSS Frame Generation установщик скачает официальные файлы NVIDIA Streamline 2.14.16 с github.com/NVIDIA-RTX/Streamline. " +
        "Они принадлежат NVIDIA и распространяются по её лицензиям: NVIDIA RTX SDKs License (DLSS Frame Generation), NVIDIA Reflex SDK License " +
        "и MIT (Streamline). Загружая их, вы принимаете эти условия (тексты — кнопка «Лицензии»). Мод неофициальный и не связан с NVIDIA.",
        "For NVIDIA DLSS Frame Generation the setup downloads the official NVIDIA Streamline 2.14.16 files from github.com/NVIDIA-RTX/Streamline. " +
        "They belong to NVIDIA and are provided under NVIDIA's licenses: NVIDIA RTX SDKs License (DLSS Frame Generation), NVIDIA Reflex SDK License " +
        "and MIT (Streamline). By downloading them you accept these terms (texts: \"Licenses\" button). This mod is unofficial and not affiliated with NVIDIA.");
    private static readonly string FsrHint = $"Нужен / required: AMD FSR SDK {FsrSdkVersion} (Kits\\FidelityFX\\signedbin).";

    // TODO(download): optional download of the official Streamline SDK release instead of a local copy. Plan (no network code yet):
    //   1. GET https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip (HTTPS only, ask the user first);
    //   2. require SHA-256 == StreamlineZipSha256 BEFORE opening the ZIP (value below = the project's local copy
    //      third_party\streamline-2.14.16\streamline-sdk-v2.14.16.zip, re-confirm against the GitHub release page before enabling);
    //   3. extract only bin\x64\{StreamlineFiles} to a temp folder and pass it to VerifyStreamline() (per-DLL SHA-256 + NVIDIA signature).
    public const string StreamlineZipSha256 = "32041e51db0cab709a271b72a352281b690c2abbd669a827809401a5dd23956b";

    /// <summary>True for NVIDIA runtime binaries, which must never be part of the payload (NVIDIA RTX SDK license).</summary>
    public static bool IsNvidiaBinary(string rel)
    {
        var n = Path.GetFileName(rel);
        return rel.StartsWith(SlFolder + "\\", StringComparison.OrdinalIgnoreCase)
            || (n.StartsWith("sl.", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            || n.StartsWith("nvngx", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsFfxFile(string rel) => rel.StartsWith(FfxFolder + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Accepts the SDK root as well as its bin\x64 folder.</summary>
    public static string ResolveStreamlineDir(string dir) => Probe(dir, "sl.interposer.dll", @"bin\x64");

    /// <summary>Accepts the FSR/FidelityFX SDK root as well as its Kits\FidelityFX\signedbin folder.</summary>
    public static string ResolveFfxDir(string dir) => Probe(dir, FsrFiles[0], @"Kits\FidelityFX\signedbin");

    private static string Probe(string dir, string marker, string sub) =>
        !File.Exists(Path.Combine(dir, marker)) && File.Exists(Path.Combine(dir, sub, marker)) ? Path.Combine(dir, sub) : dir;

    public static List<PlanItem> VerifyStreamline(string dir, Action<string> log) =>
        Verify(ResolveStreamlineDir(dir), StreamlineFiles, SlFolder, "streamline", NvidiaSigner, StreamlineHashes(), SlHint, log);

    public static List<PlanItem> VerifyFsr(string dir, Action<string> log) =>
        Verify(ResolveFfxDir(dir), FsrFiles, FfxFolder, "fsr", AmdSigner, FsrHashes(), FsrHint, log);

    /// <summary>An AMD DLL bundled in the payload (SotfPerfOverhaul.ffx\): same pinned SHA-256 + AMD signature rule.</summary>
    public static void CheckBundledFsr(string full, string rel, string sha)
    {
        if (!FsrHashes().TryGetValue(Path.GetFileName(rel), out var want) || want != sha)
            throw new InstallerException($"SHA-256 не совпадает или файл не из списка / SHA-256 mismatch or not a pinned file: payload\\{rel}. {FsrHint}");
        if (!Authenticode.IsSignedBy(full, AmdSigner, out var why)) throw new InstallerException($"payload\\{rel}: {why}");
    }

    /// <summary>Every file must exist, match its pinned SHA-256 and carry a valid signature by the expected publisher.</summary>
    public static List<PlanItem> Verify(string dir, string[] files, string targetFolder, string kind, string signer,
        IReadOnlyDictionary<string, string> expected, string hint, Action<string> log)
    {
        var items = new List<PlanItem>();
        foreach (var name in files)
        {
            var p = Path.Combine(dir, name);
            if (!File.Exists(p)) throw new InstallerException($"Нет файла / missing file: {p}. {hint}");
            var sha = Hash.File(p);
            if (!expected.TryGetValue(name, out var want) || want != sha)
                throw new InstallerException($"SHA-256 не совпадает / SHA-256 mismatch: {name} ({sha}). {hint}");
            if (!Authenticode.IsSignedBy(p, signer, out var why)) throw new InstallerException($"{name}: {why}");
            items.Add(new PlanItem(p, Path.Combine(targetFolder, name), kind, sha));
        }
        log($"{kind}: {files.Length} файлов проверено / files verified (SHA-256 + подпись / signature '{signer}') — {dir}");
        return items;
    }
}

/// <summary>Streamline SDK sources: a local SDK zip (official release file) or an extracted SDK folder.</summary>
public static class StreamlineSdk
{
    /// <summary>Extracts bin/x64/{6 runtime DLLs} (not bin/x64/development) from an SDK zip into <paramref name="dest"/>.</summary>
    public static void Extract(System.IO.Compression.ZipArchive zip, string dest, Action<double>? progress = null)
    {
        Directory.CreateDirectory(dest);
        int done = 0;
        foreach (var n in ThirdParty.StreamlineFiles)
        {
            progress?.Invoke(done++ / (double)ThirdParty.StreamlineFiles.Length);
            var e = zip.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/') is var f &&
                (f.Equals("bin/x64/" + n, StringComparison.OrdinalIgnoreCase) || f.EndsWith("/bin/x64/" + n, StringComparison.OrdinalIgnoreCase)))
                ?? throw new InstallerException($"{n}: нет в архиве SDK (bin/x64) / not found in the SDK zip (bin/x64)");
            System.IO.Compression.ZipFileExtensions.ExtractToFile(e, Path.Combine(dest, n), true);
        }
    }

    /// <summary>A user-picked local source: .zip (the official SDK release file) or a folder (SDK root or bin\x64). Verified (pinned SHA-256 + NVIDIA signature).</summary>
    public static List<PlanItem> FromLocal(string path, string tempDir, Action<string> log)
    {
        if (File.Exists(path))
        {
            var dest = Path.Combine(tempDir, "sl-local");
            using (var zip = System.IO.Compression.ZipFile.OpenRead(path)) Extract(zip, dest);   // any file name: checked by the DLL hashes
            log($"Streamline: извлечено из / extracted from {path}");
            return ThirdParty.VerifyStreamline(dest, log);
        }
        if (Directory.Exists(path)) return ThirdParty.VerifyStreamline(path, log);
        throw new InstallerException($"Не найдено / not found: {path}");
    }
}

/// <summary>Builds of this mod known by the SHA-256 of their patcher DLL (version detection without a manifest).</summary>
public static class KnownBuilds
{
    public const string Current = "0.6.0-beta.3", Rollback = "0.5.1";
    private static readonly Dictionary<string, string> Preload = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bde83518131357c909bf9000b8feb64122c888f4899ea91162f8e0e6c78b689f"] = "0.5.0-alpha",
        ["d6389a2299966f86c6c6a6cfd58ee591282e85bc7a04bcdf178152a8f166c81c"] = "0.5.1-alpha",
        ["2c92f63644ee22af9073e22fb540b4269db50d5ac22360adf547f7d4529ef2c1"] = "0.6.0-dev.1",
        ["7b29ddd0ab46ddf36a89ae21ca12ff32fc81406b3f2c293805025dcf14cbc3a8"] = "0.6.0-beta.1",
        ["ed19bb096f445f0e51563d27c8e6b583f639e7b8109e4cfefd8324e88094d8f4"] = "0.6.0-beta.2",
        [PreloadCurrentSha] = Current,
        [PreloadRollbackSha] = Rollback,
    };
    // the two builds embedded in this setup (pinned again by make_package.ps1 and checked by the self-test)
    public const string PreloadCurrentSha = "e3c13733296d618d1cd8458059723b3756bfa8739dafac9d6a190c9c14559633", PreloadRollbackSha = "8be94d21d16d7ca439ef2761bc0b90b9550106fa3e62181ecfe17a6578b14e23";

    public static string? ByPreloadHash(string sha) => Preload.TryGetValue(sha, out var v) ? v : null;

    /// <summary>Files that belong to this mod (any version): never treated as someone else's file, removed by uninstall.</summary>
    public static bool IsModOwned(string rel) =>
        rel.StartsWith(@"_Redloader\Patchers\SotfPerfOverhaul.", StringComparison.OrdinalIgnoreCase) ||
        rel.StartsWith(@"Mods\SotfPerfOverhaul.FrameGen", StringComparison.OrdinalIgnoreCase) ||
        rel.Equals(ModConfig.RelPath, StringComparison.OrdinalIgnoreCase);
}
