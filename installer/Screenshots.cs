using System.Diagnostics;
using System.Runtime.InteropServices;
using SotfPerfInstaller.Core;
using SotfPerfInstaller.Ui;

namespace SotfPerfInstaller;

/// <summary>
/// Hidden --screenshot &lt;dir&gt; mode: renders the setup's OWN windows (Control.DrawToBitmap / PrintWindow on its own handle, never the
/// desktop) for fixed demo states on throw-away fake game folders in %TEMP%. Windows are shown off-screen and never activated, so a
/// running game keeps the focus.
/// - release set (default): 7 screens × RU/EN at the system scale: RTX 4090 update, AMD GPU, RedLoader missing, offline (Streamline
///   download fails), update in progress, components + log, finished install.
/// - QA set (--screenshot &lt;dir&gt; --qa): the same screens plus an error state at 100/125/150/200 % (the window is built exactly as
///   Windows would build it at that DPI: every size and font follows it), all dialogs, a sheet of control states, the window frame
///   with the title bar, and timings (qa_timings.txt).
/// The cover art is the user's own Steam library cache, read at run time (plain canvas without it); --no-cover renders without it
/// (images for public pages: the game's artwork is not ours to publish).
/// </summary>
internal static class Screenshots
{
    private static readonly List<GpuAdapter> Rtx4090 = Gpu.ParseSimulation("NVIDIA GeForce RTX 4090|10DE|24564");
    private static readonly List<GpuAdapter> Amd = Gpu.ParseSimulation("AMD Radeon RX 7900 XTX|1002|24560");
    /// <summary>Neutral example path shown in the images (the real throw-away folder is in %TEMP%: never shown).</summary>
    private const string ShownPath = @"D:\SteamLibrary\steamapps\common\Sons Of The Forest";
    private static readonly string[] States = { "rtx4090", "amd_gpu", "redloader_missing", "offline", "progress", "details", "done" };
    private static readonly string[] QaStates = States.Append("error").ToArray();
    private static readonly int[] QaScales = { 100, 125, 150, 200 };
    private static Txt? _offlineReason;

    public static int Run(string outDir)
    {
        bool qa = Environment.GetCommandLineArgs().Any(a => a.Equals("--qa", StringComparison.OrdinalIgnoreCase));
        CoverArt.Disabled = Environment.GetCommandLineArgs().Any(a => a.Equals("--no-cover", StringComparison.OrdinalIgnoreCase));
        Directory.CreateDirectory(outDir);
        GameLocator.GameProcess = "SotfPerfScreenshot-no-such-process";   // demo installs go to throw-away fake games only
        MainForm.NoActivate = DarkDialog.NoActivate = true;                // never take the focus from the user's window or a game
        var temp = Path.Combine(Path.GetTempPath(), "SotfPerfShots-" + Guid.NewGuid().ToString("N"));
        using var ctx = SetupContext.Create();
        if (ctx.Current == null) { Console.WriteLine("no embedded package: " + ctx.Error); return 1; }
        int n = 0, expected = 0;
        try
        {
            foreach (int? scale in qa ? QaScales.Select(x => (int?)x) : new int?[] { null })
            {
                Theme.SimulatedDpi = scale is { } sc ? 96 * sc / 100 : null;
                foreach (var ru in new[] { true, false })
                {
                    L.Ru = ru;
                    string lang = ru ? "ru" : "en", dir = scale is { } p ? Path.Combine(outDir, p + "%", lang) : outDir;
                    Directory.CreateDirectory(dir);
                    foreach (var state in qa ? QaStates : States)
                    {
                        expected++;
                        using var f = MainWindow(ctx, Path.Combine(temp, $"{scale}_{state}_{lang}", "Sons Of The Forest"), state);
                        var file = Path.Combine(dir, qa ? $"{state}.png" : $"setup_{lang}_{state}.png");
                        Capture(f, file); n++;
                        Console.WriteLine("written: " + file);
                        if (qa && scale == 100 && ru && state == "rtx4090") { Frame(f, Path.Combine(outDir, "window_frame_ru.png")); Timings(f, Path.Combine(outDir, "qa_timings.txt")); }
                        f.Close();
                    }
                    if (!qa) continue;
                    foreach (var (name, d) in DialogSet())
                    {
                        expected++;
                        var file = Path.Combine(dir, $"dialog_{name}.png");
                        CaptureDialog(d, file); n++;
                        Console.WriteLine("written: " + file);
                    }
                    expected++;
                    var sheet = Path.Combine(dir, "controls.png");
                    CaptureSheet(sheet); n++;
                    Console.WriteLine("written: " + sheet);
                }
            }
        }
        finally { Theme.SimulatedDpi = null; try { Directory.Delete(temp, true); } catch { } }
        Console.WriteLine($"{n} screenshots");
        return n == expected ? 0 : 1;
    }

    // ------------------------------------------------------------------ main window states
    private static MainForm MainWindow(SetupContext ctx, string game, string state)
    {
        FakeGame(game, redLoader: state != "redloader_missing");
        if (state is "rtx4090" or "amd_gpu" or "progress" or "details" or "error") InstallAlpha051(game, ctx);
        Gpu.SimulatedAdapters = state is "amd_gpu" or "done" ? Amd : Rtx4090;
        Gpu.SimulatedHags = 2;
        Downloads.OverrideForTests("http://127.0.0.1:9/streamline-sdk-v2.14.16.zip", "http://127.0.0.1:9/Redloader.zip");   // offline demo
        var f = new MainForm(ctx, null, autoDetect: false) { StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000), ShowInTaskbar = false };
        f.SetDisplayAlias(game, ShownPath, ("http://127.0.0.1:9/", "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/"), ("127.0.0.1:9", "github.com:443"));
        f.GameDir = game;
        f.Show();
        f.ApplyDpi();
        f.RefreshState();
        f.Log(L.T("Найдено (Steam): ", "Found (Steam): ") + game);
        switch (state)
        {
            case "rtx4090": f.Select("DLSSG", "2"); break;
            case "amd_gpu": f.Select("FSR", "2"); break;
            case "redloader_missing": f.Log(L.T("RedLoader не найден: установщик поставит его перед модом", "RedLoader not found: setup installs it before the mod")); break;
            case "offline":
                f.Select("DLSSG", "2");
                f.Log("--- " + L.T("Установка", "Installing") + " ---");
                var r = f.NewInstaller().Install(new InstallOptions { GameDir = game, WantStreamline = true, FrameGeneration = "DLSSG", ApplySettings = true });
                _offlineReason = r.DlssReason;
                f.SimulateAfterInstall(r);
                break;
            case "progress":
                f.Select("DLSSG", "2");
                f.PreviewBusy(L.T("Обновление", "Updating"), 0.64, L.T("Загрузка NVIDIA Streamline 2.14.16: 5,2 из 8,1 МБ", "Downloading NVIDIA Streamline 2.14.16: 5.2 of 8.1 MB"));
                break;
            case "details":
                f.Select("DLSSG", "2");
                f.Log("RedLoader 0.8.6: OK");
                f.Log("GPU: NVIDIA GeForce RTX 4090, 24 GB, DirectX 12, HAGS on");
                f.Log(L.T("Установлено: 0.5.1-alpha (install.ps1)", "Installed: 0.5.1-alpha (install.ps1)"));
                f.ShowDetails(true);
                break;
            case "done":
                f.Select("FSR", "2");
                f.Log("--- " + L.T("Установка", "Installing") + " ---");
                var d = f.NewInstaller().Install(new InstallOptions { GameDir = game, WantStreamline = false, FrameGeneration = "FSR", ApplySettings = true });
                f.SimulateAfterInstall(d);
                f.SetResult(Dot.Ok, L.T($"Установлена {d.Version}", $"Installed: {d.Version}"), L.T("Генерация кадров: AMD FSR", "Frame generation: AMD FSR"));
                break;
            case "error":   // the most common failure: the update was started while the game runs
                f.Select("DLSSG", "2");
                var e = MainForm.Dialogs.Failed(L.T("Обновление", "Updating"), ModInstaller.RunningMessage);
                f.Log("ОШИБКА / ERROR: " + ModInstaller.RunningMessage);
                f.SetResult(Dot.Error, e.Title, e.Text);
                break;
        }
        for (int i = 0; i < 5; i++) Application.DoEvents();
        return f;
    }

    /// <summary>Client area only: the form's own surface, then every top-level control (no title bar, nothing from the desktop).</summary>
    private static void Capture(MainForm f, string file)
    {
        using var bmp = Render(f);
        bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static Bitmap Render(MainForm f)
    {
        var bmp = new Bitmap(f.ClientSize.Width, f.ClientSize.Height);
        using (var g = Graphics.FromImage(bmp)) { g.Clear(Theme.Bg); f.PaintSurface(g); }
        foreach (Control c in f.Controls.Cast<Control>().Reverse())
            if (c.Visible && c.Width > 0 && c.Height > 0) c.DrawToBitmap(bmp, c.Bounds);
        return bmp;
    }

    // ------------------------------------------------------------------ dialogs
    private static IEnumerable<(string Name, DarkDialog Dialog)> DialogSet()
    {
        (string, DarkDialog) Q(string name, (string Title, string Text, string Yes, string No) d) => (name, DarkDialog.Create(d.Title, d.Text, d.Yes, d.No, DarkDialog.Kind.Question));
        yield return Q("nvidia_license", MainForm.Dialogs.NvidiaLicense());
        yield return Q("redloader_missing", MainForm.Dialogs.RedLoaderMissing());
        var u = MainForm.Dialogs.Uninstall();
        yield return ("uninstall", DarkDialog.Create(u.Title, u.Text, u.Yes, u.No, DarkDialog.Kind.Question, danger: true));
        yield return Q("rollback", MainForm.Dialogs.Rollback());
        var e = MainForm.Dialogs.Failed(L.T("Обновление", "Updating"), ModInstaller.RunningMessage);
        yield return ("error_game_running", DarkDialog.Create(e.Title, e.Text, "OK", null, DarkDialog.Kind.Error));
        var why = _offlineReason ?? new Txt("NVIDIA Streamline не загружен", "NVIDIA Streamline not downloaded");
        yield return ("done_without_dlss", DarkDialog.Create(L.T("Готово, но без NVIDIA DLSS", "Done, but without NVIDIA DLSS"),
            Theme.Pretty(L.T(why)), "OK", null, DarkDialog.Kind.Message));
    }

    private static void CaptureDialog(DarkDialog d, string file)
    {
        using (d)
        {
            d.StartPosition = FormStartPosition.Manual; d.Location = new Point(-32000, -32000);
            if (d.QaCancel != null) d.QaCancel.QaFocus = true;   // the safe answer has the keyboard focus, as when it is opened for real
            d.Show();
            for (int i = 0; i < 5; i++) Application.DoEvents();
            using var bmp = new Bitmap(d.ClientSize.Width, d.ClientSize.Height);
            using (var g = Graphics.FromImage(bmp)) g.Clear(Theme.Surface);
            foreach (Control c in d.Controls.Cast<Control>().Reverse())
                if (c.Visible && c.Width > 0 && c.Height > 0) c.DrawToBitmap(bmp, c.Bounds);
            bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            d.Close();
        }
    }

    // ------------------------------------------------------------------ control states sheet
    private sealed class SheetForm : Form
    {
        protected override bool ShowWithoutActivation => true;
    }

    private static void CaptureSheet(string file)
    {
        using var f = new SheetForm { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000), ShowInTaskbar = false, BackColor = Theme.Bg, AutoScaleMode = AutoScaleMode.None };
        float s = (Theme.SimulatedDpi ?? f.DeviceDpi) / 96f;
        int S(float v) => (int)Math.Round(v * s);
        int y = S(24);
        void Label(string text) { f.Controls.Add(new StatusLine(Dot.None, 9f) { Text = text, TextColor = Theme.Muted, Wrap = false, Bounds = new Rectangle(S(24), y, S(900), S(18)) }); y += S(24); }
        void Row(IEnumerable<(Control C, int W, int H)> items) { int x = S(24), h = 0; foreach (var (c, w, hh) in items) { c.SetBounds(x, y, w, hh); f.Controls.Add(c); x += w + S(14); h = Math.Max(h, hh); } y += h + S(22); }
        FlatButton B(string t, ButtonKind k, Action<FlatButton>? set = null, string? glyph = null) { var b = new FlatButton(t, k) { Glyph = glyph }; set?.Invoke(b); return b; }

        Label(L.T("Главная кнопка: обычная, наведение, нажатие, фокус с клавиатуры, неактивная, прогресс, ожидание", "Primary: normal, hover, pressed, keyboard focus, disabled, progress, waiting"));
        string main = L.T("Обновить", "Update");
        Row(new (Control, int, int)[]
        {
            (B(main, ButtonKind.Primary), S(130), S(46)), (B(main, ButtonKind.Primary, b => b.QaHover(1)), S(130), S(46)), (B(main, ButtonKind.Primary, b => b.QaDown = true), S(130), S(46)),
            (B(main, ButtonKind.Primary, b => b.QaFocus = true), S(130), S(46)), (B(main, ButtonKind.Primary, b => b.Enabled = false), S(130), S(46)),
            (B(main, ButtonKind.Primary, b => { b.Busy = true; b.Value = 0.42; b.BusyText = L.T("Обновление… 42 %", "Updating… 42%"); }), S(190), S(46)),
            (B(main, ButtonKind.Primary, b => { b.Busy = true; b.BusyText = L.T("Обновление…", "Updating…"); b.QaPhase = 520; }), S(160), S(46)),
        });
        Label(L.T("Вторичная кнопка и кнопки нижней панели: обычная, наведение, нажатие, фокус, неактивная, выбранная", "Secondary and footer buttons: normal, hover, pressed, focus, disabled, selected"));
        string apply = L.T("Применить", "Apply"), repair = L.T("Восстановить", "Repair");
        Row(new (Control, int, int)[]
        {
            (B(apply, ButtonKind.Secondary), S(120), S(32)), (B(apply, ButtonKind.Secondary, b => b.QaHover(1)), S(120), S(32)), (B(apply, ButtonKind.Secondary, b => b.QaDown = true), S(120), S(32)),
            (B(apply, ButtonKind.Secondary, b => b.QaFocus = true), S(120), S(32)), (B(apply, ButtonKind.Secondary, b => b.Enabled = false), S(120), S(32)),
            (B(repair, ButtonKind.Ghost, null, Theme.Glyph.Repair), S(150), S(34)), (B(repair, ButtonKind.Ghost, b => b.QaHover(1), Theme.Glyph.Repair), S(150), S(34)),
            (B(L.T("Подробности", "Details"), ButtonKind.Ghost, b => b.Selected = true, Theme.Glyph.Log), S(150), S(34)),
        });
        Label(L.T("Ссылки: обычная, наведение, фокус, неактивная. Выбор множителя: выбран ×2, наведение на ×3, ×4 недоступен", "Links: normal, hover, focus, disabled. Multiplier: ×2 selected, hover on ×3, ×4 unavailable"));
        var seg = new SegBox();
        var segs = new[] { B("×2", ButtonKind.Segment, b => b.Selected = true), B("×3", ButtonKind.Segment, b => b.QaHover(1)), B("×4", ButtonKind.Segment, b => b.Enabled = false), B(L.T("Авто", "Auto"), ButtonKind.Segment) };
        seg.Add(segs);
        var segSize = seg.Arrange(S(34));
        string change = L.T("Изменить…", "Change…");
        Row(new (Control, int, int)[]
        {
            (B(change, ButtonKind.Link), S(90), S(22)), (B(change, ButtonKind.Link, b => b.QaHover(1)), S(90), S(22)), (B(change, ButtonKind.Link, b => b.QaFocus = true), S(90), S(22)),
            (B(change, ButtonKind.Link, b => b.Enabled = false), S(90), S(22)), (seg, segSize.Width, segSize.Height),
        });
        Label(L.T("Режимы: выбран, обычный, наведение, недоступен (замок), фокус с клавиатуры", "Modes: selected, normal, hover, unavailable (padlock), keyboard focus"));
        ModeTab M(string t, Action<ModeTab> set) { var m = new ModeTab { Text = t, Description = L.T("×2 кадров на любой видеокарте с DirectX 12.", "×2 frames on any DirectX 12 graphics card.") }; set(m); return m; }
        Row(new (Control, int, int)[]
        {
            (M("NVIDIA DLSS", m => m.Selected = true), S(170), S(110)), (M("AMD FSR", _ => { }), S(170), S(110)), (M("AMD FSR", m => m.QaHover(1)), S(170), S(110)),
            (M("NVIDIA DLSS", m => m.Locked = true), S(170), S(110)), (M(L.T("Выкл.", "Off"), m => m.QaFocus = true), S(170), S(110)),
        });
        Label(L.T("Состояния: в порядке, внимание, ошибка, сведения — всегда значок и слово", "States: OK, attention, error, info — always an icon and a word"));
        StatusLine St(Dot d, string t, string sub) => new(d) { Text = t, Sub = sub };
        Row(new (Control, int, int)[]
        {
            (St(Dot.Ok, L.T("HAGS включено", "HAGS on"), L.T("Нужно для NVIDIA DLSS FG", "Required for NVIDIA DLSS FG")), S(200), S(44)),
            (St(Dot.Warn, L.T("RedLoader не установлен", "RedLoader not installed"), L.T("Нужен 0.8.6", "0.8.6 required")), S(200), S(44)),
            (St(Dot.Error, L.T("Файлы мода повреждены", "Mod files damaged"), L.T("Нет 1, повреждено 2", "1 missing, 2 damaged")), S(200), S(44)),
            (St(Dot.Info, L.T("Streamline загрузится при установке", "Streamline downloads during install"), "~8 MB"), S(320), S(44)),
        });
        f.ClientSize = new Size(S(1240), y + S(4));
        f.Show();
        for (int i = 0; i < 5; i++) Application.DoEvents();
        using var bmp = new Bitmap(f.ClientSize.Width, f.ClientSize.Height);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Theme.Bg);
        foreach (Control c in f.Controls.Cast<Control>().Reverse()) if (c.Visible && c.Width > 0 && c.Height > 0) c.DrawToBitmap(bmp, c.Bounds);
        bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
        f.Close();
    }

    // ------------------------------------------------------------------ window frame + timings (QA, real system DPI only)
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    /// <summary>The whole window of the setup itself including its title bar (PrintWindow on its own handle).</summary>
    private static void Frame(MainForm f, string file)
    {
        if (Theme.SimulatedDpi is { } d && d != f.DeviceDpi) return;   // the frame is drawn by Windows at the real DPI only
        var b = f.Bounds;
        using var bmp = new Bitmap(b.Width, b.Height);
        using (var g = Graphics.FromImage(bmp)) { var hdc = g.GetHdc(); PrintWindow(f.Handle, hdc, 2 /* PW_RENDERFULLCONTENT */); g.ReleaseHdc(hdc); }
        bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine("written: " + file);
    }

    /// <summary>Responsiveness: what a click costs (disk refresh vs. view-only refresh) and what one animation frame costs to paint.</summary>
    private static void Timings(MainForm f, string file)
    {
        double Avg(int n, Action a) { a(); var sw = Stopwatch.StartNew(); for (int i = 0; i < n; i++) a(); return sw.Elapsed.TotalMilliseconds / n; }
        var primary = f.Controls.OfType<Hero>().First().Controls.OfType<FlatButton>().First();
        var ghost = f.Controls.OfType<FlatButton>().First(b => b.Glyph == Theme.Glyph.Repair);
        using var bb = new Bitmap(Math.Max(1, primary.Width), Math.Max(1, primary.Height));
        using var gb = new Bitmap(Math.Max(1, ghost.Width), Math.Max(1, ghost.Height));
        var lines = new[]
        {
            $"disk refresh (folder detection + SHA-256 of the mod files), after a folder change or an operation: {Avg(10, f.RefreshState):F1} ms",
            $"view refresh (click on a mode, multiplier, language, details):                             {Avg(50, f.QaRefreshView):F1} ms",
            $"whole window painted once:                                                                  {Avg(10, () => Render(f).Dispose()):F1} ms",
            $"one hover animation frame, main button on the cover:                                        {Avg(60, () => primary.DrawToBitmap(bb, new Rectangle(Point.Empty, bb.Size))):F2} ms",
            $"one hover animation frame, footer button:                                                   {Avg(60, () => ghost.DrawToBitmap(gb, new Rectangle(Point.Empty, gb.Size))):F2} ms",
            "budget: 16.7 ms per frame at 60 Hz; hover transitions 110 ms in / 140 ms out (≈ 8 frames), off when Windows animations are off",
        };
        File.WriteAllLines(file, lines);
        foreach (var l in lines) Console.WriteLine("timing: " + l);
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
