using System.Drawing.Drawing2D;
using SotfPerfInstaller.Core;

namespace SotfPerfInstaller.Ui;

/// <summary>Hover transitions (110 ms in, 140 ms out) for all owner-drawn controls; instant when Windows UI effects are off.</summary>
internal static class Anim
{
    private static readonly HashSet<DarkControl> Active = new();
    private static System.Windows.Forms.Timer? _timer;
    public static bool Enabled => SystemInformation.UIEffectsEnabled;

    public static void Run(DarkControl c)
    {
        if (_timer == null)
        {
            _timer = new System.Windows.Forms.Timer { Interval = 15 };
            _timer.Tick += (_, _) =>
            {
                foreach (var x in Active.ToArray()) if (x.IsDisposed || !x.StepAnimation()) Active.Remove(x);
                if (Active.Count == 0) _timer!.Stop();
            };
        }
        Active.Add(c);
        if (!_timer.Enabled) _timer.Start();
    }
}

/// <summary>
/// Base for the owner-drawn controls: double-buffered and transparent (the form surface or the cover art shows through).
/// The font is a role + size in points (<see cref="Face"/>, <see cref="Pt"/>) and is rebuilt for the window's DPI.
/// </summary>
internal abstract class DarkControl : Control
{
    protected float HoverT;      // 0..1, animated
    private bool _hover;
    private Theme.Face _face = Theme.Face.Ui;
    private float _pt = 9.75f;

    protected DarkControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        ForeColor = Theme.Text;
        ApplyFont();
    }

    public Theme.Face Face { get => _face; set { _face = value; ApplyFont(); } }
    public float Pt { get => _pt; set { _pt = value; ApplyFont(); } }

    protected int DpiValue => Theme.DpiOf(this);
    protected float Dpi => DpiValue / 96f;
    protected Font MakeFont(Theme.Face face, float pt) => Theme.Make(face, pt, DpiValue);

    /// <summary>Rebuilds every font of the control for the current DPI (called on DPI change and when the role/size changes).</summary>
    public virtual void ApplyFont()
    {
        var old = Font;
        Font = MakeFont(_face, _pt);
        if (!ReferenceEquals(old, Font) && old != Control.DefaultFont) old.Dispose();
        Invalidate();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); ApplyFont(); }
    protected override void OnPaint(PaintEventArgs e) { Theme.Hq(e.Graphics); Draw(e.Graphics); }
    protected abstract void Draw(Graphics g);
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); if (!Enabled) SetHover(false); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { SetHover(true); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { SetHover(false); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    private void SetHover(bool on)
    {
        if (_hover == on) return;
        _hover = on;
        if (Anim.Enabled && IsHandleCreated) Anim.Run(this); else { HoverT = on ? 1 : 0; Invalidate(); }
    }

    internal bool StepAnimation()
    {
        float target = _hover ? 1 : 0;
        HoverT = HoverT < target ? Math.Min(target, HoverT + 15f / 110f) : Math.Max(target, HoverT - 15f / 140f);
        Invalidate();
        return HoverT != target;
    }

    // ---- screenshot QA hooks: show a state without a mouse or keyboard
    internal void QaHover(float t) { HoverT = t; Invalidate(); }
    internal bool QaFocus { get; set; }
    protected bool ShowFocus => QaFocus || (Focused && ShowFocusCues);

    /// <summary>Keyboard focus: a crisp 2 px ring (no glow), only when Windows shows focus cues.</summary>
    protected void FocusRing(Graphics g, float radius, Color? color = null, float inset = 1)
    {
        if (!ShowFocus) return;
        using var p = new Pen(color ?? Theme.Focus, 2 * Dpi);
        float i = inset * Dpi;
        using var path = Theme.Round(new RectangleF(i, i, Width - 2 * i - 1, Height - 2 * i - 1), Math.Max(1, radius - (inset - 1) * Dpi));
        g.DrawPath(p, path);
    }

    protected static void DrawStr(Graphics g, string text, Font font, Rectangle r, Color c, TextFormatFlags extra = 0) =>
        TextRenderer.DrawText(g, text, font, r, c, TextFormatFlags.NoPrefix | extra);
}

internal enum ButtonKind { Primary, Secondary, Ghost, Segment, Link }

/// <summary>Button: Primary (white, the one main action), Secondary (outlined), Ghost (quiet, icon + text), Segment (inside a
/// <see cref="SegBox"/>), Link (text). Primary can turn into a progress bar (<see cref="Busy"/>).</summary>
internal sealed class FlatButton : DarkControl, IButtonControl
{
    public ButtonKind Kind { get; set; }
    public string? Glyph { get; set; }
    private bool _selected, _down, _busy;
    private double _value = -1;
    private int _phase;
    private System.Windows.Forms.Timer? _spin;
    private Font? _glyphFont;
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }
    public string BusyText { get; set; } = "";
    public DialogResult DialogResult { get; set; }
    internal bool QaDown { get => _down; set { _down = value; Invalidate(); } }
    internal int QaPhase { set { _phase = value; Invalidate(); } }

    public FlatButton(string text, ButtonKind kind = ButtonKind.Secondary, float pt = 0)
    {
        Text = text; Kind = kind; Cursor = Cursors.Hand;
        Face = kind == ButtonKind.Primary ? Theme.Face.Semi : Theme.Face.Ui;
        Pt = pt > 0 ? pt : kind == ButtonKind.Primary ? 10.5f : 9.75f;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
    }

    public override void ApplyFont() { base.ApplyFont(); _glyphFont?.Dispose(); _glyphFont = MakeFont(Theme.Face.Icons, Pt); }

    /// <summary>Progress inside the button (value 0..1, or a moving segment when the value is unknown).</summary>
    public bool Busy
    {
        get => _busy;
        set
        {
            _busy = value;
            if (!value) _value = -1;
            if (value && _spin == null) { _spin = new System.Windows.Forms.Timer { Interval = 30 }; _spin.Tick += (_, _) => { _phase = (_phase + 8) % 1000; if (_value < 0) Invalidate(); }; }
            if (_spin != null) _spin.Enabled = value;
            Cursor = value ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
    }
    public double Value { get => _value; set { _value = value; Invalidate(); } }

    public void NotifyDefault(bool value) { }
    public void PerformClick() { if (Enabled && Visible && !_busy) OnClick(EventArgs.Empty); }
    protected override void OnClick(EventArgs e) { if (_busy) return; base.OnClick(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode is Keys.Space or Keys.Enter) { PerformClick(); e.Handled = true; } base.OnKeyDown(e); }

    protected override void Draw(Graphics g)
    {
        float s = Dpi, rad = (Kind == ButtonKind.Segment ? 3 : 4) * s;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Round(r, rad);
        Color text;
        switch (Kind)
        {
            case ButtonKind.Primary when _busy:
                using (var b = new SolidBrush(Theme.Raised)) g.FillPath(b, path);
                using (var b = new SolidBrush(Color.FromArgb(70, Theme.Accent)))
                {
                    g.SetClip(path);
                    if (_value >= 0) g.FillRectangle(b, 0, 0, (float)(Width * Math.Clamp(_value, 0, 1)), Height);
                    else { float w = Width * 0.3f, x = (Width + w) * _phase / 1000f - w; g.FillRectangle(b, x, 0, w, Height); }
                    g.ResetClip();
                }
                DrawStr(g, BusyText.Length > 0 ? BusyText : Text, Font, ClientRectangle, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                return;
            case ButtonKind.Primary:
                {
                    var fill = !Enabled ? Color.FromArgb(0x3A, 0x45, 0x50) : _down ? Theme.AccentPressed : Theme.Mix(Theme.Accent, Theme.AccentHover, HoverT);
                    using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                    text = Enabled ? Theme.OnAccent : Theme.Muted;
                    break;
                }
            case ButtonKind.Secondary:
                {
                    var fill = _down ? Theme.Pressed : Theme.Mix(Theme.Surface, Theme.Raised, HoverT);
                    using (var b = new SolidBrush(Enabled ? fill : Theme.Surface)) g.FillPath(b, path);
                    using (var p = new Pen(Enabled ? Theme.LineStrong : Theme.Line)) g.DrawPath(p, path);
                    text = Enabled ? ForeColorOr(Theme.Text) : Theme.Faint;
                    break;
                }
            case ButtonKind.Segment:
                {
                    if (_selected && Enabled) using (var b = new SolidBrush(Theme.SegOn)) g.FillPath(b, path);
                    else if (Enabled && HoverT > 0) using (var b = new SolidBrush(Color.FromArgb((int)(255 * HoverT), Theme.Hover))) g.FillPath(b, path);
                    text = !Enabled ? Theme.Faint : _selected ? Theme.Text : Theme.Muted;
                    break;
                }
            case ButtonKind.Link:
                {
                    text = Enabled ? Theme.Mix(Theme.Link, Theme.Text, HoverT) : Theme.Faint;
                    DrawStr(g, Text, Font, ClientRectangle, text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                    var sz = TextRenderer.MeasureText(Text, Font, Size, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                    using (var u = new Pen(Color.FromArgb(Enabled ? (int)(90 + 165 * HoverT) : 60, text), Math.Max(1, (int)s)))
                    { float y = (Height + sz.Height) / 2f - 1.5f * s; g.DrawLine(u, 0, y, Math.Min(Width - 1, sz.Width), y); }
                    FocusRing(g, 3 * s);
                    return;
                }
            default: // Ghost
                {
                    if (Enabled && (HoverT > 0 || _down)) using (var b = new SolidBrush(Color.FromArgb(_down ? 255 : (int)(255 * HoverT), _down ? Theme.Pressed : Theme.Hover))) g.FillPath(b, path);
                    if (_selected) using (var b = new SolidBrush(Theme.SegOn)) g.FillPath(b, path);
                    text = !Enabled ? Theme.Faint : _selected || HoverT > 0.5f ? Theme.Text : ForeColorOr(Theme.Muted);
                    break;
                }
        }
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        if (Glyph != null && _glyphFont != null)
        {
            int gw = (int)(18 * s), tw = TextRenderer.MeasureText(Text, Font, Size, TextFormatFlags.NoPrefix).Width, gap = (int)(6 * s);
            int x0 = Kind == ButtonKind.Ghost ? (int)(10 * s) : Math.Max((int)(8 * s), (Width - gw - gap - tw) / 2);
            DrawStr(g, Glyph, _glyphFont, new Rectangle(x0, 0, gw, Height), text, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            DrawStr(g, Text, Font, new Rectangle(x0 + gw + gap, 0, Width - x0 - gw - gap, Height), text, flags);
        }
        else DrawStr(g, Text, Font, ClientRectangle, text, flags | TextFormatFlags.HorizontalCenter);
        if (Kind == ButtonKind.Primary && Enabled) FocusRing(g, rad, Theme.OnAccent, 3); else FocusRing(g, rad + 1);
    }

    private Color ForeColorOr(Color c) => ForeColor == Theme.Text ? c : ForeColor;

    /// <summary>Width needed for the text at the current font (+ padding, + icon), in device pixels.</summary>
    public int PreferredTextWidth(int pad = 28) =>
        TextRenderer.MeasureText(Text, Font, Size.Empty, Kind == ButtonKind.Link ? TextFormatFlags.NoPadding : TextFormatFlags.Default).Width + (int)((pad + (Glyph != null ? 24 : 0)) * Dpi);

    protected override void Dispose(bool disposing) { if (disposing) { _spin?.Dispose(); _glyphFont?.Dispose(); } base.Dispose(disposing); }
}

/// <summary>Rounded group for <see cref="ButtonKind.Segment"/> buttons (one choice of several).</summary>
internal sealed class SegBox : DarkControl
{
    public Color Fill { get; set; } = Theme.Surface;
    public int SegmentWidth { get; set; } = 52;
    public void Add(params FlatButton[] b) { foreach (var x in b) { x.Kind = ButtonKind.Segment; Controls.Add(x); } }

    /// <summary>Lays the segments out (each at least <see cref="SegmentWidth"/>, wider for longer text) and returns the box size.</summary>
    public Size Arrange(int height)
    {
        int pad = (int)(2 * Dpi), x = pad;
        foreach (FlatButton b in Controls)
        {
            int w = Math.Max((int)(SegmentWidth * Dpi), b.PreferredTextWidth(24));
            b.SetBounds(x, pad, w, height - 2 * pad); x += w;
        }
        return new Size(x + pad, height);
    }

    protected override void Draw(Graphics g)
    {
        using var path = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 4 * Dpi);
        using (var b = new SolidBrush(Fill)) g.FillPath(b, path);
        using (var p = new Pen(Enabled ? Theme.LineStrong : Theme.Line)) g.DrawPath(p, path);
    }
}

/// <summary>Frame-generation mode as a large word with an underline (selected = logo-red mark) and what it does underneath.
/// Locked modes are dimmed, show a padlock and keep the reason in the tooltip and the note.</summary>
internal sealed class ModeTab : DarkControl
{
    private bool _selected, _locked;
    public string Description { get; set; } = "";
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }
    public bool Locked { get => _locked; set { _locked = value; Cursor = value ? Cursors.No : Cursors.Hand; Invalidate(); } }
    public event EventHandler? Chosen;
    private Font? _desc, _icon;
    private const TextFormatFlags Np = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    public ModeTab() { Cursor = Cursors.Hand; SetStyle(ControlStyles.Selectable, true); TabStop = true; Face = Theme.Face.Head; Pt = 16.5f; }

    public override void ApplyFont()
    {
        base.ApplyFont();
        _desc?.Dispose(); _icon?.Dispose();
        _desc = MakeFont(Theme.Face.Ui, 9.5f); _icon = MakeFont(Theme.Face.Icons, 11f);
    }

    protected override void OnClick(EventArgs e) { base.OnClick(e); Focus(); if (!_locked && Enabled) Chosen?.Invoke(this, e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode is Keys.Space or Keys.Enter) { OnClick(e); e.Handled = true; } base.OnKeyDown(e); }

    public int TitleHeight => TextRenderer.MeasureText("Ag", Font, Size.Empty, Np).Height;
    /// <summary>Room for the keyboard focus ring around the content; the layout places the tab this much up and left of the text edge.</summary>
    public int Pad => (int)(6 * Dpi);

    /// <summary>Height for a content width of <paramref name="width"/> (the control itself is 2 × <see cref="Pad"/> larger each way).</summary>
    public int PreferredHeight(int width) => 2 * Pad + TitleHeight + (int)(21 * Dpi) +
        TextRenderer.MeasureText(Description.Length == 0 ? " " : Description, _desc, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | Np).Height;

    protected override void Draw(Graphics g)
    {
        float s = Dpi;
        int P = Pad, W = Width - 2 * P;
        bool dim = _locked || !Enabled;
        var titleColor = dim ? Theme.Faint : _selected ? Theme.Text : Theme.Mix(Theme.Muted, Theme.Text, HoverT * 0.6f);
        int th = TitleHeight;
        DrawStr(g, Text, Font, new Rectangle(P, P, W, th), titleColor, TextFormatFlags.NoPadding);
        if (_locked && _icon != null)
        {
            int tw = TextRenderer.MeasureText(Text, Font, Size.Empty, Np).Width + (int)(4 * s);
            DrawStr(g, "\uE72E", _icon, new Rectangle(P + tw + (int)(2 * s), P, (int)(20 * s), th), Theme.Faint, TextFormatFlags.VerticalCenter);
        }
        float barY = P + th + 8 * s;
        var bar = _selected && !dim ? Theme.Brand : Theme.Mix(Theme.Line, Theme.LineStrong, dim ? 0 : HoverT);
        using (var b = new SolidBrush(bar)) using (var p = Theme.Round(new RectangleF(P, barY, W - 1, 3 * s), 1.5f * s)) g.FillPath(b, p);
        if (_desc != null)
            DrawStr(g, Description, _desc, new Rectangle(P, (int)(barY + 10 * s), W, Height - P - (int)(barY + 10 * s)), dim ? Theme.Faint : Theme.Muted,
                    TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        if (ShowFocus) { using var p = new Pen(Theme.Focus, 2 * s); using var r = Theme.Round(new RectangleF(1, 1, Width - 3, Height - 3), 4 * s); g.DrawPath(p, r); }
    }

    protected override void Dispose(bool disposing) { if (disposing) { _desc?.Dispose(); _icon?.Dispose(); } base.Dispose(disposing); }
}

internal enum Dot { None, Ok, Warn, Error, Info }

/// <summary>Status line: icon + title (+ a muted second line). The state is always icon + word, never colour alone.</summary>
internal sealed class StatusLine : DarkControl
{
    private Dot _dot;
    private readonly float _subPt;
    private Font? _sub, _icon;
    public Dot Dot { get => _dot; set { _dot = value; Invalidate(); } }
    public string Sub { get; set; } = "";
    public Color? TextColor { get; set; }
    public bool Wrap { get; set; } = true;
    private const TextFormatFlags Np = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    public StatusLine(Dot dot = Dot.None, float pt = 9.75f, Theme.Face face = Theme.Face.Ui)
    {
        _dot = dot; _subPt = Math.Max(8.5f, pt - 1.25f);
        Face = face; Pt = pt;
    }

    public override void ApplyFont()
    {
        base.ApplyFont();
        _sub?.Dispose(); _icon?.Dispose();
        _sub = MakeFont(Theme.Face.Ui, _subPt > 0 ? _subPt : 8.5f); _icon = MakeFont(Theme.Face.Icons, Pt * 0.92f);
    }

    private int Indent => _dot != Dot.None ? (int)(24 * Dpi) : 0;

    public int PreferredHeight(int width)
    {
        var flags = Np | (Wrap ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine);
        int w = Math.Max(20, width - Indent);
        int h = TextRenderer.MeasureText(Text.Length == 0 ? " " : Text, Font, new Size(w, int.MaxValue), flags).Height;
        if (Sub.Length > 0 && _sub != null) h += TextRenderer.MeasureText(Sub, _sub, new Size(w, int.MaxValue), flags).Height + (int)(1 * Dpi);
        return h;
    }

    public int PreferredWidth => TextRenderer.MeasureText(Text, Font, Size.Empty, Np).Width + Indent + 1;

    public static (string Glyph, Color Color) Icon(Dot d) => d switch
    {
        Dot.Ok => (Theme.Glyph.Check, Theme.Ok),
        Dot.Warn => (Theme.Glyph.Warning, Theme.Warn),
        Dot.Error => (Theme.Glyph.Error, Theme.Error),
        Dot.Info => (Theme.Glyph.Info, Theme.Muted),
        _ => ("", Theme.Muted),
    };

    protected override void Draw(Graphics g)
    {
        int x = Indent;
        // no GDI side padding: status text shares its left edge with the mode names, headings and the log
        var flags = (Wrap ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine) | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        int lineH = TextRenderer.MeasureText("Ag", Font, Size.Empty, TextFormatFlags.NoPadding).Height;
        if (_dot != Dot.None && _icon != null)
        {
            var (glyph, c) = Icon(_dot);
            DrawStr(g, glyph, _icon, new Rectangle(0, 0, x, lineH), Enabled ? c : Theme.Faint, TextFormatFlags.VerticalCenter);
        }
        var color = !Enabled ? Theme.Faint : TextColor ?? Theme.Text;
        int w = Width - x;
        int th = TextRenderer.MeasureText(Text.Length == 0 ? " " : Text, Font, new Size(Math.Max(20, w), int.MaxValue), flags | TextFormatFlags.NoPrefix).Height;
        DrawStr(g, Text, Font, new Rectangle(x, 0, w, th), color, flags);
        if (Sub.Length > 0 && _sub != null) DrawStr(g, Sub, _sub, new Rectangle(x, th + (int)(1 * Dpi), w, Height - th), Enabled ? Theme.Muted : Theme.Faint, flags);
    }

    protected override void Dispose(bool disposing) { if (disposing) { _sub?.Dispose(); _icon?.Dispose(); } base.Dispose(disposing); }
}

/// <summary>Owner-drawn log: wrapped lines, newest at the bottom once it is full, mouse-wheel scrolling.</summary>
internal sealed class LogView : DarkControl
{
    private readonly List<(string Text, Color Color)> _lines = new();
    private int _scroll;   // pixels scrolled up from the bottom
    public LogView() { Face = Theme.Face.Mono; Pt = 8.75f; }
    public IReadOnlyList<(string Text, Color Color)> Lines => _lines;
    public string LastLine => _lines.Count == 0 ? "" : _lines[^1].Text;

    public void Add(string text)
    {
        var c = text.Contains("ОШИБКА") || text.Contains("ERROR") ? Theme.Error : text.Contains("ВНИМАНИЕ") || text.Contains("WARNING") || text.Contains("недоступен") ? Theme.Warn
              : text.StartsWith("---") ? Theme.Text : text.StartsWith("  ") ? Theme.Faint : Theme.Muted;
        _lines.Add((text, c));
        if (_lines.Count > 2000) _lines.RemoveRange(0, 500);
        _scroll = 0; Invalidate();
    }

    public void Clear() { _lines.Clear(); _scroll = 0; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e) { _scroll = Math.Max(0, _scroll + e.Delta / 2); Invalidate(); base.OnMouseWheel(e); }

    protected override void Draw(Graphics g)
    {
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.Round(r, 6 * Dpi))
        {
            using (var b = new SolidBrush(Theme.Footer)) g.FillPath(b, path);
            using (var p = new Pen(Theme.Line)) g.DrawPath(p, path);
        }
        int pad = (int)(12 * Dpi), w = Width - 2 * pad;
        if (w <= 20) return;
        const TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
        int total = 0;
        foreach (var l in _lines) { total += TextRenderer.MeasureText(g, l.Text, Font, new Size(w, int.MaxValue), flags).Height; if (total > Height) break; }
        float y = total < Height - 2 * pad ? pad + total : Height - pad + _scroll;
        g.SetClip(new Rectangle(pad, pad / 2, w, Height - pad));
        for (int i = _lines.Count - 1; i >= 0 && y > 0; i--)
        {
            int h = TextRenderer.MeasureText(g, _lines[i].Text, Font, new Size(w, int.MaxValue), flags).Height;
            y -= h;
            if (y < Height) TextRenderer.DrawText(g, _lines[i].Text, Font, new Rectangle(pad, (int)y, w, h), _lines[i].Color, flags);
        }
        if (y > 0 && _scroll > 0) _scroll = Math.Max(0, _scroll - (int)y);   // do not scroll past the first line
        g.ResetClip();
    }
}

/// <summary>
/// The cover: the game's key art (from the user's Steam cache, see <see cref="CoverArt"/>) with scrims that exist only to keep the
/// title and the main button readable, the product mark, the name and the tag line. Children (main button, language switch,
/// state note) are transparent and sit on this painting. The painting is cached per size, DPI and language.
/// </summary>
internal sealed class Hero : Control
{
    private Bitmap? _cache;
    private string _title = "", _tagline = "";
    public string Title { get => _title; set { if (_title == value) return; _title = value; Drop(); } }
    public string Tagline { get => _tagline; set { if (_tagline == value) return; _tagline = value; Drop(); } }
    private float S => Theme.DpiOf(this) / 96f;
    /// <summary>Left edge of the title text (the main button and the note align to it).</summary>
    public int TextLeft => (int)(92 * S);

    public Hero()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bg;
    }

    public void Drop() { _cache?.Dispose(); _cache = null; Invalidate(); }
    protected override void OnResize(EventArgs e) { Drop(); base.OnResize(e); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Drop(); }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width <= 0 || Height <= 0) return;
        _cache ??= Render();
        e.Graphics.DrawImageUnscaled(_cache, 0, 0);
    }

    private Bitmap Render()
    {
        float s = S;
        int dpi = Theme.DpiOf(this);
        var bmp = new Bitmap(Width, Height);
        using var g = Graphics.FromImage(bmp);
        Theme.Hq(g);
        g.Clear(Theme.Bg);
        if (CoverArt.Hero is { } art)
        {
            // the subject of the art (hands reaching into the light) sits right of the title block
            float areaX = Width * 0.21f, areaW = Width - areaX;
            float k = Math.Max(areaW / art.Width, (float)Height / art.Height);
            float w = art.Width * k, h = art.Height * k;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(art, areaX + (areaW - w) / 2, (Height - h) / 2, w, h);
            var full = new RectangleF(0, 0, Width, Height);
            using (var lb = new LinearGradientBrush(full, Color.Black, Color.Black, 0f))
            {
                lb.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(242, Theme.Bg), Color.FromArgb(216, Theme.Bg), Color.FromArgb(0, Theme.Bg), Color.FromArgb(0, Theme.Bg) },
                    Positions = new[] { 0f, 0.40f, 0.72f, 1f },
                };
                g.FillRectangle(lb, full);
            }
            var bottom = new RectangleF(0, Height - 90 * s, Width, 90 * s + 1);
            using (var vb = new LinearGradientBrush(bottom, Color.FromArgb(0, Theme.Bg), Theme.Bg, LinearGradientMode.Vertical)) g.FillRectangle(vb, bottom.X, bottom.Y + 1, bottom.Width, bottom.Height);
        }
        else
            OwnCover(g, s);

        // product mark (a real frame and a generated one) + name + tag line, bottom-anchored above the button row
        using var title = Theme.Make(Theme.Face.Display, 34f, dpi);
        using var tag = Theme.Make(Theme.Face.Ui, 12f, dpi);
        const TextFormatFlags np = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        int titleH = TextRenderer.MeasureText(_title.Length == 0 ? "Ag" : _title, title, Size.Empty, np).Height, tagH = TextRenderer.MeasureText("Ag", tag, Size.Empty, np).Height;
        int btnTop = Height - (int)(26 * s) - (int)(46 * s);
        int tagY = btnTop - (int)(18 * s) - tagH, titleY = tagY - titleH + (int)(2 * s);
        float mx = 44 * s, my = titleY + titleH / 2f - 13 * s;
        using (var p = new Pen(Theme.Text, 2 * s)) using (var path = Theme.Round(new RectangleF(mx + 1 * s, my + 11 * s, 21 * s, 16 * s), 1.5f * s)) g.DrawPath(p, path);
        using (var b = new SolidBrush(Theme.Brand)) using (var path = Theme.Round(new RectangleF(mx + 12 * s, my + 2 * s, 21 * s, 16 * s), 1.5f * s)) g.FillPath(b, path);
        TextRenderer.DrawText(g, _title, title, new Point(TextLeft, titleY), Theme.Text, np);
        TextRenderer.DrawText(g, _tagline, tag, new Point(TextLeft, tagY), Theme.Muted, np);
        return bmp;
    }

    /// <summary>
    /// Cover without the game's artwork (no Steam cache, or --no-cover images for public pages): a cold light from the upper right
    /// and the cadence of frame generation - rendered frames outlined, generated frames in the brand red - growing towards the
    /// right edge and fading out behind the title block. Our own drawing, nothing of the game.
    /// </summary>
    private void OwnCover(Graphics g, float s)
    {
        using (var glow = new GraphicsPath())
        {
            glow.AddEllipse(new RectangleF(Width * 0.40f, -Height * 1.05f, Width * 0.95f, Height * 2.1f));
            using var pg = new PathGradientBrush(glow)
            {
                CenterColor = Color.FromArgb(46, 0x6E, 0x8C, 0xA8),
                SurroundColors = new[] { Color.FromArgb(0, Theme.Bg) },
                FocusScales = new PointF(0.15f, 0.15f),
            };
            g.FillPath(pg, glow);
        }
        // a stream of frames coming out of the depth (upper middle) towards the viewer (lower right, cut by the edges)
        float cx = Width * 0.95f, cy = Height * 0.80f, w = 236 * s;
        const float dx = -0.92f, dy = -0.39f;
        var frames = new List<(RectangleF r, bool generated, int a)>();
        for (int i = 0; i < 9 && w > 26 * s; i++)
        {
            float h = w * 0.6f;
            frames.Add((new RectangleF(cx - w / 2, cy - h / 2, w, h), i % 2 == 1, (int)(96 * MathF.Pow(0.80f, i))));
            float next = w * 0.80f, step = (w + next) / 2 + 10 * s;
            cx += dx * step; cy += dy * step * 0.62f; w = next;
        }
        for (int i = frames.Count - 1; i >= 0; i--)   // far ones first: the near frames overlap them
        {
            var (r, generated, a) = frames[i];
            using var path = Theme.Round(r, Math.Max(1f, r.Width / 70f));
            using (var under = new SolidBrush(Color.FromArgb(200, Theme.Bg))) g.FillPath(under, path);
            if (generated) { using var fill = new SolidBrush(Color.FromArgb(a * 2 / 5, Theme.Brand)); g.FillPath(fill, path); }
            using var edge = new Pen(Color.FromArgb(a, generated ? Theme.Brand : Theme.Text), 1.25f * s);
            g.DrawPath(edge, path);
        }
        var bottom = new RectangleF(0, Height - 70 * s, Width, 70 * s + 1);
        using (var vb = new LinearGradientBrush(bottom, Color.FromArgb(0, Theme.Bg), Theme.Bg, LinearGradientMode.Vertical)) g.FillRectangle(vb, bottom.X, bottom.Y + 1, bottom.Width, bottom.Height);
        var full = new RectangleF(0, 0, Width, Height);
        using var lb = new LinearGradientBrush(full, Color.Black, Color.Black, 0f);
        lb.InterpolationColors = new ColorBlend
        {
            Colors = new[] { Theme.Bg, Color.FromArgb(235, Theme.Bg), Color.FromArgb(0, Theme.Bg), Color.FromArgb(0, Theme.Bg) },
            Positions = new[] { 0f, 0.38f, 0.66f, 1f },
        };
        g.FillRectangle(lb, full);
    }

    protected override void Dispose(bool disposing) { if (disposing) _cache?.Dispose(); base.Dispose(disposing); }
}

/// <summary>
/// Dark dialog (question / message / error): the title is a heading inside the window (as in Windows 11 dialogs), the text below,
/// the main answer on the right, the safe answer focused. Built for the window's DPI and rebuilt when the DPI changes.
/// </summary>
internal sealed class DarkDialog : Form
{
    public enum Kind { Question, Message, Error }
    private readonly StatusLine _head, _body;
    private readonly FlatButton _ok;
    private readonly FlatButton? _cancel;
    internal static bool NoActivate;   // screenshot QA: never take the focus from another window
    internal FlatButton? QaCancel => _cancel;

    private DarkDialog(string title, string text, string yes, string? no, Kind kind, bool danger = false)
    {
        Text = title; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        BackColor = Theme.Surface; AutoScaleMode = AutoScaleMode.None; KeyPreview = true;
        _head = new StatusLine(kind == Kind.Error ? Dot.Error : Dot.None, 13.5f, Theme.Face.Head) { Text = title, Wrap = true };
        _body = new StatusLine(Dot.None, 10f) { Text = text, TextColor = Theme.Text };
        _ok = danger ? new FlatButton(yes, ButtonKind.Secondary, 10f) { ForeColor = Theme.Error } : new FlatButton(yes, ButtonKind.Primary, 10f);
        _ok.Click += (_, _) => { DialogResult = DialogResult.Yes; Close(); };
        Controls.AddRange(new Control[] { _head, _body, _ok });
        AcceptButton = _ok;
        if (no != null)
        {
            _cancel = new FlatButton(no, ButtonKind.Secondary, 10f);
            _cancel.Click += (_, _) => { DialogResult = DialogResult.No; Close(); };
            Controls.Add(_cancel);
            CancelButton = _cancel;
            Shown += (_, _) => _cancel.Focus();   // the safe choice has the keyboard focus
        }
        Arrange();
    }

    protected override bool ShowWithoutActivation => NoActivate;
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitleBar(Handle); }
    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); foreach (var c in Controls.OfType<DarkControl>()) c.ApplyFont(); Arrange(); }

    private void Arrange()
    {
        float s = Theme.DpiOf(this) / 96f;
        int w = (int)(560 * s), pad = (int)(28 * s), inner = w - 2 * pad;
        _head.SetBounds(pad, (int)(24 * s), inner, _head.PreferredHeight(inner));
        _body.SetBounds(pad, _head.Bottom + (int)(12 * s), inner, _body.PreferredHeight(inner) + 2);
        int bh = (int)(36 * s), by = _body.Bottom + (int)(28 * s);
        int okW = Math.Max((int)(120 * s), _ok.PreferredTextWidth(36));
        _ok.SetBounds(w - pad - okW, by, okW, bh);
        if (_cancel != null) { int cw = Math.Max((int)(120 * s), _cancel.PreferredTextWidth(36)); _cancel.SetBounds(_ok.Left - (int)(10 * s) - cw, by, cw, bh); }
        ClientSize = new Size(w, by + bh + (int)(22 * s));
    }

    /// <summary>Builds the dialog (screenshot QA shows it without activation instead of <see cref="Form.ShowDialog()"/>).</summary>
    internal static DarkDialog Create(string title, string text, string yes, string? no, Kind kind, bool danger = false) => new(title, text, yes, no, kind, danger);

    /// <summary>Question; <paramref name="danger"/> = an action that removes things: its button is outlined in the error colour, not the bright main button.</summary>
    public static bool Ask(IWin32Window? owner, string title, string text, string yes, string no, bool danger = false) => Show(owner, title, text, yes, no, Kind.Question, danger) == DialogResult.Yes;
    public static void Info(IWin32Window? owner, string title, string text) => Show(owner, title, text, "OK", null, Kind.Message);
    public static void Error(IWin32Window? owner, string title, string text) => Show(owner, title, text, "OK", null, Kind.Error);

    private static DialogResult Show(IWin32Window? owner, string title, string text, string yes, string? no, Kind kind, bool danger = false)
    {
        using var f = new DarkDialog(title, text, yes, no, kind, danger) { StartPosition = owner != null ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen };
        return owner != null ? f.ShowDialog(owner) : f.ShowDialog();
    }
}

/// <summary>README / licenses viewer (embedded documents).</summary>
internal sealed class DocViewer : Form
{
    private readonly TextBox _text;
    private readonly FlowLayoutPanel _bar;

    public DocViewer(IEnumerable<(string Title, string Text)> docs)
    {
        Text = "Sons of the Forest Performance Overhaul — " + L.T("документы", "documents");
        BackColor = Theme.Bg; StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.None;
        HandleCreated += (_, _) => Theme.DarkTitleBar(Handle);
        _text = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Theme.Surface, ForeColor = Theme.Text, Dock = DockStyle.Fill };
        _bar = new FlowLayoutPanel { Dock = DockStyle.Top, BackColor = Theme.Footer };
        foreach (var (title, body) in docs.ToList())
        {
            var b = new FlatButton(title, ButtonKind.Ghost);
            b.Click += (_, _) => { foreach (var c in _bar.Controls.OfType<FlatButton>()) c.Selected = c == b; _text.Text = body.Replace("\r\n", "\n").Replace("\n", "\r\n"); _text.SelectionStart = 0; };
            _bar.Controls.Add(b);
        }
        Controls.Add(_text); Controls.Add(_bar);
        Arrange();
        if (_bar.Controls.Count > 0) Load += (_, _) => ((FlatButton)_bar.Controls[0]).PerformClick();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); foreach (var c in _bar.Controls.OfType<DarkControl>()) c.ApplyFont(); Arrange(); }

    private void Arrange()
    {
        int dpi = Theme.DpiOf(this); float s = dpi / 96f;
        var old = _text.Font;
        _text.Font = Theme.Make(Theme.Face.Ui, 10f, dpi);
        if (old != Control.DefaultFont) old.Dispose();
        _bar.Height = (int)(48 * s); _bar.Padding = new Padding((int)(10 * s), (int)(9 * s), (int)(10 * s), (int)(9 * s));
        foreach (var b in _bar.Controls.OfType<FlatButton>()) { b.Height = (int)(30 * s); b.Width = b.PreferredTextWidth(28); b.Margin = new Padding(0, 0, (int)(4 * s), 0); }
        ClientSize = new Size((int)(900 * s), (int)(620 * s)); MinimumSize = SizeFromClientSize(new Size((int)(600 * s), (int)(400 * s)));
    }
}
