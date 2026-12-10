using System.Diagnostics;
using SotfPerfInstaller.Core;
using SotfPerfInstaller.Ui;

namespace SotfPerfInstaller;

/// <summary>
/// The setup window (code-only WinForms, owner-drawn dark theme, RU/EN). All work is done by Core (<see cref="ModInstaller"/>,
/// <see cref="RedLoaderSetup"/>, <see cref="Downloads"/>, <see cref="Gpu"/>); this class only shows state and starts operations.
/// </summary>
internal sealed class MainForm : Form
{
    private readonly SetupContext _ctx;
    private readonly Banner _banner = new();
    private readonly FlatButton _lang = new("EN", ButtonKind.Secondary);
    private readonly Card _cGame = new(), _cGpu = new(), _cFg = new(), _cComp = new();
    private readonly InputBox _path = new();
    private readonly FlatButton _browse = new(""), _detect = new(""), _rlInstall = new("", ButtonKind.Primary);
    private readonly StatusLine _sGame = new(), _sRl = new(), _sInst = new();
    private readonly StatusLine[] _sAdapters = { new(Dot.Info), new(Dot.Info), new(Dot.Info) };
    private readonly StatusLine _sHags = new(), _sDlss = new(), _sFsr = new(), _sGpuNote = new(Dot.None, 8.5f) { TextColor = Theme.Dim };
    private readonly OptionTile _tOff = new() { Accent = Theme.Dim }, _tDlss = new() { Accent = Theme.Green }, _tFsr = new() { Accent = Theme.Red };
    private readonly StatusLine _lMul = new(Dot.None, 9f) { TextColor = Theme.Dim }, _fgNote = new(Dot.None, 8.5f) { TextColor = Theme.Dim };
    private readonly FlatButton[] _mulButtons = ModConfig.Multipliers.Select(m => new FlatButton(m == "auto" ? "auto" : "x" + m, ButtonKind.Segment) { Tag = m }).ToArray();
    private readonly FlatButton _apply = new("", ButtonKind.Secondary);
    private readonly StatusLine _sVersion = new(), _sFiles = new(), _sSl = new(), _sFsrDlls = new(), _sEmerg = new();
    private readonly FlatButton _slPick = new("", ButtonKind.Ghost);
    private readonly FlatButton _primary = new("", ButtonKind.Primary), _repair = new(""), _uninstall = new(""), _rollback = new(""), _emergency = new("");
    private readonly FlatButton _readme = new("README", ButtonKind.Ghost), _licenses = new("", ButtonKind.Ghost);
    private readonly ThinProgress _progress = new();
    private readonly LogView _log = new();
    private readonly ToolTip _tip = new() { InitialDelay = 300 };
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 350 };

    private string _fg = "Off", _mul = "2";
    private bool _touched, _busy;
    private string? _slSource;
    private Txt? _slFailure;
    private readonly List<GpuAdapter> _gpus;
    private readonly int _hags;
    private readonly TechState _dlss, _fsr;
    private GameCheck? _check;
    private InstalledInfo _info = new(null, "none", null, false);
    private ModInstaller.VerifyReport? _verify;

    private (string Real, string Shown)? _alias;
    private readonly List<(string From, string To)> _display = new();
    internal string GameDir
    {
        get { var t = _path.Box.Text.Trim(); return _alias is { } a && t == a.Shown ? a.Real : t; }
        set => _path.Box.Text = _alias is { } a && value == a.Real ? a.Shown : value;
    }

    /// <summary>Screenshot mode: shows <paramref name="shown"/> instead of the real (temp) game path and rewrites test URLs.</summary>
    internal void SetDisplayAlias(string real, string shown, params (string From, string To)[] more)
    {
        _alias = (real, shown);
        _display.Clear(); _display.Add((real, shown)); _display.AddRange(more);
    }

    private string Disp(string text) { foreach (var (f, t) in _display) text = text.Replace(f, t); return text; }
    internal LogView LogControl => _log;

    public MainForm(SetupContext ctx, string? gameDir = null, bool autoDetect = true)
    {
        _ctx = ctx;
        Text = "Sons of the Forest Performance Overhaul — Setup 0.6.0 Beta";
        BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.Ui(9.5f);
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(1120), S(820)); MinimumSize = SizeFromClientSize(new Size(S(1000), S(760)));
        DoubleBuffered = true;
        using (var ico = typeof(MainForm).Assembly.GetManifestResourceStream("asset\\app.ico")) if (ico != null) Icon = new Icon(ico);

        _gpus = Gpu.Adapters(); _hags = Gpu.Hags();
        (_dlss, _fsr) = Gpu.Evaluate(_gpus, _hags);

        Controls.AddRange(new Control[] { _banner, _cGame, _cGpu, _cFg, _cComp, _primary, _repair, _uninstall, _rollback, _emergency, _readme, _licenses, _progress, _log });
        _banner.Controls.Add(_lang);
        _cGame.Controls.AddRange(new Control[] { _path, _browse, _detect, _sGame, _sRl, _rlInstall, _sInst });
        _cGpu.Controls.AddRange(_sAdapters); _cGpu.Controls.AddRange(new Control[] { _sHags, _sDlss, _sFsr, _sGpuNote });
        _cFg.Controls.AddRange(new Control[] { _tOff, _tDlss, _tFsr, _lMul, _apply, _fgNote }); _cFg.Controls.AddRange(_mulButtons);
        _cComp.Controls.AddRange(new Control[] { _sVersion, _sFiles, _sSl, _slPick, _sFsrDlls, _sEmerg });

        _lang.Click += (_, _) => { L.Ru = !L.Ru; ApplyTexts(); };
        _browse.Click += (_, _) => Browse();
        _detect.Click += (_, _) => Detect(true);
        _path.Box.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _debounce.Tick += (_, _) => { _debounce.Stop(); RefreshState(); };
        _tOff.Chosen += (_, _) => Choose("Off");
        _tDlss.Chosen += (_, _) => Choose("DLSSG");
        _tFsr.Chosen += (_, _) => Choose("FSR");
        foreach (var b in _mulButtons) b.Click += (_, _) => { if (!b.Enabled) return; _mul = (string)b.Tag!; _touched = true; RefreshState(); };
        _apply.Click += (_, _) => { var d = GameDir; var f = _fg; var m = _mul; Run(L.T("Сохранение настроек", "Saving settings"), i => { i.SaveSettings(d, f, m); _touched = false; }); };
        _rlInstall.Click += (_, _) => InstallRedLoaderOnly();
        _slPick.Click += (_, _) => PickStreamline();
        _primary.Click += (_, _) => Install(Variant.Current);
        _rollback.Click += (_, _) => Install(Variant.Rollback051);
        _repair.Click += (_, _) => Repair();
        _uninstall.Click += (_, _) => Uninstall();
        _emergency.Click += (_, _) => Emergency();
        _readme.Click += (_, _) => ShowDocs(false);
        _licenses.Click += (_, _) => ShowDocs(true);

        if (ctx.Error != null) Log("ОШИБКА / ERROR: " + ctx.Error);
        if (gameDir != null) GameDir = gameDir;
        else if (autoDetect) Shown += (_, _) => Detect(false);
        ApplyTexts();
    }

    private int S(int px) => (int)Math.Round(px * DeviceDpi / 96.0);

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitleBar(Handle); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); DoLayout(); }

    // ------------------------------------------------------------------ layout
    private void DoLayout()
    {
        if (_cGame == null) return;
        int W = ClientSize.Width, H = ClientSize.Height, M = S(16), G = S(12);
        _banner.SetBounds(0, 0, W, S(118));
        _lang.SetBounds(W - S(70), S(14), S(52), S(28));
        int colW = (W - 2 * M - G) / 2, xl = M, xr = M + colW + G, y = S(118) + M;
        int p = S(14), top = S(44), bw = S(96), iw = colW - 2 * p;

        // game card (every text line is measured: long texts wrap and the card grows)
        _path.SetBounds(p, top, iw - 2 * bw - S(12), S(32));
        _browse.SetBounds(_path.Right + S(6), top, bw, S(32));
        _detect.SetBounds(_browse.Right + S(6), top, bw, S(32));
        int gy = top + S(42);
        gy = Line(_sGame, p, gy, iw);
        int rlw = _rlInstall.Visible ? Math.Min(S(230), _rlInstall.PreferredTextWidth()) : 0;
        int rlTop = gy;
        gy = Math.Max(Line(_sRl, p, gy, iw - (rlw > 0 ? rlw + S(10) : 0)), rlw > 0 ? gy + S(34) : 0);
        _rlInstall.SetBounds(p + iw - rlw, rlTop - S(2), rlw, S(30));
        gy = Line(_sInst, p, gy, iw);
        int gameH = gy + S(8);

        // GPU card
        int vy = top;
        foreach (var a in _sAdapters) if (a.Visible) vy = Line(a, p, vy, iw);
        vy = Line(_sHags, p, vy + S(2), iw);
        vy = Line(_sDlss, p, vy + S(2), iw);
        vy = Line(_sFsr, p, vy, iw);
        vy = Line(_sGpuNote, p, vy + S(2), iw);
        int gpuH = vy + S(8);
        int row1 = Math.Max(gameH, gpuH);
        _cGame.SetBounds(xl, y, colW, row1); _cGpu.SetBounds(xr, y, colW, row1);
        y += row1 + G;

        // frame generation card
        int tw = (iw - 2 * S(8)) / 3;
        _tOff.SetBounds(p, top, tw, S(76)); _tDlss.SetBounds(p + tw + S(8), top, tw, S(76)); _tFsr.SetBounds(p + 2 * (tw + S(8)), top, tw, S(76));
        int my = top + S(86);
        _lMul.SetBounds(p, my + S(6), S(150), S(22));
        int mx = p + S(150);
        foreach (var b in _mulButtons) { b.SetBounds(mx, my, S(54), S(30)); mx += S(58); }
        int aw = Math.Max(S(110), _apply.PreferredTextWidth());
        _apply.SetBounds(p + iw - aw, my, aw, S(30));
        int fgH = Line(_fgNote, p, my + S(40), iw) + S(8);

        // components card
        int cy = top;
        cy = Line(_sVersion, p, cy, iw);
        cy = Line(_sFiles, p, cy, iw);
        cy = Line(_sSl, p, cy, iw);
        if (_slPick.Visible) { _slPick.SetBounds(p + S(14), cy - S(2), Math.Min(iw, _slPick.PreferredTextWidth(20)), S(24)); cy += S(26); }
        cy = Line(_sFsrDlls, p, cy, iw);
        cy = Line(_sEmerg, p, cy, iw);
        int compH = cy + S(8);
        int row2 = Math.Max(fgH, compH);
        _cFg.SetBounds(xl, y, colW, row2); _cComp.SetBounds(xr, y, colW, row2);
        y += row2 + G;

        // actions
        int ax = M, ah = S(40);
        foreach (var b in new[] { _primary, _repair, _uninstall, _rollback, _emergency })
        {
            int w = Math.Max(b == _primary ? S(230) : S(120), b.PreferredTextWidth(b == _primary ? 40 : 26));
            b.SetBounds(ax, y, w, ah); ax += w + S(8);
        }
        int lw = _licenses.PreferredTextWidth(16), rw = _readme.PreferredTextWidth(16);
        _licenses.SetBounds(W - M - lw, y, lw, ah); _readme.SetBounds(_licenses.Left - rw - S(4), y, rw, ah);
        y += ah + S(10);
        _progress.SetBounds(M, y, W - 2 * M, S(4)); y += S(4) + S(10);
        _log.SetBounds(M, y, W - 2 * M, Math.Max(S(90), H - y - M));
    }

    /// <summary>Places a status line at (x, y) with the height its wrapped text needs; returns the y below it.</summary>
    private int Line(StatusLine s, int x, int y, int w)
    {
        int indent = s.Dot != Dot.None ? S(22) : 0;
        int h = Math.Max(S(20), TextRenderer.MeasureText(s.Text.Length == 0 ? " " : s.Text, s.Font, new Size(Math.Max(20, w - indent), int.MaxValue),
                                                         TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(3));
        s.SetBounds(x, y, w, h);
        return y + h + S(3);
    }

    // ------------------------------------------------------------------ texts + state
    private void ApplyTexts()
    {
        _lang.Text = L.Ru ? "EN" : "RU";
        _cGame.Title = L.T("Игра", "Game"); _cGpu.Title = L.T("Видеокарта", "Graphics card");
        _cFg.Title = L.T("Генерация кадров", "Frame generation"); _cComp.Title = L.T("Компоненты", "Components");
        _browse.Text = L.T("Обзор…", "Browse…"); _detect.Text = L.T("Найти", "Detect");
        _lMul.Text = L.T("Множитель кадров:", "Frame multiplier:");
        _apply.Text = L.T("Применить", "Apply");
        _slPick.Text = L.T("Указать локальный Streamline SDK (zip / папка)…", "Use a local Streamline SDK (zip / folder)…");
        _repair.Text = L.T("Восстановить", "Repair"); _uninstall.Text = L.T("Удалить", "Uninstall");
        _rollback.Text = L.T("Откат на 0.5.1", "Roll back to 0.5.1");
        _licenses.Text = L.T("Лицензии", "Licenses");
        _tOff.Text = L.T("Выкл.", "Off");
        _tDlss.Text = "NVIDIA DLSS"; _tFsr.Text = "AMD FSR";
        RefreshState();
        foreach (Control c in Controls) c.Invalidate(true);
    }

    internal void RefreshState()
    {
        var dir = GameDir;
        bool exists = dir.Length > 0 && Directory.Exists(dir);
        _check = exists ? GameLocator.Check(dir) : null;
        _info = exists ? ModInstaller.Detect(dir) : new(null, "none", null, false);
        _verify = exists && _info.Manifest != null ? ModInstaller.VerifyDetailed(dir) : null;
        bool sotf = _check is { IsSotf: true };

        // game card
        Set(_sGame, !exists ? Dot.Warn : sotf ? Dot.Ok : Dot.Error,
            !exists ? L.T("Укажите папку игры (Steam: Sons Of The Forest)", "Choose the game folder (Steam: Sons Of The Forest)")
                    : sotf ? L.T("Sons of the Forest найдена", "Sons of the Forest found") : L.T("В папке нет SonsOfTheForest.exe", "No SonsOfTheForest.exe in this folder"));
        var rl = _check?.RedLoader;
        Set(_sRl, rl switch { RedLoaderState.Ok => Dot.Ok, RedLoaderState.UnknownVersion => Dot.Warn, null => Dot.None, _ => Dot.Error },
            rl switch
            {
                RedLoaderState.Ok => $"RedLoader {_check!.RedLoaderVersion} — OK",
                RedLoaderState.UnknownVersion => L.T("RedLoader найден, версия не определена", "RedLoader found, version unknown"),
                RedLoaderState.WrongVersion => L.T($"RedLoader {_check!.RedLoaderVersion}: нужна 0.8.x (другие моды могут зависеть от неё — замена только по вашему решению)",
                                                   $"RedLoader {_check!.RedLoaderVersion}: 0.8.x required (other mods may depend on it — replaced only if you choose)"),
                RedLoaderState.Missing => L.T("RedLoader не установлен — нужен 0.8.6 (LGPL-2.1, официальный релиз GitHub)", "RedLoader not installed — 0.8.6 required (LGPL-2.1, official GitHub release)"),
                _ => "RedLoader: —",
            });
        _rlInstall.Visible = sotf && rl is RedLoaderState.Missing or RedLoaderState.WrongVersion;
        _rlInstall.Text = rl == RedLoaderState.Missing ? L.T("Установить RedLoader 0.8.6", "Install RedLoader 0.8.6") : L.T("Заменить на 0.8.6…", "Replace with 0.8.6…");
        Set(_sInst, _info.Present ? (_info.IsCurrent ? Dot.Ok : Dot.Warn) : Dot.Info,
            _info.Present ? L.T($"Мод установлен: {_info.Version} ({SourceText()})", $"Mod installed: {_info.Version} ({SourceText()})")
                          : L.T("Мод не установлен", "Mod not installed"));
        _banner.Installed = _info.Present ? L.T("Установлено: ", "Installed: ") + _info.Version : exists ? L.T("Не установлено", "Not installed") : "";
        _banner.InstalledDot = _info.IsCurrent ? Dot.Ok : _info.Present ? Dot.Warn : Dot.Info;

        // GPU card
        for (int i = 0; i < _sAdapters.Length; i++)
        {
            _sAdapters[i].Visible = i < Math.Max(1, _gpus.Count);
            if (i < _gpus.Count)
                Set(_sAdapters[i], Dot.Info, $"{_gpus[i].Name}  ·  {_gpus[i].VramBytes / 1073741824.0:0.#} GB  ·  {(_gpus[i].D3D12 ? "DirectX 12" : L.T("без DirectX 12", "no DirectX 12"))}");
            else if (i == 0) Set(_sAdapters[0], Dot.Warn, L.T("Видеокарта не определена", "Graphics card not detected"));
        }
        Set(_sHags, _hags == 2 ? Dot.Ok : _hags == 1 ? Dot.Error : Dot.Warn,
            _hags == 2 ? L.T("Аппаратное планирование GPU (HAGS): включено", "Hardware-accelerated GPU scheduling (HAGS): on")
            : _hags == 1 ? L.T("HAGS выключено — нужно для NVIDIA DLSS FG", "HAGS off — required for NVIDIA DLSS FG")
            : L.T("HAGS: состояние не определено", "HAGS: state unknown"));
        Set(_sDlss, _dlss.Available ? Dot.Ok : Dot.Error, "NVIDIA DLSS Frame Generation — " + L.T(_dlss.Status));
        Set(_sFsr, _fsr.Available ? Dot.Ok : Dot.Error, "AMD FSR Frame Generation — " + L.T(_fsr.Status));
        _sGpuNote.Text = "AMD FSR: " + L.T(_fsr.Note) + ".";

        // frame generation card
        if (!_touched && exists && ModConfig.ReadFrameGeneration(dir) is { } cfgFg) { _fg = cfgFg; _mul = ModConfig.ReadFrameMultiplier(dir) ?? "2"; }
        bool slPresent = exists && ThirdParty.StreamlineFiles.All(n => File.Exists(Path.Combine(dir, ThirdParty.SlFolder, n)));
        Txt? dlssLock = !_dlss.Available ? _dlss.Status : (_slFailure != null && !slPresent && _info.Present) ? _slFailure : null;
        _tOff.Subtitle = L.T("оригинальный рендер, без хуков", "original rendering, no hooks");
        _tDlss.Subtitle = dlssLock != null ? L.T("недоступно", "unavailable") : _dlss.Multipliers.Contains("4") ? L.T("до x4 · GeForce RTX 50", "up to x4 · GeForce RTX 50") : L.T("x2 · GeForce RTX 40", "x2 · GeForce RTX 40");
        _tFsr.Subtitle = _fsr.Available ? L.T("x2 · видеокарты DirectX 12", "x2 · DirectX 12 GPUs") : L.T("недоступно", "unavailable");
        _tDlss.Locked = dlssLock != null; _tFsr.Locked = !_fsr.Available;
        _tip.SetToolTip(_tDlss, dlssLock != null ? L.T(dlssLock) : L.T(_dlss.Status));
        _tip.SetToolTip(_tFsr, L.T(_fsr.Status) + "\n" + L.T(_fsr.Note));
        if ((_fg == "DLSSG" && _tDlss.Locked) || (_fg == "FSR" && _tFsr.Locked)) _fg = "Off";
        _tOff.Selected = _fg == "Off"; _tDlss.Selected = _fg == "DLSSG"; _tFsr.Selected = _fg == "FSR";
        var allowed = _fg == "DLSSG" ? _dlss.Multipliers : _fg == "FSR" ? new[] { "2" } : Array.Empty<string>();
        if (allowed.Length > 0 && !allowed.Contains(_mul)) _mul = "2";
        foreach (var b in _mulButtons) { b.Enabled = allowed.Contains((string)b.Tag!); b.Selected = b.Enabled && (string)b.Tag! == _mul; }
        _fgNote.Text = _fg switch
        {
            "DLSSG" => L.T(_dlss.Note),
            "FSR" => L.T("AMD FSR: только x2. ", "AMD FSR: x2 only. ") + L.T(_fsr.Note),
            _ => L.T("Мод не ставит графических хуков (оригинальный путь рендера). Выбор меняется и в игре: Настройки > Графика.",
                     "The mod installs no graphics hooks (original rendering path). Also selectable in-game: Options > Graphics."),
        } + (dlssLock == null ? "" : "\n" + (dlssLock == _slFailure
            ? L.T("NVIDIA DLSS: библиотеки Streamline не установлены (причина — в «Компоненты»); «Восстановить» повторит загрузку.",
                  "NVIDIA DLSS: Streamline DLLs not installed (reason under \"Components\"); \"Repair\" retries the download.")
            : "NVIDIA DLSS: " + L.T(dlssLock)));
        _fgNote.Text = Disp(_fgNote.Text);
        _apply.Visible = _info.Present; _apply.Enabled = !_busy && _info.Present && _touched;

        // components card
        Set(_sVersion, Dot.Info, _info.Present
            ? L.T($"Версия: {_info.Version} → {KnownBuilds.Current}", $"Version: {_info.Version} → {KnownBuilds.Current}")
            : L.T($"Будет установлена версия {KnownBuilds.Current}", $"Version {KnownBuilds.Current} will be installed"));
        if (_verify == null) Set(_sFiles, _info.Present ? Dot.Warn : Dot.None, _info.Present
            ? L.T("Файлы: без манифеста установщика (ручная установка / переключатель) — «Обновить» возьмёт их под контроль", "Files: no setup manifest (manual / switcher install) — \"Update\" takes them over")
            : L.T("Файлы мода: —", "Mod files: —"));
        else if (_verify.Missing.Count + _verify.Corrupt.Count == 0) Set(_sFiles, Dot.Ok, L.T($"Файлы мода: все {_verify.Ok} в порядке (SHA-256)", $"Mod files: all {_verify.Ok} OK (SHA-256)"));
        else Set(_sFiles, Dot.Error, L.T($"Файлы мода: нет {_verify.Missing.Count}, повреждено {_verify.Corrupt.Count} — нажмите «Восстановить»",
                                       $"Mod files: {_verify.Missing.Count} missing, {_verify.Corrupt.Count} damaged — click \"Repair\""));
        if (slPresent) Set(_sSl, Dot.Ok, L.T("NVIDIA Streamline 2.14.16: установлен (проверяется SHA-256 и подпись NVIDIA)", "NVIDIA Streamline 2.14.16: installed (SHA-256 + NVIDIA signature checked)"));
        else if (!_dlss.Available) Set(_sSl, Dot.None, L.T("NVIDIA Streamline: не нужен для этой видеокарты", "NVIDIA Streamline: not needed for this graphics card"));
        else if (_slFailure != null) Set(_sSl, Dot.Error, L.T(_slFailure));
        else if (_slSource != null) Set(_sSl, Dot.Info, L.T($"NVIDIA Streamline 2.14.16: будет взят из {_slSource}", $"NVIDIA Streamline 2.14.16: will be taken from {_slSource}"));
        else Set(_sSl, Dot.Info, L.T("NVIDIA Streamline 2.14.16: не входит в пакет (лицензия NVIDIA) — при установке загружается официальный релиз с github.com/NVIDIA-RTX/Streamline (только нужные ~8 МБ)",
                                     "NVIDIA Streamline 2.14.16: not bundled (NVIDIA license) — downloaded during install from the official github.com/NVIDIA-RTX/Streamline release (only the needed ~8 MB)"));
        _slPick.Visible = _dlss.Available && !slPresent;
        Set(_sFsrDlls, Dot.Ok, L.T("AMD FSR SDK 2.4.0: в составе установщика (подпись AMD проверяется)", "AMD FSR SDK 2.4.0: included (AMD signature checked)"));
        bool off = exists && ModInstaller.IsEmergencyDisabled(dir);
        Set(_sEmerg, off ? Dot.Warn : Dot.Ok, off ? L.T("Аварийно отключён: при запуске игры мод не ставит хуков", "Emergency-disabled: the mod installs no hooks at game start")
                                                   : L.T("Аварийное отключение: нет", "Emergency disable: no"));

        // actions
        _primary.Text = !_info.Present ? L.T("Установить 0.6.0 Beta", "Install 0.6.0 Beta") : _info.IsCurrent ? L.T("Переустановить", "Reinstall") : L.T("Обновить до 0.6.0 Beta", "Update to 0.6.0 Beta");
        _emergency.Text = off ? L.T("Включить мод", "Re-enable mod") : L.T("Аварийно отключить", "Emergency disable");
        _primary.Enabled = !_busy && sotf && _ctx.Current != null && rl != RedLoaderState.WrongVersion;
        _repair.Enabled = !_busy && _info.Manifest != null && _info.Source == "setup";
        _uninstall.Enabled = !_busy && _info.Present;
        _rollback.Enabled = !_busy && sotf && _ctx.Rollback != null && !_info.IsRollback && rl is RedLoaderState.Ok or RedLoaderState.UnknownVersion;
        _emergency.Enabled = !_busy && _info.Present;
        foreach (var c in new Control[] { _browse, _detect, _rlInstall, _slPick, _lang }) c.Enabled = !_busy;
        _path.Box.ReadOnly = _busy;
        DoLayout();
        Invalidate(true);
    }

    private string SourceText() => _info.Source switch
    {
        "setup" => L.T("этим установщиком", "by this setup"),
        "install.ps1" => L.T("скриптом install.ps1", "by install.ps1"),
        "switcher" => L.T("переключателем 0.6 (.devbuild)", "by the 0.6 switcher (.devbuild)"),
        _ => L.T("вручную, без манифеста", "manually, no manifest"),
    };

    private void Set(StatusLine s, Dot d, string text) { s.Dot = d; s.Text = Disp(text); }

    private void Choose(string fg) { _fg = fg; _touched = true; RefreshState(); }

    // ------------------------------------------------------------------ actions
    private void Detect(bool verbose)
    {
        var games = GameLocator.FindGames();
        if (games.Count == 0) { Log(L.T("Игра не найдена в библиотеках Steam — укажите папку кнопкой «Обзор…»", "Game not found in the Steam libraries — choose the folder with \"Browse…\"")); return; }
        GameDir = games[0];
        Log(L.T("Найдено (Steam): ", "Found (Steam): ") + string.Join("; ", games));
        RefreshState();
    }

    private void Browse()
    {
        using var dlg = new FolderBrowserDialog { Description = L.T("Папка Sons of the Forest", "Sons of the Forest folder"), UseDescriptionForTitle = true, SelectedPath = GameDir };
        if (dlg.ShowDialog(this) == DialogResult.OK) { GameDir = dlg.SelectedPath; RefreshState(); }
    }

    private void PickStreamline()
    {
        using var dlg = new OpenFileDialog
        {
            Title = L.T("Streamline SDK 2.14.16: архив streamline-sdk-v2.14.16.zip (или отмена — выбрать папку)", "Streamline SDK 2.14.16: streamline-sdk-v2.14.16.zip (or cancel to pick a folder)"),
            Filter = "Streamline SDK (*.zip)|*.zip", CheckFileExists = true,
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) _slSource = dlg.FileName;
        else
        {
            using var fd = new FolderBrowserDialog { Description = L.T("Папка Streamline SDK 2.14.16 (корень или bin\\x64)", "Streamline SDK 2.14.16 folder (root or bin\\x64)"), UseDescriptionForTitle = true };
            if (fd.ShowDialog(this) != DialogResult.OK) return;
            _slSource = fd.SelectedPath;
        }
        _slFailure = null;
        Log("Streamline SDK: " + _slSource);
        RefreshState();
    }

    private void Install(Variant v)
    {
        var dir = GameDir;
        bool needRl = _check?.RedLoader == RedLoaderState.Missing;
        if (needRl && !DarkDialog.Ask(this, "RedLoader 0.8.6",
                L.T("Для мода нужен загрузчик модов RedLoader 0.8.6 (LGPL-2.1). Скачать официальный релиз с github.com/ToniMacaroni/RedLoader (~35 МБ, SHA-256 проверяется) и установить в папку игры?\n\n",
                    "The mod needs the RedLoader 0.8.6 mod loader (LGPL-2.1). Download the official release from github.com/ToniMacaroni/RedLoader (~35 MB, SHA-256 checked) and install it into the game folder?\n\n")
                + L.T(RedLoaderSetup.FirstStartNote), L.T("Скачать и установить", "Download and install"), L.T("Отмена", "Cancel"))) return;
        if (v == Variant.Rollback051 && !DarkDialog.Ask(this, L.T("Откат на 0.5.1", "Roll back to 0.5.1"),
                L.T("Вернуть предыдущую версию 0.5.1 (только NVIDIA DLSS, без AMD FSR)? Ваш файл настроек сохранится; FSR будет заменён на «Выкл.». Резервная копия текущих файлов — в SotfPerfOverhaul.backup.",
                    "Return to the previous version 0.5.1 (NVIDIA DLSS only, no AMD FSR)? Your settings file is kept; FSR becomes Off. A backup of the current files goes to SotfPerfOverhaul.backup."),
                L.T("Откатить", "Roll back"), L.T("Отмена", "Cancel"))) return;
        var o = new InstallOptions
        {
            GameDir = dir, Variant = v, StreamlineSource = _slSource, WantStreamline = _dlss.Available,
            FrameGeneration = _fg, FrameMultiplier = _mul, ApplySettings = _touched || !_info.Present,
            ConfirmNvidiaDownload = ConfirmNvidiaDownload,
        };
        Run(v == Variant.Rollback051 ? L.T("Откат на 0.5.1", "Roll back to 0.5.1") : _primary.Text, i =>
        {
            if (needRl) InstallRedLoader(dir, allowReplace: false);
            var r = i.Install(o);
            _slFailure = r.DlssAvailable || !_dlss.Available ? null : r.DlssReason;
            _touched = false;
            Ui(() => DarkDialog.Info(this, L.T("Готово", "Done"),
                L.T($"Установлена версия {r.Version}. Генерация кадров: {r.FrameGeneration}. NVIDIA DLSS: {(r.DlssAvailable ? "доступен" : "недоступен")}.",
                    $"Installed {r.Version}. Frame generation: {r.FrameGeneration}. NVIDIA DLSS: {(r.DlssAvailable ? "available" : "unavailable")}.")
                + (r.DlssReason != null && _dlss.Available ? "\n\n" + L.T(r.DlssReason) : "")
                + L.T("\n\nВ игре: Настройки > Графика > ГЕНЕРАЦИЯ КАДРОВ.", "\n\nIn game: Options > Graphics > FRAME GENERATION.")));
        });
    }

    private void InstallRedLoaderOnly()
    {
        bool replace = _check?.RedLoader == RedLoaderState.WrongVersion;
        var text = replace
            ? L.T($"Заменить установленный RedLoader {_check?.RedLoaderVersion} на 0.8.6? Другие моды, рассчитанные на вашу версию, могут перестать работать. Заменяемые файлы сохраняются в SotfPerfOverhaul.backup\\redloader-….",
                  $"Replace the installed RedLoader {_check?.RedLoaderVersion} with 0.8.6? Other mods built for your version may stop working. Replaced files are saved to SotfPerfOverhaul.backup\\redloader-….")
            : L.T("Скачать официальный RedLoader 0.8.6 (LGPL-2.1) с github.com/ToniMacaroni/RedLoader и установить в папку игры?", "Download the official RedLoader 0.8.6 (LGPL-2.1) from github.com/ToniMacaroni/RedLoader and install it into the game folder?");
        if (!DarkDialog.Ask(this, "RedLoader 0.8.6", text + "\n\n" + L.T(RedLoaderSetup.FirstStartNote), replace ? L.T("Заменить", "Replace") : L.T("Установить", "Install"), L.T("Отмена", "Cancel"))) return;
        var dir = GameDir;
        Run("RedLoader 0.8.6", _ => InstallRedLoader(dir, replace));
    }

    /// <summary>Background thread: download (or a local zip chosen after a failed download) + install.</summary>
    private void InstallRedLoader(string dir, bool allowReplace)
    {
        var temp = Path.Combine(Path.GetTempPath(), "SotfPerfSetup-rl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string zip;
            try { zip = Downloads.DownloadRedLoader(temp, Log, v => Ui(() => _progress.Value = v)); }
            catch (InstallerException e)
            {
                Log("ОШИБКА / ERROR: " + e.Message);
                string? local = null;
                Ui(() =>
                {
                    if (!DarkDialog.Ask(this, "RedLoader 0.8.6", L.T("Загрузка не удалась: ", "Download failed: ") + e.Message +
                            L.T("\n\nУказать скачанный ранее Redloader.zip (официальный релиз 0.8.6)?", "\n\nUse a previously downloaded Redloader.zip (official 0.8.6 release)?"),
                            L.T("Выбрать файл…", "Choose file…"), L.T("Отмена", "Cancel"))) return;
                    using var dlg = new OpenFileDialog { Filter = "Redloader.zip|*.zip" };
                    if (dlg.ShowDialog(this) == DialogResult.OK) local = dlg.FileName;
                });
                zip = local ?? throw new InstallerException(L.T("RedLoader не установлен: ", "RedLoader not installed: ") + e.Message, "redloader-missing");
            }
            RedLoaderSetup.Install(dir, zip, allowReplace, Log);
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }

    private void Repair()
    {
        var o = new InstallOptions { GameDir = GameDir, StreamlineSource = _slSource, WantStreamline = _dlss.Available, FrameMultiplier = _mul,
                                     ConfirmNvidiaDownload = ConfirmNvidiaDownload };
        Run(L.T("Восстановление", "Repair"), i =>
        {
            var r = i.Repair(o);
            _slFailure = r.DlssAvailable || !_dlss.Available ? null : r.DlssReason;
        });
    }

    private void Uninstall()
    {
        if (!DarkDialog.Ask(this, L.T("Удаление", "Uninstall"),
                L.T("Полностью удалить Sons of the Forest Performance Overhaul вместе с его настройками и резервными копиями установщика? RedLoader, другие моды, русская локализация, настройки графики (SonsGameSettings.cfg, AdvancedSettings.cfg) и сохранения не затрагиваются.",
                    "Completely uninstall Sons of the Forest Performance Overhaul including its settings and the setup's backups? RedLoader, other mods, the Russian localization, graphics settings (SonsGameSettings.cfg, AdvancedSettings.cfg) and saves are not touched."),
                L.T("Удалить", "Uninstall"), L.T("Отмена", "Cancel"))) return;
        var d = GameDir;
        Run(L.T("Удаление", "Uninstall"), i => i.Uninstall(d));
    }

    private void Emergency()
    {
        var d = GameDir;
        if (ModInstaller.IsEmergencyDisabled(d)) Run(L.T("Включение мода", "Re-enable"), i => i.EmergencyEnable(d));
        else Run(L.T("Аварийное отключение", "Emergency disable"), i => i.EmergencyDisable(d));
    }

    /// <summary>Called by the installer on its worker thread right before NVIDIA files would be downloaded: the user must accept
    /// NVIDIA's license terms first (the texts are behind the "Licenses" button). Declined = nothing is downloaded, AMD FSR still works.</summary>
    private bool ConfirmNvidiaDownload() => (bool)Invoke(new Func<bool>(() =>
        DarkDialog.Ask(this, L.T("Лицензия NVIDIA", "NVIDIA license"), L.T(ThirdParty.NvidiaLicenseNotice),
            L.T("Принимаю, скачать", "Accept and download"), L.T("Не принимаю", "Decline"))));

    private void ShowDocs(bool licenses)
    {
        var docs = new List<(string, string)>();
        if (!licenses)
        {
            foreach (var n in L.Ru ? new[] { "README_RU.md", "README_EN.md" } : new[] { "README_EN.md", "README_RU.md" })
                if (SetupContext.Doc(n) is { } t) docs.Add((n, t));
        }
        else foreach (var n in SetupContext.LicenseNames()) if (SetupContext.Doc(n) is { } t) docs.Add((n, t));
        if (docs.Count == 0) { Log(L.T("Документы не встроены в эту сборку", "Documents are not embedded in this build")); return; }
        using var v = new DocViewer(docs);
        v.ShowDialog(this);
    }

    private async void Run(string what, Action<ModInstaller> op)
    {
        _busy = true; _progress.Busy = true; RefreshState();
        Log($"--- {what} ---");
        try
        {
            var inst = _ctx.Installer(Log);
            inst.Progress = v => Ui(() => _progress.Value = v);
            await Task.Run(() => op(inst));
        }
        catch (InstallerException e)
        {
            Log("ОШИБКА / ERROR: " + e.Message);
            if (e.Code == "not-writable" && DarkDialog.Ask(this, L.T("Нет прав на запись", "No write access"),
                    L.T("Папка игры защищена от записи (например, Program Files). Перезапустить установщик от имени администратора?",
                        "The game folder is write-protected (e.g. Program Files). Restart the setup as administrator?"),
                    L.T("Перезапустить", "Restart"), L.T("Отмена", "Cancel")))
                RestartAsAdmin();
            else DarkDialog.Info(this, what, e.Message);
        }
        catch (Exception e) { Log("ОШИБКА / ERROR: " + e); DarkDialog.Info(this, what, e.Message); }
        finally { _busy = false; _progress.Busy = false; RefreshState(); }
    }

    private void RestartAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--game \"{GameDir}\" --lang {(L.Ru ? "ru" : "en")}") { UseShellExecute = true, Verb = "runas" });
            Close();
        }
        catch (Exception e) { Log(L.T("Перезапуск отменён: ", "Restart cancelled: ") + e.Message); }
    }

    internal void Log(string line)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(new Action(() => Log(line))); return; }
        _log.Add(Disp(line));
    }

    private void Ui(Action a) { if (InvokeRequired) Invoke(a); else a(); }

    // ------------------------------------------------------------------ screenshot mode helpers
    internal void SimulateAfterInstall(InstallResult r) { _slFailure = r.DlssAvailable || !_dlss.Available ? null : r.DlssReason; _touched = false; RefreshState(); }
    internal void Select(string fg, string mul) { _fg = fg; _mul = mul; _touched = true; RefreshState(); }
    internal ModInstaller NewInstaller() => _ctx.Installer(Log);
    internal TechState Dlss => _dlss;
}
