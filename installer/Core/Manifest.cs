using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SotfPerfInstaller.Core;

/// <summary>One installed file. Backup = where the pre-existing (foreign) file it replaced was saved; restored on uninstall.</summary>
public sealed class ManifestFile
{
    public string Path { get; set; } = "";
    public string? Sha256 { get; set; }      // null/empty: content changes at runtime (the cfg)
    public string? Kind { get; set; }        // payload | streamline | fsr | config (absent in manifests written by install.ps1)
    public string? Backup { get; set; }

    [JsonIgnore] public bool IsConfig => Kind == "config" || Path.Equals(ModConfig.RelPath, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// _Redloader\Patchers\SotfPerfOverhaul.install.json. Same core fields as the manifest of the alpha install.ps1
/// (product, version, installed, gameDir, files[path, sha256]), so alpha installs can be uninstalled/upgraded too.
/// </summary>
public sealed class InstallManifest
{
    public const string RelPath = @"_Redloader\Patchers\SotfPerfOverhaul.install.json";
    public string Product { get; set; } = "SotF Performance Overhaul";
    public string Version { get; set; } = "";
    public string? Installer { get; set; }
    public DateTime Installed { get; set; }
    public string GameDir { get; set; } = "";
    public List<ManifestFile> Files { get; set; } = new();
    public List<string> CreatedDirs { get; set; } = new();   // folders the installer created (removed on uninstall if empty)
    public string? ConfigBackup { get; set; }                  // copy of the user's cfg taken before this install

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static InstallManifest? TryLoad(string game)
    {
        var p = System.IO.Path.Combine(game, RelPath);
        if (!File.Exists(p)) return null;
        try { return JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(p), Json); }
        catch (Exception e) { throw new InstallerException($"Манифест установки повреждён / install manifest unreadable: {p}: {e.Message}"); }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

/// <summary>&lt;Game&gt;\UserData\SotfPerfOverhaul.cfg — same keys and layout as the in-game menu writes (FrameGenMenu.WriteSetting).</summary>
public static class ModConfig
{
    public const string RelPath = @"UserData\SotfPerfOverhaul.cfg";
    public static readonly string[] Modes = { "Off", "DLSSG", "FSR" };
    /// <summary>frame_multiplier choices offered in the UI; the mod accepts 2..8 or "auto" and clamps to what the GPU supports.</summary>
    public static readonly string[] Multipliers = { "2", "3", "4", "auto" };
    public static readonly Encoding Utf8 = new UTF8Encoding(false);

    public static string Normalize(string? mode) => Modes.FirstOrDefault(m => m.Equals(mode?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Off";

    /// <summary>Same parsing as the mod (Patcher.cs / FrameGenMenu.ReadMultiplier): "auto", or x2..x8 / 2..8 clamped, default 2.</summary>
    public static string NormalizeMultiplier(string? m)
    {
        m = m?.Trim().Trim('"');
        if (string.Equals(m, "auto", StringComparison.OrdinalIgnoreCase)) return "auto";
        return int.TryParse(m?.TrimStart('x', 'X'), out var n) ? Math.Clamp(n, 2, 8).ToString() : "2";
    }

    private static string FgValue(string mode) => $"\"{Normalize(mode)}\"";
    private static string MulValue(string mul) => NormalizeMultiplier(mul) is var v && v == "auto" ? "\"auto\"" : v;

    public static string DefaultText(string mode, string multiplier = "2") =>
        "[SotfPerfOverhaul]\n" +
        "# Frame Generation: \"Off\", \"DLSSG\" (NVIDIA DLSS Frame Generation via Streamline) or \"FSR\" (AMD FSR Frame Generation).\n" +
        "# Set in-game: Options > Graphics > FRAME GENERATION. \"Off\" = no graphics hooks at all at the next start (original rendering path).\n" +
        $"frame_generation = {FgValue(mode)}\n" +
        "# Output multiplier: 2, 3, 4 ... or \"auto\". Only what the GPU officially supports is used (DLSS x3/x4: GeForce RTX 50).\n" +
        $"frame_multiplier = {MulValue(multiplier)}\n";

    public static string? ReadFrameGeneration(string game) => ReadKey(game, "frame_generation") is { } v ? Normalize(v) : null;
    public static string? ReadFrameMultiplier(string game) => ReadKey(game, "frame_multiplier") is { } v ? NormalizeMultiplier(v) : null;

    private static string? ReadKey(string game, string key)
    {
        var p = Path.Combine(game, RelPath);
        return File.Exists(p) ? Read(File.ReadAllText(p), key) : null;
    }

    /// <summary>Raw value of a key in cfg text (null if absent).</summary>
    public static string? Read(string text, string key)
    {
        var m = Regex.Match(text, "^[ \\t]*" + key + "[ \\t]*=[ \\t]*\"?(\\w+)\"?", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>cfg text with frame_generation + frame_multiplier set (every other line kept).</summary>
    public static string WithSettings(string text, string mode, string multiplier) =>
        WithKeys(text, ("frame_generation", FgValue(mode)), ("frame_multiplier", MulValue(multiplier)));

    /// <summary>Changes only the frame_generation line (other keys and comments are kept). Returns false if the cfg does not exist.</summary>
    public static bool SetFrameGeneration(string game, string mode) => SetKeys(game, ("frame_generation", FgValue(mode)));

    /// <summary>Changes the frame_generation and frame_multiplier lines (everything else is kept). Returns false if the cfg does not exist.</summary>
    public static bool SetSettings(string game, string mode, string multiplier) =>
        SetKeys(game, ("frame_generation", FgValue(mode)), ("frame_multiplier", MulValue(multiplier)));

    private static bool SetKeys(string game, params (string Key, string Value)[] keys)
    {
        var p = Path.Combine(game, RelPath);
        if (!File.Exists(p)) return false;
        File.WriteAllText(p, WithKeys(File.ReadAllText(p), keys), Utf8);
        return true;
    }

    private static string WithKeys(string text, params (string Key, string Value)[] keys)
    {
        foreach (var (key, value) in keys)
        {
            var re = new Regex("^[ \\t]*" + key + "[ \\t]*=[^\\r\\n]*", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            var line = $"{key} = {value}";
            text = re.IsMatch(text) ? re.Replace(text, line, 1) : text.TrimEnd('\r', '\n') + "\n" + line + "\n";
        }
        return text;
    }
}
