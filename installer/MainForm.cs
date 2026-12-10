using System.Diagnostics;
using SotfPerfInstaller.Core;
using SotfPerfInstaller.Ui;

namespace SotfPerfInstaller;

/// <summary>
/// The setup window, design «Showcase» (code-only WinForms, owner-drawn, RU/EN): the game's key art as the cover with one main
/// action, the frame-generation modes as large words, a ready check, quiet maintenance actions in the footer, and a details view
/// (components + log). All work is done by Core (<see cref="ModInstaller"/>, <see cref="RedLoaderSetup"/>, <see cref="Downloads"/>,
/// <see cref="Gpu"/>); this class only shows state and starts operations.
/// </summary>
internal sealed class MainForm : Form
{
    private readonly SetupContext _ctx;

    // cover
    private readonly Hero _hero = new();
    private readonly FlatButton _primary = new("", ButtonKind.Primary), _second = new("", ButtonKind.Ghost);
    private readonly SegBox _langBox = new() { Fill = Color.FromArgb(200, 12, 17, 22), SegmentWidth = 64 };
    private readonly FlatButton _langRu = new("Русский", ButtonKind.Segment, 9f), _langEn = new("English", ButtonKind.Segment, 9f);
    private readonly StatusLine _note = new(Dot.None, 10f) { Wrap = true };
    private readonly FlatButton _noteLink = new("", ButtonKind.Link, 9.5f);

    // modes
    private readonly ModeTab _tOff = new(), _tDlss = new(), _tFsr = new();
    private readonly StatusLine _lMul = new(Dot.None, 9.5f) { TextColor = Theme.Muted, Wrap = false };
    private readonly SegBox _mulBox = new();
    private readonly FlatButton[] _mulButtons = ModConfig.Multipliers.Select(m => new FlatButton(m == "auto" ? "" : "×" + m, ButtonKind.Segment) { Tag = m }).ToArray();
    private readonly FlatButton _apply = new("", ButtonKind.Secondary, 9.5f);
    private readonly StatusLine _fgNote = new(Dot.None, 9f) { TextColor = Theme.Muted };

    // ready check
    private readonly StatusLine _readyTitle = new(Dot.None, 12f, Theme.Face.Head) { Wrap = false };
    private readonly StatusLine _rGame = new(Dot.Ok), _rRl = new(Dot.Ok), _rGpu = new(Dot.Ok), _rHags = new(Dot.Ok), _rFiles = new(Dot.Ok);
    private readonly FlatButton _detect = new("", ButtonKind.Link, 9f), _browse = new("", ButtonKind.Link, 9f),
                                _rlInstall = new("", ButtonKind.Link, 9f);

    // footer
    private readonly FlatButton _repair = new("", ButtonKind.Ghost) { Glyph = Theme.Glyph.Repair }, _emergency = new("", ButtonKind.Ghost) { Glyph = Theme.Glyph.Power },
                                _rollback = new("", ButtonKind.Ghost) { Glyph = Theme.Glyph.Undo }, _uninstall = new("", ButtonKind.Ghost) { Glyph = Theme.Glyph.Delete },
                                _details = new("", ButtonKind.Ghost) { Glyph = Theme.Glyph.Log }, _readme = new("", ButtonKind.Ghost), _licenses = new("", ButtonKind.Ghost);

    // details view: components + log
    private readonly StatusLine _compTitle = new(Dot.None, 12f, Theme.Face.Head) { Wrap = false }, _logTitle = new(Dot.None, 12f, Theme.Face.Head) { Wrap = false };
    private readonly StatusLine _sVersion = new(Dot.Info, 9f), _sFiles = new(Dot.Ok, 9f), _sSl = new(Dot.Info, 9f), _sFsrDlls = new(Dot.Ok, 9f), _sEmerg = new(Dot.Ok, 9f);
    private readonly FlatButton _slPick = new("", ButtonKind.Link, 9f);
    private readonly LogView _log = new();

    private readonly ToolTip _tip = new() { InitialDelay = 300, AutoPopDelay = 20000 };

    private enum Main { Install, Play, Enable }
    private Main _main;
    private string _fg = "Off", _mul = "2";
    private bool _touched, _busy, _showDetails;
    private string? _slSource;
    private Txt? _slFailure;
    private (Dot Dot, string Title, string Sub)? _result;
    private string _busyWhat = "";
    private readonly List<GpuAdapter> _gpus;
    private readonly int _hags;
    private readonly TechState _dlss, _fsr;
    private GameCheck? _check;
    private InstalledInfo _info = new(null, "none", null, false);
    private ModInstaller.VerifyReport? _verify;

    private string _gameDir = "";
    private readonly List<(string From, string To)> _display = new();
    internal string GameDir { get => _gameDir.Trim(); set => _gameDir = value ?? ""; }

    /// <summary>Screenshot mode: shows <paramref name="shown"/> instead of the real (temp) game path and rewrites test URLs.</summary>
    internal void SetDisplayAlias(string real, string shown, params (string From, string To)[] more)
    {
        _display.Clear(); _display.Add((real, shown)); _display.AddRange(more);
    }

    private string Disp(string text) { foreach (var (f, t) in _display) text = text.Replace(f, t); return text; }
    internal LogView LogControl => _log;

    public MainForm(SetupContext ctx, string? gameDir = null, bool autoDetect = true)
    {
        _ctx = ctx;
        BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.Make(Theme.Face.Ui, 9.75f, Theme.DpiOf(this));
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;   // a composed screen: stretching it only adds empty space
        ClientSize = new Size(S(1040), S(620));
        DoubleBuffered = true;
        using (var ico = typeof(MainForm).Assembly.GetManifestResourceStream("asset\\app.ico")) if (ico != null) Icon = new Icon(ico);

        _gpus = Gpu.Adapters(); _hags = Gpu.Hags();
        (_dlss, _fsr) = Gpu.Evaluate(_gpus, _hags);

        _langBox.Add(_langRu, _langEn);
        _hero.Controls.AddRange(new Control[] { _primary, _second, _note, _noteLink, _langBox });
        _mulBox.Add(_mulButtons);
        Controls.AddRange(new Control[]
        {
            _hero, _tOff, _tDlss, _tFsr, _lMul, _mulBox, _apply, _fgNote,
            _readyTitle, _rGame, _detect, _browse, _rRl, _rlInstall, _rGpu, _rHags, _rFiles,
            _compTitle, _sVersion, _sFiles, _sSl, _slPick, _sFsrDlls, _sEmerg, _logTitle, _log,
            _repair, _emergency, _rollback, _uninstall, _details, _readme, _licenses,
        });
        foreach (var link in new Control[] { _detect, _browse, _rlInstall, _slPick }) link.BringToFront();
        // keyboard order follows the reading order: cover action, modes, multiplier, ready check, footer
        int tab = 0;
        foreach (var c in new Control[] { _primary, _second, _noteLink, _tOff, _tDlss, _tFsr }) c.TabIndex = tab++;
        foreach (var b in _mulButtons) b.TabIndex = tab++;
        foreach (var c in new Control[] { _apply, _detect, _browse, _rlInstall, _slPick, _repair, _emergency, _rollback, _uninstall, _details, _readme, _licenses, _langRu, _langEn }) c.TabIndex = tab++;
        AcceptButton = _primary;

        _langRu.Click += (_, _) => { L.Ru = true; ApplyTexts(false); };
        _langEn.Click += (_, _) => { L.Ru = false; ApplyTexts(false); };
        _browse.Click += (_, _) => Browse();
        _detect.Click += (_, _) => Detect(true);
        _tOff.Chosen += (_, _) => Choose("Off");
        _tDlss.Chosen += (_, _) => Choose("DLSSG");
        _tFsr.Chosen += (_, _) => Choose("FSR");
        foreach (var b in _mulButtons) b.Click += (_, _) => { if (!b.Enabled) return; _mul = (string)b.Tag!; _touched = true; _result = null; RefreshView(); };
        _apply.Click += (_, _) =>
        {
            var d = GameDir; var f = _fg; var m = _mul;
            Run(L.T("Сохранение настроек", "Saving settings"), i =>
            {
                i.SaveSettings(d, f, m); _touched = false;
                _result = (Dot.Ok, L.T("Настройки сохранены", "Settings saved"), L.T($"Генерация кадров: {FgName(f)}, множитель {MulName(m)}", $"Frame generation: {FgName(f)}, multiplier {MulName(m)}"));
            });
        };
        _rlInstall.Click += (_, _) => InstallRedLoaderOnly();
        _slPick.Click += (_, _) => PickStreamline();
        _primary.Click += (_, _) =>
        {
            switch (_main)
            {
                case Main.Play: LaunchGame(); break;
                case Main.Enable: Emergency(); break;
                default: Install(Variant.Current); break;
            }
        };
        _second.Click += (_, _) => Install(Variant.Current);
        _noteLink.Click += (_, _) => ShowDocs(false);
        _rollback.Click += (_, _) => Install(Variant.Rollback051);
        _repair.Click += (_, _) => Repair();
        _uninstall.Click += (_, _) => Uninstall();
        _emergency.Click += (_, _) => Emergency();
        _details.Click += (_, _) => { _showDetails = !_showDetails; RefreshView(); };
        _readme.Click += (_, _) => ShowDocs(false);
        _licenses.Click += (_, _) => ShowDocs(true);

        if (ctx.Error != null) Log("ОШИБКА / ERROR: " + ctx.Error);
        if (gameDir != null) GameDir = gameDir;
        else if (autoDetect) Shown += (_, _) => Detect(false);
        ApplyTexts();
    }

    private int S(int px) => (int)Math.Round(px * Theme.DpiOf(this) / 96.0);

    /// <summary>Screenshot QA: build and show windows without activating them (never takes the focus from a running game).</summary>
    internal static bool NoActivate;
    protected override bool ShowWithoutActivation => NoActivate;

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitleBar(Handle); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); DoLayout(); Invalidate(); }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);   // Windows has already resized the window for the new monitor (per-monitor DPI v2)
        ApplyDpi();
    }

    /// <summary>Rebuilds fonts, the cover painting and the layout for the window's DPI (monitor change, or the screenshot QA scale).</summary>
    internal void ApplyDpi()
    {
        void Walk(Control.ControlCollection cs) { foreach (Control c in cs) { if (c is DarkControl d) d.ApplyFont(); Walk(c.Controls); } }
        Walk(Controls);
        _hero.Drop();
        DoLayout(); Invalidate(true);
    }
    protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); PaintSurface(e.Graphics); }

    private int FooterTop => ClientSize.Height - S(52);
    private int ColumnX => ClientSize.Width - S(40) - S(300);

    /// <summary>The form's own surface (also used by the screenshot mode): canvas, the ready-check divider and the footer strip.</summary>
    internal void PaintSurface(Graphics g)
    {
        int W = ClientSize.Width, H = ClientSize.Height, top = _hero.Height;
        using (var b = new SolidBrush(Theme.Bg)) g.FillRectangle(b, 0, top, W, H - top);
        using (var p = new Pen(Theme.Line))
        {
            if (!_showDetails) g.DrawLine(p, ColumnX - S(24), top + S(14), ColumnX - S(24), FooterTop - S(16));
            using (var b = new SolidBrush(Theme.Footer)) g.FillRectangle(b, 0, FooterTop, W, H - FooterTop);
            g.DrawLine(p, 0, FooterTop, W, FooterTop);
        }
    }

    // ------------------------------------------------------------------ layout
    private void DoLayout()
    {
        if (_tOff == null || _log == null) return;
        int W = ClientSize.Width, H = ClientSize.Height;
        int heroH = Math.Min(S(300), Math.Max(S(260), H - S(320)));
        _hero.SetBounds(0, 0, W, heroH);

        // cover: language switch top right; main button + second action + state note on one row, aligned to the title text
        var lang = _langBox.Arrange(S(28));
        _langBox.SetBounds(W - S(16) - lang.Width, S(12), lang.Width, lang.Height);
        int bx = _hero.TextLeft, by = heroH - S(26) - S(46);
        int pw = Math.Max(S(220), _primary.PreferredTextWidth(64));
        _primary.SetBounds(bx, by, pw, S(46));
        int nx = _primary.Right + S(20);
        if (_second.Visible) { int sw = _second.PreferredTextWidth(24); _second.SetBounds(nx - S(8), by + S(7), sw, S(32)); nx = _second.Right + S(16); }
        int nw = Math.Min(S(420), W - nx - S(40));
        int nh = _note.PreferredHeight(nw);
        int lh = _noteLink.Visible ? S(20) : 0;
        int ny = by + (S(46) - nh - lh) / 2;
        _note.SetBounds(nx, ny, nw, nh);
        if (_noteLink.Visible) _noteLink.SetBounds(nx + (_note.Dot != Dot.None ? S(24) : 0), _note.Bottom, _noteLink.PreferredTextWidth(6), S(20));

        int y0 = heroH + S(14), M = S(44), colX = ColumnX, colW = S(300), modesW = colX - S(24) - S(36) - M;
        int fy = FooterTop;

        // modes + multiplier + note
        bool modes = !_showDetails;
        foreach (var c in new Control[] { _tOff, _tDlss, _tFsr, _lMul, _mulBox, _apply, _fgNote, _readyTitle, _rGame, _detect, _browse, _rRl, _rlInstall, _rGpu, _rHags, _rFiles })
            c.Visible = modes && c switch { _ when c == _apply => _info.Present, _ when c == _rlInstall => _rlInstall.Enabled || _rlInstall.Tag is true, _ when c == _rFiles => _info.Present, _ => true };
        foreach (var c in new Control[] { _compTitle, _sVersion, _sFiles, _sSl, _slPick, _sFsrDlls, _sEmerg, _logTitle, _log })
            c.Visible = !modes && (c != _slPick || _slPick.Tag is true);
        if (modes)
        {
            int gap = S(28), tw = (modesW - 2 * gap) / 3;
            int th = new[] { _tOff, _tDlss, _tFsr }.Max(t => t.PreferredHeight(tw)), tp = _tOff.Pad;   // tabs reach tp beyond the text edge (focus ring room)
            _tOff.SetBounds(M - tp, y0 - tp, tw + 2 * tp, th); _tDlss.SetBounds(M + tw + gap - tp, y0 - tp, tw + 2 * tp, th); _tFsr.SetBounds(M + 2 * (tw + gap) - tp, y0 - tp, tw + 2 * tp, th);
            int my = y0 - tp + th + S(8);
            int lw = _lMul.PreferredWidth + S(14);
            _lMul.SetBounds(M, my + S(7), lw, S(20));
            var mb = _mulBox.Arrange(S(34));
            _mulBox.SetBounds(M + lw, my, mb.Width, mb.Height);
            int aw = Math.Max(S(110), _apply.PreferredTextWidth(28));
            _apply.SetBounds(M + modesW - aw, my + S(1), aw, S(32));
            int noteY = my + S(34) + S(10);
            _fgNote.SetBounds(M, noteY, modesW, Math.Min(_fgNote.PreferredHeight(modesW), fy - S(10) - noteY));

            // ready check
            int ry = y0 + S(1);
            _readyTitle.SetBounds(colX, ry, colW, S(24)); ry += S(32);
            _rGame.SetBounds(colX, ry, colW, _rGame.PreferredHeight(colW));
            _browse.SetBounds(colX + colW - _browse.PreferredTextWidth(4), ry, _browse.PreferredTextWidth(4), S(20));
            _detect.SetBounds(_browse.Left - S(12) - _detect.PreferredTextWidth(4), ry, _detect.PreferredTextWidth(4), S(20));
            ry = _rGame.Bottom + S(10);
            _rRl.SetBounds(colX, ry, colW, _rRl.PreferredHeight(colW));
            if (_rlInstall.Visible) { int w = _rlInstall.PreferredTextWidth(4); _rlInstall.SetBounds(colX + colW - w, ry, w, S(20)); }
            ry = _rRl.Bottom + S(10);
            _rGpu.SetBounds(colX, ry, colW, _rGpu.PreferredHeight(colW)); ry = _rGpu.Bottom + S(10);
            _rHags.SetBounds(colX, ry, colW, _rHags.PreferredHeight(colW)); ry = _rHags.Bottom + S(10);
            if (_rFiles.Visible) _rFiles.SetBounds(colX, ry, colW, Math.Min(_rFiles.PreferredHeight(colW), fy - S(8) - ry));
        }
        else
        {
            // details: log (wide, left) and components (right column)
            int cx = colX - S(64), cw = colW + S(64), lx = M, lwid = cx - S(28) - M;
            _logTitle.SetBounds(lx, y0, lwid, S(24));
            _log.SetBounds(lx, y0 + S(32), lwid, fy - S(14) - (y0 + S(32)));
            _compTitle.SetBounds(cx, y0, cw, S(24));
            int cy = y0 + S(32);
            foreach (var s in new[] { _sVersion, _sFiles, _sSl })
            { s.SetBounds(cx, cy, cw, s.PreferredHeight(cw)); cy = s.Bottom + S(8); }
            if (_slPick.Visible) { _slPick.SetBounds(cx + S(24), cy - S(4), Math.Min(cw - S(24), _slPick.PreferredTextWidth(6)), S(20)); cy += S(22); }
            foreach (var s in new[] { _sFsrDlls, _sEmerg })
            { s.SetBounds(cx, cy, cw, s.PreferredHeight(cw)); cy = s.Bottom + S(8); }
        }

        // footer: maintenance left, details + documents right
        int fx = S(30), fh = S(34), fyb = fy + (S(52) - fh) / 2;
        foreach (var b in new[] { _repair, _emergency, _rollback, _uninstall }) { int w = b.PreferredTextWidth(20); b.SetBounds(fx, fyb, w, fh); fx += w + S(2); }
        int rx = W - S(26);
        foreach (var b in new[] { _licenses, _readme, _details }) { int w = b.PreferredTextWidth(24); rx -= w; b.SetBounds(rx, fyb, w, fh); rx -= S(2); }
    }

    // ------------------------------------------------------------------ texts + state
    private void ApplyTexts(bool readDisk = true)
    {
        _hero.Title = "Performance Overhaul";
        _hero.Tagline = L.T("Генерация кадров для Sons of the Forest", "Frame generation for Sons of the Forest");
        _langRu.Selected = L.Ru; _langEn.Selected = !L.Ru;
        _tOff.Text = L.T("Выкл.", "Off"); _tDlss.Text = "NVIDIA DLSS"; _tFsr.Text = "AMD FSR";
        _lMul.Text = L.T("Множитель кадров", "Frame multiplier");
        _mulButtons[^1].Text = L.T("Авто", "Auto");
        _apply.Text = L.T("Применить", "Apply");
        _readyTitle.Text = L.T("Готовность", "Ready check");
        _detect.Text = L.T("Найти", "Detect"); _browse.Text = L.T("Изменить…", "Change…");
        _repair.Text = L.T("Восстановить", "Repair"); _rollback.Text = L.T("Откатить на 0.5.1", "Roll back to 0.5.1");
        _uninstall.Text = L.T("Удалить…", "Uninstall…");
        _details.Text = L.T("Подробности", "Details");
        _readme.Text = L.T("Документация", "Documentation"); _licenses.Text = L.T("Лицензии", "Licenses");
        _compTitle.Text = L.T("Компоненты", "Components"); _logTitle.Text = L.T("Журнал", "Log");
        _slPick.Text = L.T("Указать скачанный Streamline SDK (zip или папка)…", "Use a downloaded Streamline SDK (zip or folder)…");
        _noteLink.Text = L.T("Что нового", "What’s new");
        _second.Text = L.T("Переустановить", "Reinstall");
        _tip.SetToolTip(_details, L.T("Состояние компонентов, загрузка Streamline, журнал операций", "Component state, Streamline download, operation log"));
        if (readDisk) RefreshState(); else RefreshView();
        foreach (Control c in Controls) c.Invalidate(true);
    }

    private bool _exists, _off, _slPresent;

    /// <summary>Reads the game folder (detection, SHA-256 verification, cfg) and redraws. Only after a folder change or an operation:
    /// clicks on modes, multipliers, language and views use <see cref="RefreshView"/> and never touch the disk.</summary>
    internal void RefreshState()
    {
        var dir = GameDir;
        _exists = dir.Length > 0 && Directory.Exists(dir);
        _check = _exists ? GameLocator.Check(dir) : null;
        _info = _exists ? ModInstaller.Detect(dir) : new(null, "none", null, false);
        _verify = _exists && _info.Manifest != null ? ModInstaller.VerifyDetailed(dir) : null;
        _off = _exists && ModInstaller.IsEmergencyDisabled(dir);
        _slPresent = _exists && ThirdParty.StreamlineFiles.All(n => File.Exists(Path.Combine(dir, ThirdParty.SlFolder, n)));
        if (!_touched && _exists && ModConfig.ReadFrameGeneration(dir) is { } cfgFg) { _fg = cfgFg; _mul = ModConfig.ReadFrameMultiplier(dir) ?? "2"; }
        RefreshView();
    }

    private void RefreshView()
    {
        var dir = GameDir;
        bool exists = _exists, off = _off, slPresent = _slPresent;
        bool sotf = _check is { IsSotf: true };
        var rl = _check?.RedLoader;
        bool damaged = _verify != null && _verify.Missing.Count + _verify.Corrupt.Count > 0;
        Text = L.T($"Sons of the Forest Performance Overhaul — установщик {KnownBuilds.Current}", $"Sons of the Forest Performance Overhaul — Setup {KnownBuilds.Current}");

        // ---- ready check
        Set(_rGame, !exists ? Dot.Warn : sotf ? Dot.Ok : Dot.Error,
            !exists ? L.T("Папка игры не выбрана", "Game folder not chosen") : sotf ? L.T("Игра найдена", "Game found") : L.T("В папке нет SonsOfTheForest.exe", "No SonsOfTheForest.exe in this folder"),
            exists ? ShortPath(Disp(dir)) : L.T("Steam: …\\steamapps\\common\\Sons Of The Forest", "Steam: …\\steamapps\\common\\Sons Of The Forest"));
        _tip.SetToolTip(_rGame, exists ? Disp(dir) : "");
        Set(_rRl, rl switch { RedLoaderState.Ok => Dot.Ok, RedLoaderState.UnknownVersion => Dot.Warn, RedLoaderState.WrongVersion => Dot.Error, RedLoaderState.Missing => Dot.Warn, _ => Dot.None },
            rl switch
            {
                RedLoaderState.Ok => $"RedLoader {_check!.RedLoaderVersion}",
                RedLoaderState.UnknownVersion => L.T("RedLoader: версия не определена", "RedLoader: version unknown"),
                RedLoaderState.WrongVersion => L.T($"RedLoader {_check!.RedLoaderVersion}: нужна 0.8.x", $"RedLoader {_check!.RedLoaderVersion}: 0.8.x required"),
                RedLoaderState.Missing => L.T("RedLoader не установлен", "RedLoader not installed"),
                _ => "RedLoader",
            },
            rl switch
            {
                RedLoaderState.Missing => L.T("Загрузчик модов, нужен 0.8.6 (LGPL-2.1)", "Mod loader, 0.8.6 required (LGPL-2.1)"),
                RedLoaderState.WrongVersion => L.T("Другие моды могут зависеть от неё: замена только по вашему решению", "Other mods may depend on it: replaced only if you choose"),
                _ => L.T("Загрузчик модов", "Mod loader"),
            });
        _rlInstall.Tag = sotf && rl is RedLoaderState.Missing or RedLoaderState.WrongVersion;
        _rlInstall.Text = rl == RedLoaderState.Missing ? L.T("Установить", "Install") : L.T("Заменить…", "Replace…");
        _rlInstall.Enabled = !_busy && _rlInstall.Tag is true;

        var gpu = _gpus.OrderByDescending(g => g.VendorId == 0x10DE).ThenByDescending(g => g.VramBytes).FirstOrDefault();
        string dlssShort = _dlss.Available ? (_dlss.Multipliers.Contains("4") ? L.T("DLSS до ×4", "DLSS up to ×4") : "DLSS ×2") : L.T("DLSS недоступен", "no DLSS");
        string fsrShort = _fsr.Available ? "FSR ×2" : L.T("FSR недоступен", "no FSR");
        Set(_rGpu, _gpus.Count == 0 ? Dot.Warn : _dlss.Available || _fsr.Available ? Dot.Ok : Dot.Error,
            gpu == null ? L.T("Видеокарта не определена", "Graphics card not detected") : gpu.Name + (_gpus.Count > 1 ? L.T($" и ещё {_gpus.Count - 1}", $" + {_gpus.Count - 1} more") : ""),
            dlssShort + ", " + fsrShort);
        _tip.SetToolTip(_rGpu, string.Join("\n", _gpus.Select(g => $"{g.Name}: {g.VramBytes / 1073741824.0:0.#} {L.T("ГБ", "GB")}, {(g.D3D12 ? "DirectX 12" : L.T("без DirectX 12", "no DirectX 12"))}"))
            + (_gpus.Count > 0 ? "\n\n" : "") + "NVIDIA DLSS Frame Generation: " + Theme.Pretty(L.T(_dlss.Status)) + "\nAMD FSR Frame Generation: " + Theme.Pretty(L.T(_fsr.Status)) + "\n" + L.T(_fsr.Note));
        Set(_rHags, _hags == 2 ? Dot.Ok : _hags == 1 ? Dot.Error : Dot.Warn,
            _hags == 2 ? L.T("HAGS включено", "HAGS on") : _hags == 1 ? L.T("HAGS выключено", "HAGS off") : L.T("HAGS: не определено", "HAGS: unknown"),
            _hags == 2 ? "" : L.T("Нужно для NVIDIA DLSS FG", "Required for NVIDIA DLSS FG"));
        _tip.SetToolTip(_rHags, L.T("Аппаратное планирование GPU: Параметры > Система > Дисплей > Графика", "Hardware-accelerated GPU scheduling: Settings > System > Display > Graphics"));
        if (_verify == null) Set(_rFiles, Dot.Warn, L.T("Без манифеста установщика", "No setup manifest"), L.T("«Обновить» возьмёт файлы под контроль", "\"Update\" takes the files over"));
        else if (!damaged) Set(_rFiles, Dot.Ok, L.T("Файлы мода в порядке", "Mod files OK"), L.T($"{_verify.Ok} {Plural(_verify.Ok, "файл", "файла", "файлов")}, SHA-256 совпадают", $"{_verify.Ok} files, SHA-256 match"));
        else Set(_rFiles, Dot.Error, L.T("Файлы мода повреждены", "Mod files damaged"),
            L.T($"Нет {_verify.Missing.Count}, повреждено {_verify.Corrupt.Count}", $"{_verify.Missing.Count} missing, {_verify.Corrupt.Count} damaged"));

        // ---- modes
        Txt? dlssLock = !_dlss.Available ? _dlss.Status : (_slFailure != null && !slPresent && _info.Present) ? _slFailure : null;
        _tOff.Description = L.T("Оригинальный рендер, без\u00A0хуков. Мод остаётся установленным.", "Original rendering, no hooks. The mod stays installed.");
        _tDlss.Description = dlssLock == null
            ? (_dlss.Multipliers.Contains("4") ? L.T("До\u00A0×4 кадров на\u00A0вашей GeForce RTX\u00A050. С\u00A0NVIDIA Reflex.", "Up to ×4 frames on your GeForce RTX 50. With NVIDIA Reflex.")
                                               : L.T("×2 кадров на\u00A0GeForce RTX\u00A040 (×3 и\u00A0×4\u00A0— на\u00A0RTX\u00A050). С\u00A0NVIDIA Reflex.", "×2 frames on GeForce RTX 40 (×3 and ×4 on RTX 50). With NVIDIA Reflex."))
            : dlssLock == _slFailure ? L.T("Нет библиотек NVIDIA Streamline. «Восстановить» повторит загрузку.", "NVIDIA Streamline DLLs are missing. \"Repair\" retries the download.")
            : L.T("Недоступно на этом компьютере: причина ниже.", "Unavailable on this PC: see the reason below.");
        _tFsr.Description = _fsr.Available ? L.T("×2 кадров на\u00A0любой видеокарте с\u00A0DirectX\u00A012.", "×2 frames on any DirectX 12 graphics card.") : L.T("Нужна видеокарта с\u00A0DirectX\u00A012.", "Needs a DirectX 12 graphics card.");
        _tDlss.Locked = dlssLock != null; _tFsr.Locked = !_fsr.Available;
        _tip.SetToolTip(_tDlss, Theme.Pretty(Disp(dlssLock != null ? L.T(dlssLock) : L.T(_dlss.Status))));
        _tip.SetToolTip(_tFsr, Theme.Pretty(L.T(_fsr.Status)) + "\n" + L.T(_fsr.Note));
        if ((_fg == "DLSSG" && _tDlss.Locked) || (_fg == "FSR" && _tFsr.Locked)) _fg = "Off";
        _tOff.Selected = _fg == "Off"; _tDlss.Selected = _fg == "DLSSG"; _tFsr.Selected = _fg == "FSR";
        var allowed = _fg == "DLSSG" ? _dlss.Multipliers : _fg == "FSR" ? new[] { "2" } : Array.Empty<string>();
        if (allowed.Length > 0 && !allowed.Contains(_mul)) _mul = "2";
        foreach (var b in _mulButtons)
        {
            b.Enabled = !_busy && allowed.Contains((string)b.Tag!); b.Selected = allowed.Contains((string)b.Tag!) && (string)b.Tag! == _mul;
            _tip.SetToolTip(b, allowed.Contains((string)b.Tag!) ? "" : _fg == "Off" ? L.T("Генерация кадров выключена", "Frame generation is off")
                : _fg == "FSR" ? L.T("AMD FSR: только ×2", "AMD FSR: ×2 only") : L.T("Нужна GeForce RTX 50", "Needs a GeForce RTX 50"));
        }
        _mulBox.Enabled = allowed.Length > 0 && !_busy;
        _fgNote.Text = Disp(_fg switch
        {
            "DLSSG" => Cap(L.T(_dlss.Note)),
            "FSR" => L.T("AMD FSR: только ×2. ", "AMD FSR: ×2 only. ") + Cap(L.T(_fsr.Note)),
            _ => L.T("Мод не ставит графических хуков. Режим меняется и в игре: Настройки > Графика.", "The mod installs no graphics hooks. The mode can also be changed in game: Options > Graphics."),
        } + (dlssLock == null ? "" : "\n" + (dlssLock == _slFailure
            ? L.T("NVIDIA DLSS: библиотеки Streamline не установлены (причина — в «Подробностях»); «Восстановить» повторит загрузку.",
                  "NVIDIA DLSS: Streamline DLLs not installed (reason under \"Details\"); \"Repair\" retries the download.")
            : "NVIDIA DLSS: " + Theme.Pretty(L.T(dlssLock)))));
        _apply.Enabled = !_busy && _info.Present && _touched;
        foreach (var t in new[] { _tOff, _tDlss, _tFsr }) t.Enabled = !_busy;

        // ---- components (details view)
        Set(_sVersion, Dot.Info, _info.Present
            ? L.T($"Версия: {_info.Version} → {KnownBuilds.Current} (установлена {SourceText()})", $"Version: {_info.Version} → {KnownBuilds.Current} (installed {SourceText()})")
            : L.T($"Будет установлена версия {KnownBuilds.Current}", $"Version {KnownBuilds.Current} will be installed"));
        if (_verify == null) Set(_sFiles, _info.Present ? Dot.Warn : Dot.None, _info.Present
            ? L.T("Файлы: без манифеста установщика (ручная установка / переключатель) — «Обновить» возьмёт их под контроль", "Files: no setup manifest (manual / switcher install) — \"Update\" takes them over")
            : L.T("Файлы мода: ещё не установлены", "Mod files: not installed yet"));
        else if (!damaged) Set(_sFiles, Dot.Ok, L.T($"Файлы мода: все {_verify.Ok} в порядке (SHA-256)", $"Mod files: all {_verify.Ok} OK (SHA-256)"));
        else Set(_sFiles, Dot.Error, L.T($"Файлы мода: нет {_verify.Missing.Count}, повреждено {_verify.Corrupt.Count} — нажмите «Восстановить»",
                                       $"Mod files: {_verify.Missing.Count} missing, {_verify.Corrupt.Count} damaged — click \"Repair\""));
        if (slPresent) Set(_sSl, Dot.Ok, L.T("NVIDIA Streamline 2.14.16: установлен (проверяется SHA-256 и подпись NVIDIA)", "NVIDIA Streamline 2.14.16: installed (SHA-256 + NVIDIA signature checked)"));
        else if (!_dlss.Available) Set(_sSl, Dot.None, L.T("NVIDIA Streamline: не нужен для этой видеокарты", "NVIDIA Streamline: not needed for this graphics card"));
        else if (_slFailure != null) Set(_sSl, Dot.Error, L.T(_slFailure));
        else if (_slSource != null) Set(_sSl, Dot.Info, L.T($"NVIDIA Streamline 2.14.16: будет взят из {_slSource}", $"NVIDIA Streamline 2.14.16: will be taken from {_slSource}"));
        else Set(_sSl, Dot.Info, L.T("NVIDIA Streamline 2.14.16 не входит в установщик (лицензия NVIDIA)", "NVIDIA Streamline 2.14.16 is not bundled (NVIDIA license)"),
                 L.T("Загрузится при установке с github.com/NVIDIA-RTX, ~8 МБ", "Downloaded during install from github.com/NVIDIA-RTX, ~8 MB"));
        _slPick.Tag = _dlss.Available && !slPresent;
        _slPick.Enabled = !_busy;
        Set(_sFsrDlls, Dot.Ok, L.T("AMD FSR SDK 2.4.0: в составе установщика (подпись AMD проверяется)", "AMD FSR SDK 2.4.0: included (AMD signature checked)"));
        Set(_sEmerg, off ? Dot.Warn : Dot.Ok, off ? L.T("Аварийно отключён: при запуске игры мод не ставит хуков", "Emergency-disabled: the mod installs no hooks at game start")
                                                   : L.T("Аварийное отключение: нет", "Emergency disable: no"));

        // ---- cover: one main action + what the state means
        _main = off && _info.Present ? Main.Enable : _info.IsCurrent && !damaged ? Main.Play : Main.Install;
        _primary.Glyph = _main == Main.Play ? Theme.Glyph.Play : null;
        _primary.Text = _main switch
        {
            Main.Enable => L.T("Включить мод", "Re-enable mod"),
            Main.Play => L.T("Запустить игру", "Play"),
            _ => !_info.Present ? L.T($"Установить {KnownBuilds.Current}", $"Install {KnownBuilds.Current}") : _info.IsCurrent ? L.T("Переустановить", "Reinstall") : L.T($"Обновить до {KnownBuilds.Current}", $"Update to {KnownBuilds.Current}"),
        };
        _primary.Enabled = !_busy && _main switch
        {
            Main.Enable => _info.Present,
            Main.Play => sotf,
            _ => sotf && _ctx.Current != null && rl != RedLoaderState.WrongVersion,
        };
        _second.Visible = _main == Main.Play && !_busy;
        _second.Enabled = !_busy && sotf && _ctx.Current != null;
        _tip.SetToolTip(_primary, _main == Main.Play ? L.T("Запуск через Steam", "Starts the game through Steam") : !sotf ? L.T("Сначала выберите папку игры", "Choose the game folder first")
            : rl == RedLoaderState.WrongVersion ? L.T("Нужен RedLoader 0.8.x", "RedLoader 0.8.x is required") : "");

        _noteLink.Visible = false;
        if (_busy) Note(Dot.None, _busyWhat, Disp(_log.LastLine.TrimStart('-', ' ')));
        else if (_result is { } r) Note(r.Dot, r.Title, r.Sub);
        else if (!exists) Note(Dot.Warn, L.T("Укажите папку игры", "Choose the game folder"), L.T("«Найти» или «Изменить…» справа, в блоке «Готовность»", "\"Detect\" or \"Change…\" in the ready check on the right"));
        else if (!sotf) Note(Dot.Error, L.T("Это не папка Sons of the Forest", "This is not the Sons of the Forest folder"), L.T("В ней нет SonsOfTheForest.exe", "It has no SonsOfTheForest.exe"));
        else if (rl == RedLoaderState.WrongVersion) Note(Dot.Error, L.T($"Нужен RedLoader 0.8.x, установлен {_check!.RedLoaderVersion}", $"RedLoader 0.8.x is required, found {_check!.RedLoaderVersion}"),
            L.T("Заменить можно справа, только по вашему решению", "You can replace it on the right, only if you choose"));
        else if (off && _info.Present) Note(Dot.Warn, L.T("Мод аварийно отключён", "The mod is emergency-disabled"), L.T("При запуске игры он не ставит хуков", "It sets no hooks at game start"));
        else if (damaged) Note(Dot.Error, L.T("Файлы мода повреждены", "Mod files are damaged"), L.T("«Восстановить» внизу заменит их", "\"Repair\" below replaces them"));
        else if (!_info.Present && rl == RedLoaderState.Missing)
            Note(Dot.Info, L.T("Сначала будет установлен RedLoader 0.8.6", "RedLoader 0.8.6 is installed first"), L.T("Загрузчик модов, официальный релиз с GitHub (LGPL-2.1)", "The mod loader, official GitHub release (LGPL-2.1)"));
        else if (!_info.Present) Note(Dot.None, L.T($"Версия {KnownBuilds.Current}", $"Version {KnownBuilds.Current}"), L.T("Мод ещё не установлен", "The mod is not installed yet"));
        else if (!_info.IsCurrent)
        {
            Note(Dot.None, L.T($"Установлена {_info.Version} ({SourceText()})", $"Installed: {_info.Version} ({SourceText()})"), L.T($"Новая версия {KnownBuilds.Current}", $"New version {KnownBuilds.Current}"));
            _noteLink.Visible = true;
        }
        else Note(Dot.Ok, L.T($"Установлена {KnownBuilds.Current}", $"Installed: {KnownBuilds.Current}"), L.T("Режим меняется и в игре: Настройки > Графика", "The mode can also be changed in game: Options > Graphics"));

        // ---- footer
        _emergency.Text = off ? L.T("Включить мод", "Re-enable mod") : L.T("Аварийно отключить", "Emergency disable");
        _repair.Enabled = !_busy && _info.Manifest != null && _info.Source == "setup";
        _uninstall.Enabled = !_busy && _info.Present;
        _rollback.Enabled = !_busy && sotf && _ctx.Rollback != null && !_info.IsRollback && rl is RedLoaderState.Ok or RedLoaderState.UnknownVersion;
        _emergency.Enabled = !_busy && _info.Present;
        _details.Selected = _showDetails;
        foreach (var c in new Control[] { _browse, _detect, _langRu, _langEn }) c.Enabled = !_busy;
        DoLayout();
        Invalidate(true);
    }

    private void Note(Dot d, string title, string sub) { _note.Dot = d; _note.Text = title; _note.Sub = sub; _note.Invalidate(); }

    /// <summary>Core texts are lower-case fragments ("проверено на …"); as a sentence of their own they start with a capital.</summary>
    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..];

    private static string ShortPath(string path, int max = 44)
    {
        if (path.Length <= max) return path;
        var parts = path.Split('\\');
        return parts.Length < 3 ? "…" + path[^(max - 1)..] : parts[0] + "\\" + parts[1] + "\\…\\" + parts[^1];
    }

    private static string Plural(long n, string one, string few, string many)
    {
        n = Math.Abs(n) % 100; var n1 = n % 10;
        if (n > 10 && n < 20) return many;
        if (n1 > 1 && n1 < 5) return few;
        return n1 == 1 ? one : many;
    }

    private static string FgName(string fg) => fg switch { "DLSSG" => "NVIDIA DLSS", "FSR" => "AMD FSR", _ => L.T("выкл.", "off") };
    private static string MulName(string m) => m == "auto" ? L.T("авто", "auto") : "×" + m;

    private string SourceText() => _info.Source switch
    {
        "setup" => L.T("этим установщиком", "by this setup"),
        "install.ps1" => L.T("скриптом install.ps1", "by install.ps1"),
        "switcher" => L.T("переключателем 0.6", "by the 0.6 switcher"),
        _ => L.T("вручную", "manually"),
    };

    private void Set(StatusLine s, Dot d, string text, string sub = "") { s.Dot = d; s.Text = Disp(text); s.Sub = Disp(sub); s.Invalidate(); }

    private void Choose(string fg) { _fg = fg; _touched = true; _result = null; RefreshView(); }

    // ------------------------------------------------------------------ actions
    private void Detect(bool verbose)
    {
        var games = GameLocator.FindGames();
        if (games.Count == 0) { Log(L.T("Игра не найдена в библиотеках Steam — укажите папку кнопкой «Изменить…»", "Game not found in the Steam libraries — choose the folder with \"Change…\"")); RefreshState(); return; }
        GameDir = games[0];
        _result = null;
        Log(L.T("Найдено (Steam): ", "Found (Steam): ") + string.Join("; ", games));
        RefreshState();
    }

    private void Browse()
    {
        using var dlg = new FolderBrowserDialog { Description = L.T("Папка Sons of the Forest", "Sons of the Forest folder"), UseDescriptionForTitle = true, SelectedPath = GameDir };
        if (dlg.ShowDialog(this) == DialogResult.OK) { GameDir = dlg.SelectedPath; _result = null; RefreshState(); }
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

    private void LaunchGame()
    {
        try { Process.Start(new ProcessStartInfo("steam://rungameid/1326470") { UseShellExecute = true }); }
        catch (Exception e) { Log(L.T("Не удалось запустить через Steam: ", "Could not start through Steam: ") + e.Message); DarkDialog.Error(this, L.T("Steam не запустил игру", "Steam did not start the game"), e.Message); }
    }

    private void Install(Variant v)
    {
        var dir = GameDir;
        bool needRl = _check?.RedLoader == RedLoaderState.Missing;
        if (needRl && !Ask(Dialogs.RedLoaderMissing())) return;
        if (v == Variant.Rollback051 && !Ask(Dialogs.Rollback())) return;
        var o = new InstallOptions
        {
            GameDir = dir, Variant = v, StreamlineSource = _slSource, WantStreamline = _dlss.Available,
            FrameGeneration = _fg, FrameMultiplier = _mul, ApplySettings = _touched || !_info.Present,
            ConfirmNvidiaDownload = ConfirmNvidiaDownload,
        };
        var what = v == Variant.Rollback051 ? L.T("Откат на 0.5.1", "Roll back to 0.5.1")
                 : !_info.Present ? L.T("Установка", "Installing") : _info.IsCurrent ? L.T("Переустановка", "Reinstalling") : L.T("Обновление", "Updating");
        Run(what, i =>
        {
            if (needRl) InstallRedLoader(dir, allowReplace: false);
            var r = i.Install(o);
            _slFailure = r.DlssAvailable || !_dlss.Available ? null : r.DlssReason;
            _touched = false;
            _result = (r.DlssReason != null && _dlss.Available ? Dot.Warn : Dot.Ok,
                L.T($"Установлена {r.Version}", $"Installed: {r.Version}"),
                L.T($"Генерация кадров: {FgName(r.FrameGeneration)}. NVIDIA DLSS {(r.DlssAvailable ? "доступен" : "недоступен")}.",
                    $"Frame generation: {FgName(r.FrameGeneration)}. NVIDIA DLSS {(r.DlssAvailable ? "available" : "unavailable")}."));
            if (r.DlssReason != null && _dlss.Available)   // the one result that needs the user's attention gets a dialog
                Ui(() => DarkDialog.Info(this, L.T("Готово, но без NVIDIA DLSS", "Done, but without NVIDIA DLSS"), Theme.Pretty(L.T(r.DlssReason))));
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
        Run("RedLoader 0.8.6", _ =>
        {
            InstallRedLoader(dir, replace);
            _result = (Dot.Ok, L.T("RedLoader 0.8.6 установлен", "RedLoader 0.8.6 installed"), L.T(RedLoaderSetup.FirstStartNote));
        });
    }

    /// <summary>Background thread: download (or a local zip chosen after a failed download) + install.</summary>
    private void InstallRedLoader(string dir, bool allowReplace)
    {
        var temp = Path.Combine(Path.GetTempPath(), "SotfPerfSetup-rl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string zip;
            try { zip = Downloads.DownloadRedLoader(temp, Log, v => Ui(() => SetProgress(v))); }
            catch (InstallerException e)
            {
                Log("ОШИБКА / ERROR: " + e.Message);
                string? local = null;
                Ui(() =>
                {
                    if (!DarkDialog.Ask(this, L.T("RedLoader 0.8.6 не загрузился", "RedLoader 0.8.6 did not download"), Theme.OneLanguage(e.Message) +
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
        Run(L.T("Восстановление", "Repairing"), i =>
        {
            var r = i.Repair(o);
            _slFailure = r.DlssAvailable || !_dlss.Available ? null : r.DlssReason;
            _result = (_slFailure != null ? Dot.Warn : Dot.Ok, L.T("Файлы мода проверены и восстановлены", "Mod files checked and repaired"),
                _slFailure != null ? L.T(_slFailure) : L.T($"Заменено файлов: {r.Changed}", $"Files replaced: {r.Changed}"));
        });
    }

    private void Uninstall()
    {
        var u = Dialogs.Uninstall();
        if (!DarkDialog.Ask(this, u.Title, u.Text, u.Yes, u.No, danger: true)) return;
        var d = GameDir;
        Run(L.T("Удаление", "Uninstalling"), i =>
        {
            i.Uninstall(d);
            _result = (Dot.Ok, L.T("Мод удалён", "The mod is uninstalled"), L.T("RedLoader, другие моды и сохранения не затронуты", "RedLoader, other mods and saves are untouched"));
        });
    }

    private void Emergency()
    {
        var d = GameDir;
        if (ModInstaller.IsEmergencyDisabled(d))
            Run(L.T("Включение мода", "Re-enabling"), i => { i.EmergencyEnable(d); _result = (Dot.Ok, L.T("Мод снова включён", "The mod is enabled again"), L.T("Режим меняется и в игре: Настройки > Графика", "The mode can also be changed in game: Options > Graphics")); });
        else
            Run(L.T("Аварийное отключение", "Emergency disable"), i => { i.EmergencyDisable(d); _result = (Dot.Warn, L.T("Мод аварийно отключён", "The mod is emergency-disabled"), L.T("Файлы на месте; хуков при запуске игры нет", "Files stay; no hooks at game start")); });
    }

    /// <summary>Called by the installer on its worker thread right before NVIDIA files would be downloaded: the user must accept
    /// NVIDIA's license terms first (the texts are behind the "Licenses" button). Declined = nothing is downloaded, AMD FSR still works.</summary>
    private bool ConfirmNvidiaDownload() => (bool)Invoke(new Func<bool>(() =>
        Ask(Dialogs.NvidiaLicense())));

    private bool Ask((string Title, string Text, string Yes, string No) d) => DarkDialog.Ask(this, d.Title, d.Text, d.Yes, d.No);

    /// <summary>The texts of the setup's questions — shared by the window and the screenshot QA, so the pictures show the real dialogs.</summary>
    internal static class Dialogs
    {
        public static (string Title, string Text, string Yes, string No) NvidiaLicense() =>
            (L.T("Лицензия NVIDIA", "NVIDIA license"), L.T(ThirdParty.NvidiaLicenseNotice), L.T("Принимаю, скачать", "Accept and download"), L.T("Не принимаю", "Decline"));

        public static (string Title, string Text, string Yes, string No) RedLoaderMissing() =>
            (L.T("Нужен RedLoader 0.8.6", "RedLoader 0.8.6 is required"),
             L.T("Для мода нужен загрузчик модов RedLoader 0.8.6 (LGPL-2.1). Скачать официальный релиз с github.com/ToniMacaroni/RedLoader (~35 МБ, SHA-256 проверяется) и установить в папку игры?\n\n",
                 "The mod needs the RedLoader 0.8.6 mod loader (LGPL-2.1). Download the official release from github.com/ToniMacaroni/RedLoader (~35 MB, SHA-256 checked) and install it into the game folder?\n\n")
             + L.T(RedLoaderSetup.FirstStartNote), L.T("Скачать и установить", "Download and install"), L.T("Отмена", "Cancel"));

        public static (string Title, string Text, string Yes, string No) Rollback() =>
            (L.T("Откатить на 0.5.1?", "Roll back to 0.5.1?"),
             L.T("Вернуть предыдущую версию 0.5.1 (только NVIDIA DLSS, без AMD FSR)? Ваш файл настроек сохранится; FSR будет заменён на «Выкл.». Резервная копия текущих файлов — в SotfPerfOverhaul.backup.",
                 "Return to the previous version 0.5.1 (NVIDIA DLSS only, no AMD FSR)? Your settings file is kept; FSR becomes Off. A backup of the current files goes to SotfPerfOverhaul.backup."),
             L.T("Откатить", "Roll back"), L.T("Отмена", "Cancel"));

        public static (string Title, string Text, string Yes, string No) Uninstall() =>
            (L.T("Удалить Performance Overhaul?", "Uninstall Performance Overhaul?"),
             L.T("Полностью удалить Sons of the Forest Performance Overhaul вместе с его настройками и резервными копиями установщика? RedLoader, другие моды, русская локализация, настройки графики (SonsGameSettings.cfg, AdvancedSettings.cfg) и сохранения не затрагиваются.",
                 "Completely uninstall Sons of the Forest Performance Overhaul including its settings and the setup's backups? RedLoader, other mods, the Russian localization, graphics settings (SonsGameSettings.cfg, AdvancedSettings.cfg) and saves are not touched."),
             L.T("Удалить", "Uninstall"), L.T("Отмена", "Cancel"));

        public static (string Title, string Text) Failed(string what, string message) => (what + L.T(": не выполнено", ": not done"), Theme.OneLanguage(message));
    }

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

    private void SetProgress(double v)
    {
        _primary.Value = v;
        _primary.BusyText = v >= 0 ? $"{_busyWhat}… {Math.Clamp(v, 0, 1) * 100:0}{L.T(" %", "%")}" : _busyWhat + "…";
    }

    private async void Run(string what, Action<ModInstaller> op)
    {
        _busy = true; _busyWhat = what; _result = null;
        _primary.Busy = true; SetProgress(-1);
        RefreshState();
        Log($"--- {what} ---");
        try
        {
            var inst = _ctx.Installer(Log);
            inst.Progress = v => Ui(() => SetProgress(v));
            await Task.Run(() => op(inst));
        }
        catch (InstallerException e)
        {
            Log("ОШИБКА / ERROR: " + e.Message);
            _result = (Dot.Error, what + L.T(": не выполнено", ": not done"), Theme.OneLanguage(e.Message));
            if (e.Code == "not-writable" && DarkDialog.Ask(this, L.T("Нет прав на запись", "No write access"),
                    L.T("Папка игры защищена от записи (например, Program Files). Перезапустить установщик от имени администратора?",
                        "The game folder is write-protected (e.g. Program Files). Restart the setup as administrator?"),
                    L.T("Перезапустить", "Restart"), L.T("Отмена", "Cancel")))
                RestartAsAdmin();
            else { var f = Dialogs.Failed(what, e.Message); DarkDialog.Error(this, f.Title, f.Text); }
        }
        catch (Exception e)
        {
            Log("ОШИБКА / ERROR: " + e);
            _result = (Dot.Error, what + L.T(": ошибка", ": error"), e.Message);
            DarkDialog.Error(this, what + L.T(": ошибка", ": error"), e.Message);
        }
        finally { _busy = false; _primary.Busy = false; RefreshState(); }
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
        if (_busy && !line.StartsWith("---")) { Note(Dot.None, _busyWhat, Disp(line.Trim())); }
    }

    private void Ui(Action a) { if (InvokeRequired) Invoke(a); else a(); }

    // ------------------------------------------------------------------ screenshot mode helpers
    internal void SimulateAfterInstall(InstallResult r) { _slFailure = r.DlssAvailable || !_dlss.Available ? null : r.DlssReason; _touched = false; RefreshState(); }
    internal void Select(string fg, string mul) { _fg = fg; _mul = mul; _touched = true; RefreshState(); }
    internal ModInstaller NewInstaller() => _ctx.Installer(Log);
    internal TechState Dlss => _dlss;
    internal void QaRefreshView() => RefreshView();
    internal void ShowDetails(bool on) { _showDetails = on; RefreshView(); }
    internal void SetResult(Dot d, string title, string sub) { _result = (d, title, sub); RefreshState(); }

    /// <summary>Screenshot mode: the window as it looks in the middle of an operation (nothing runs).</summary>
    internal void PreviewBusy(string what, double value, string logLine)
    {
        _busy = true; _busyWhat = what; _primary.Busy = true;
        RefreshState();
        SetProgress(value);
        Note(Dot.None, what, logLine);
        DoLayout();
    }
}
