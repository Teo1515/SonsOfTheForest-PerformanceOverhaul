using System.Reflection;
using System.Text.Json;

namespace SotfPerfInstaller.Core;

/// <summary>
/// The packages compiled into the EXE (resources "pkg\current\...", "pkg\rollback051\...", staged by make_package.ps1) are extracted to a
/// private temp folder at start (deleted on exit) and used as normal <see cref="Package"/> folders, each with its own SHA256SUMS.txt.
/// </summary>
public sealed class SetupContext : IDisposable
{
    private const string Prefix = "pkg\\";
    public Package? Current { get; private set; }
    public Package? Rollback { get; private set; }
    public string? Error { get; private set; }
    private string? _temp;

    /// <summary><paramref name="packageRoot"/> (self-test only): a folder with current\ and rollback051\ instead of the embedded packages.</summary>
    public static SetupContext Create(string? packageRoot = null)
    {
        var c = new SetupContext();
        try
        {
            var root = packageRoot ?? (c._temp = ExtractEmbedded());
            if (root == null) { c.Error = "В EXE нет пакета мода (соберите через make_package.ps1) / no mod package inside the EXE (build with make_package.ps1)"; return c; }
            c.Current = Package.Load(Path.Combine(root, "current"));
            if (Directory.Exists(Path.Combine(root, "rollback051"))) c.Rollback = Package.Load(Path.Combine(root, "rollback051"));
        }
        catch (Exception e) { c.Error = e.Message; }
        return c;
    }

    public ModInstaller Installer(Action<string> log) => new(Current, Rollback, log);

    private static string? ExtractEmbedded()
    {
        var asm = Assembly.GetExecutingAssembly();
        var names = asm.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).ToList();
        if (names.Count == 0) return null;
        var root = Path.Combine(Path.GetTempPath(), "SotfPerfSetup-" + Guid.NewGuid().ToString("N"));
        foreach (var n in names)
        {
            var path = Path.Combine(root, n[Prefix.Length..]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var s = asm.GetManifestResourceStream(n)!;
            using var f = File.Create(path);
            s.CopyTo(f);
        }
        return root;
    }

    /// <summary>Embedded text document (README_RU.md, README_EN.md, licenses ...) or null.</summary>
    public static string? Doc(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        var res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("\\" + name, StringComparison.OrdinalIgnoreCase) || n == name);
        if (res == null) return null;
        using var s = asm.GetManifestResourceStream(res)!;
        return new StreamReader(s).ReadToEnd();
    }

    public static string[] LicenseNames() => Assembly.GetExecutingAssembly().GetManifestResourceNames()
        .Where(n => n.StartsWith(@"pkg\current\payload\_Redloader\Patchers\SotfPerfOverhaul.licenses\", StringComparison.Ordinal)).Select(Path.GetFileName).ToArray()!;

    public void Dispose()
    {
        try { if (_temp != null && Directory.Exists(_temp)) Directory.Delete(_temp, true); } catch { }
    }
}

/// <summary>Machine-readable state of a game folder (silent mode "status", self-test).</summary>
public static class StatusReport
{
    public static Dictionary<string, object?> Build(string gameDir)
    {
        var game = Path.GetFullPath(gameDir);
        var c = GameLocator.Check(game);
        var info = ModInstaller.Detect(game);
        var v = ModInstaller.VerifyDetailed(game);
        var gpus = Gpu.Adapters();
        int hags = Gpu.Hags();
        var (dlss, fsr) = Gpu.Evaluate(gpus, hags);
        var sl = Path.Combine(game, ThirdParty.SlFolder);
        var ffx = Path.Combine(game, ThirdParty.FfxFolder);
        return new()
        {
            ["setupVersion"] = ModInstaller.AppVersion,
            ["game"] = game,
            ["isSonsOfTheForest"] = c.IsSotf,
            ["redLoader"] = new Dictionary<string, object?> { ["state"] = c.RedLoader.ToString(), ["version"] = c.RedLoaderVersion },
            ["installed"] = new Dictionary<string, object?> { ["version"] = info.Version, ["source"] = info.Source, ["manifest"] = info.Manifest != null },
            ["files"] = new Dictionary<string, object?> { ["ok"] = v.Ok, ["missing"] = v.Missing, ["corrupt"] = v.Corrupt },
            ["frameGeneration"] = ModConfig.ReadFrameGeneration(game),
            ["frameMultiplier"] = ModConfig.ReadFrameMultiplier(game),
            ["emergencyDisabled"] = ModInstaller.IsEmergencyDisabled(game),
            ["streamlineDlls"] = ThirdParty.StreamlineFiles.Count(n => File.Exists(Path.Combine(sl, n))),
            ["fsrDlls"] = ThirdParty.FsrFiles.Count(n => File.Exists(Path.Combine(ffx, n))),
            ["gpu"] = new Dictionary<string, object?>
            {
                ["adapters"] = gpus.Select(g => new Dictionary<string, object?> { ["name"] = g.Name, ["vendor"] = g.Vendor, ["vendorId"] = $"0x{g.VendorId:X4}", ["vramMB"] = g.VramBytes >> 20, ["d3d12"] = g.D3D12 }).ToList(),
                ["hags"] = hags == 2 ? "on" : hags == 1 ? "off" : "unknown",
                ["nvidiaDlssFrameGeneration"] = Tech(dlss),
                ["amdFsrFrameGeneration"] = Tech(fsr),
            },
        };
    }

    private static Dictionary<string, object?> Tech(TechState t) => new()
    {
        ["available"] = t.Available, ["multipliers"] = t.Multipliers, ["status"] = t.Status.En, ["note"] = t.Note.En,
    };

    public static string Json(string game) => JsonSerializer.Serialize(Build(game), new JsonSerializerOptions
    {
        WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });
}
