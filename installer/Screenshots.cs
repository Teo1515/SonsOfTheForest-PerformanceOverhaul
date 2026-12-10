using SotfPerfInstaller.Core;
using SotfPerfInstaller.Ui;

namespace SotfPerfInstaller;

/// <summary>
/// Hidden --screenshot &lt;dir&gt; mode: renders the setup window itself (Control.DrawToBitmap, never the desktop) in RU and EN for
/// fixed demo states on throw-away fake game folders in %TEMP%: RTX 4090 (DLSS + FSR), simulated AMD GPU (DLSS locked),
/// RedLoader missing, offline (Streamline download fails -> DLSS unavailable, FSR installed).
/// </summary>
internal static class Screenshots
{
    private static readonly List<GpuAdapter> Rtx4090 = Gpu.ParseSimulation("NVIDIA GeForce RTX 4090|10DE|24564");
    private static readonly List<GpuAdapter> Amd = Gpu.ParseSimulation("AMD Radeon RX 7900 XTX|1002|24560");
    /// <summary>Neutral example path shown in the images (the real throw-away folder is in %TEMP%: never shown).</summary>
    private const string ShownPath = @"D:\SteamLibrary\steamapps\common\Sons Of The Forest";

    public static int Run(string outDir)
    {
        Directory.CreateDirectory(outDir);
        GameLocator.GameProcess = "SotfPerfScreenshot-no-such-process";   // demo installs go to throw-away fake games only
        var temp = Path.Combine(Path.GetTempPath(), "SotfPerfShots-" + Guid.NewGuid().ToString("N"));
        using var ctx = SetupContext.Create();
        if (ctx.Current == null) { Console.WriteLine("no embedded package: " + ctx.Error); return 1; }
        int n = 0;
        try
        {
            foreach (var ru in new[] { true, false })
                foreach (var state in new[] { "rtx4090", "amd_gpu", "redloader_missing", "offline" })
                {
                    L.Ru = ru;
                    var game = Path.Combine(temp, $"{state}_{(ru ? "ru" : "en")}", "Sons Of The Forest");
                    FakeGame(game, redLoader: state != "redloader_missing");
                    if (state is "rtx4090" or "amd_gpu") InstallAlpha051(game, ctx);
                    Gpu.SimulatedAdapters = state == "amd_gpu" ? Amd : Rtx4090;
                    Gpu.SimulatedHags = 2;
                    Downloads.OverrideForTests("http://127.0.0.1:9/streamline-sdk-v2.14.16.zip", "http://127.0.0.1:9/Redloader.zip");   // offline demo
                    using var f = new MainForm(ctx, null, autoDetect: false) { StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000), ShowInTaskbar = false };
                    f.SetDisplayAlias(game, ShownPath, ("http://127.0.0.1:9/", "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/"), ("127.0.0.1:9", "github.com:443"));
                    f.GameDir = game;
                    f.Show();
                    f.RefreshState();
                    f.Log(L.T("Найдено (Steam): ", "Found (Steam): ") + game);
                    switch (state)
                    {
                        case "rtx4090": f.Select("DLSSG", "2"); break;
                        case "amd_gpu": f.Select("FSR", "2"); break;
                        case "redloader_missing": f.Log(L.T("RedLoader не найден: нажмите «Установить RedLoader 0.8.6»", "RedLoader not found: click \"Install RedLoader 0.8.6\"")); break;
                        case "offline":
                            f.Select("DLSSG", "2");
                            f.Log("--- " + L.T("Установить 0.6.0 Beta", "Install 0.6.0 Beta") + " ---");
                            var r = f.NewInstaller().Install(new InstallOptions { GameDir = game, WantStreamline = true, FrameGeneration = "DLSSG", ApplySettings = true });
                            f.SimulateAfterInstall(r);
                            break;
                    }
                    for (int i = 0; i < 5; i++) Application.DoEvents();
                    var file = Path.Combine(outDir, $"setup_{(ru ? "ru" : "en")}_{state}.png");
                    Capture(f, file);
                    Console.WriteLine("written: " + file);
                    n++;
                    f.Close();
                }
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
        Console.WriteLine($"{n} screenshots");
        return n == 8 ? 0 : 1;
    }

    /// <summary>Client area only: every top-level control drawn into one bitmap (no title bar, nothing from the desktop).</summary>
    private static void Capture(Form f, string file)
    {
        using var bmp = new Bitmap(f.ClientSize.Width, f.ClientSize.Height);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Theme.Bg);
        foreach (Control c in f.Controls.Cast<Control>().Reverse())
            if (c.Visible && c.Width > 0 && c.Height > 0) c.DrawToBitmap(bmp, c.Bounds);
        bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
    }

    internal static void FakeGame(string game, bool redLoader)
    {
        void W(string rel, string text) { var p = Path.Combine(game, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); }
        W(GameLocator.ExeName, "fake game exe (screenshot demo)");
        W(@"Mods\OtherMod.dll", "another mod");
        W(@"UserData\AdvancedSettings.cfg", "settings");
        if (!redLoader) return;
        W(GameLocator.RedLoaderDll, "fake RedLoader");
        W(@"_Redloader\info.json", "{\"version\":\"0.8.6\"}");
        Directory.CreateDirectory(Path.Combine(game, ModInstaller.PatchersRel));
    }

    /// <summary>The 0.5.1 alpha layout (files + install.ps1 manifest + cfg), from the embedded rollback package.</summary>
    internal static void InstallAlpha051(string game, SetupContext ctx)
    {
        var files = new List<string>();
        foreach (var rel in new[] { Package.CorePatcher, @"Mods\SotfPerfOverhaul.FrameGen.dll", @"Mods\SotfPerfOverhaul.FrameGen\manifest.json" })
        {
            var dst = Path.Combine(game, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(Path.Combine(ctx.Rollback!.PayloadDir, rel), dst, true);
            files.Add($"{{ \"path\": \"{rel.Replace("\\", "\\\\")}\", \"sha256\": \"{Hash.File(dst)}\" }}");
        }
        Directory.CreateDirectory(Path.Combine(game, "UserData"));
        File.WriteAllText(Path.Combine(game, ModConfig.RelPath), "[SotfPerfOverhaul]\nframe_generation = \"DLSSG\"\n");
        files.Add($"{{ \"path\": \"{ModConfig.RelPath.Replace("\\", "\\\\")}\", \"sha256\": \"\" }}");
        File.WriteAllText(Path.Combine(game, InstallManifest.RelPath), "{ \"product\": \"SotF Performance Overhaul\", \"version\": \"0.5.1-alpha\", " +
            $"\"installed\": \"2026-12-09T11:49:00.0000000+03:00\", \"gameDir\": \"{game.Replace("\\", "\\\\")}\", \"files\": [ {string.Join(", ", files)} ] }}", new System.Text.UTF8Encoding(true));
    }
}
