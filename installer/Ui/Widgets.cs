using System.Drawing.Drawing2D;
using SotfPerfInstaller.Core;

namespace SotfPerfInstaller.Ui;

/// <summary>Base for the owner-drawn controls: double-buffered, repainted on resize, paints its parent's background first.</summary>
internal abstract class DarkControl : Control
{
    protected DarkControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        ForeColor = Theme.Text;
    }

    protected Color ParentBack => Parent?.BackColor ?? Theme.Bg;
    protected float Dpi => DeviceDpi / 96f;

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(ParentBack);
        Theme.Hq(e.Graphics);
        Draw(e.Graphics);
    }

    protected abstract void Draw(Graphics g);
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
}

/// <summary>Section panel: rounded dark-green panel with an amber title.</summary>
internal sealed class Card : Panel
{
    public string Title { get; set; } = "";
    public Card()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        Theme.Hq(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Round(r, 8 * DeviceDpi / 96f);
        using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, path);
        using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
        using var f = Theme.Semi(9f);
        TextRenderer.DrawText(g, Title.ToUpperInvariant(), f, new Point((int)(14 * DeviceDpi / 96f), (int)(10 * DeviceDpi / 96f)), Theme.Amber, TextFormatFlags.NoPrefix);
        using var accent = new Pen(Theme.Red, 2 * DeviceDpi / 96f);
        float y = 32 * DeviceDpi / 96f;
        g.DrawLine(accent, 14 * DeviceDpi / 96f, y, 44 * DeviceDpi / 96f, y);
    }
}

internal enum ButtonKind { Primary, Secondary, Ghost, Segment }

internal sealed class FlatButton : DarkControl
{
    public ButtonKind Kind { get; set; } = ButtonKind.Secondary;
    private bool _selected, _hover, _down;
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

    public FlatButton(string text, ButtonKind kind = ButtonKind.Secondary) { Text = text; Kind = kind; Cursor = Cursors.Hand; Font = Theme.Semi(9.5f); }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

    protected override void Draw(Graphics g)
    {
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Round(r, 5 * Dpi);
        Color fill, border, text;
        if (!Enabled) (fill, border, text) = (Kind == ButtonKind.Ghost ? ParentBack : Color.FromArgb(24, 28, 25), Color.FromArgb(34, 40, 36), Theme.Faint);
        else switch (Kind)
        {
            case ButtonKind.Primary: (fill, border, text) = (_down ? Theme.Red : _hover ? Theme.RedHi : Theme.Red, Theme.RedHi, Color.White); break;
            case ButtonKind.Ghost: (fill, border, text) = (ParentBack, ParentBack, _hover ? Theme.Text : Theme.Amber); break;
            case ButtonKind.Segment when _selected: (fill, border, text) = (Theme.Amber, Theme.Amber, Theme.Bg); break;
            default: (fill, border, text) = (_down ? Theme.Panel : _hover ? Color.FromArgb(44, 58, 48) : Theme.PanelHi, _hover ? Theme.Amber : Theme.Border, Theme.Text); break;
        }
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        using (var p = new Pen(border)) g.DrawPath(p, path);
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, flags);
        if (Kind == ButtonKind.Ghost && _hover && Enabled)
        {
            var sz = TextRenderer.MeasureText(Text, Font);
            using var u = new Pen(Theme.Amber);
            float x0 = (Width - sz.Width) / 2f + 3, y = (Height + sz.Height) / 2f - 2;
            g.DrawLine(u, x0, y, x0 + sz.Width - 6, y);
        }
    }

    public void PerformClick() => OnClick(EventArgs.Empty);

    /// <summary>Width needed for the text at the current font (+ padding).</summary>
    public int PreferredTextWidth(int pad = 28) => TextRenderer.MeasureText(Text, Font).Width + (int)(pad * Dpi);
}

internal enum Dot { None, Ok, Warn, Error, Info }

/// <summary>Coloured status dot + wrapping text.</summary>
internal sealed class StatusLine : DarkControl
{
    private Dot _dot;
    public Dot Dot { get => _dot; set { _dot = value; Invalidate(); } }
    public Color? TextColor { get; set; }
    public StatusLine(Dot dot = Dot.None, float size = 9.5f) { _dot = dot; Font = Theme.Ui(size); }

    protected override void Draw(Graphics g)
    {
        int x = 0;
        if (_dot != Dot.None)
        {
            var c = _dot switch { Dot.Ok => Theme.Green, Dot.Warn => Theme.Amber, Dot.Error => Theme.RedHi, _ => Theme.Dim };
            float d = 8 * Dpi, cy = TextRenderer.MeasureText("Ag", Font).Height / 2f;
            using (var b = new SolidBrush(Color.FromArgb(60, c))) g.FillEllipse(b, 0, cy - d, d * 2, d * 2);
            using (var b = new SolidBrush(c)) g.FillEllipse(b, d / 2, cy - d / 2, d, d);
            x = (int)(22 * Dpi);
        }
        var color = TextColor ?? (Enabled ? Theme.Text : Theme.Faint);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x, Height), color, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Frame-generation choice tile (selected = amber frame; locked = dim with a padlock and the reason as tooltip / note).</summary>
internal sealed class OptionTile : DarkControl
{
    private bool _selected, _locked, _hover;
    public string Subtitle { get; set; } = "";
    public Color Accent { get; set; } = Theme.Amber;
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }
    public bool Locked { get => _locked; set { _locked = value; Cursor = value ? Cursors.No : Cursors.Hand; Invalidate(); } }
    public event EventHandler? Chosen;

    public OptionTile() { Font = Theme.Semi(11f); Cursor = Cursors.Hand; }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnClick(EventArgs e) { base.OnClick(e); if (!_locked && Enabled) Chosen?.Invoke(this, e); }

    protected override void Draw(Graphics g)
    {
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        using var path = Theme.Round(r, 6 * Dpi);
        bool dim = _locked || !Enabled;
        using (var b = new SolidBrush(_selected ? Color.FromArgb(46, 40, 22) : dim ? Color.FromArgb(18, 22, 19) : _hover ? Color.FromArgb(36, 48, 40) : Theme.Input)) g.FillPath(b, path);
        using (var p = new Pen(_selected ? Theme.Amber : dim ? Color.FromArgb(34, 40, 36) : _hover ? Theme.Dim : Theme.Border, (_selected ? 2 : 1) * Dpi)) g.DrawPath(p, path);
        // accent bar
        using (var b = new SolidBrush(dim ? Theme.Faint : Accent)) g.FillRectangle(b, 12 * Dpi, 12 * Dpi, 3 * Dpi, Height - 24 * Dpi);
        int x = (int)(24 * Dpi);
        TextRenderer.DrawText(g, Text, Font, new Point(x, (int)(10 * Dpi)), dim ? Theme.Faint : Theme.Text, TextFormatFlags.NoPrefix);
        using var small = Theme.Ui(8.5f);
        TextRenderer.DrawText(g, Subtitle, small, new Rectangle(x, (int)(34 * Dpi), Width - x - (int)(8 * Dpi), Height - (int)(36 * Dpi)),
            dim ? Theme.Faint : _selected ? Theme.Amber : Theme.Dim, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        if (_locked) Padlock(g, Width - 22 * Dpi, 10 * Dpi, Dpi);
        else if (_selected) { using var p = new Pen(Theme.Amber, 2 * Dpi); g.DrawLines(p, new[] { new PointF(Width - 24 * Dpi, 18 * Dpi), new PointF(Width - 19 * Dpi, 23 * Dpi), new PointF(Width - 11 * Dpi, 13 * Dpi) }); }
    }

    private static void Padlock(Graphics g, float x, float y, float s)
    {
        using var p = new Pen(Theme.Dim, 1.6f * s);
        g.DrawArc(p, x + 2 * s, y, 8 * s, 9 * s, 180, 180);
        using var b = new SolidBrush(Theme.Dim);
        g.FillRectangle(b, x, y + 5 * s, 12 * s, 9 * s);
    }
}

/// <summary>Thin amber progress bar (value 0..1, or animated when <see cref="Busy"/> without a value).</summary>
internal sealed class ThinProgress : DarkControl
{
    private readonly System.Windows.Forms.Timer _t = new() { Interval = 40 };
    private double _value = -1; private bool _busy; private int _phase;
    public ThinProgress() { _t.Tick += (_, _) => { _phase = (_phase + 6) % 1000; Invalidate(); }; }
    public double Value { get => _value; set { _value = value; Invalidate(); } }
    public bool Busy { get => _busy; set { _busy = value; _t.Enabled = value; if (!value) _value = -1; Invalidate(); } }

    protected override void Draw(Graphics g)
    {
        using (var b = new SolidBrush(Theme.Border)) g.FillRectangle(b, 0, 0, Width, Height);
        if (!_busy) return;
        using var a = new SolidBrush(Theme.Amber);
        if (_value >= 0) g.FillRectangle(a, 0, 0, (float)(Width * Math.Clamp(_value, 0, 1)), Height);
        else { float w = Width * 0.25f, x = (Width + w) * _phase / 1000f - w; g.FillRectangle(a, x, 0, w, Height); }
    }

    protected override void Dispose(bool disposing) { if (disposing) _t.Dispose(); base.Dispose(disposing); }
}

/// <summary>Owner-drawn log: wrapped lines, newest at the bottom, mouse-wheel scrolling.</summary>
internal sealed class LogView : DarkControl
{
    private readonly List<(string Text, Color Color)> _lines = new();
    private int _scroll;   // pixels scrolled up from the bottom
    public LogView() { Font = Theme.Mono(8.75f); BackColor = Theme.Input; }
    public IReadOnlyList<(string Text, Color Color)> Lines => _lines;

    public void Add(string text)
    {
        var c = text.Contains("ОШИБКА") || text.Contains("ERROR") ? Theme.RedHi : text.Contains("ВНИМАНИЕ") || text.Contains("WARNING") || text.Contains("недоступен") ? Theme.Amber
              : text.StartsWith("---") ? Theme.Amber : text.StartsWith("  ") ? Theme.Dim : Theme.Text;
        _lines.Add((text, c));
        if (_lines.Count > 2000) _lines.RemoveRange(0, 500);
        _scroll = 0; Invalidate();
    }

    public void Clear() { _lines.Clear(); _scroll = 0; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e) { _scroll = Math.Max(0, _scroll + e.Delta / 2); Invalidate(); base.OnMouseWheel(e); }
    protected override void OnMouseEnter(EventArgs e) { Focus(); base.OnMouseEnter(e); }

    protected override void Draw(Graphics g)
    {
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.Round(r, 6 * Dpi))
        {
            using (var b = new SolidBrush(Theme.Input)) g.FillPath(b, path);
            using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
        }
        int pad = (int)(10 * Dpi), w = Width - 2 * pad;
        if (w <= 20) return;
        const TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
        float y = Height - pad + _scroll;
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

/// <summary>Dark single-line text box with a rounded border.</summary>
internal sealed class InputBox : Panel
{
    public readonly TextBox Box = new() { BorderStyle = BorderStyle.None, BackColor = Theme.Input, ForeColor = Theme.Text };
    public InputBox()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Input;
        Box.Font = Theme.Ui(9.75f);
        Controls.Add(Box);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int pad = (int)(9 * DeviceDpi / 96f);
        Box.SetBounds(pad, (Height - Box.PreferredHeight) / 2, Width - 2 * pad, Box.PreferredHeight);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Bg);
        Theme.Hq(e.Graphics);
        using var path = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 5 * DeviceDpi / 96f);
        using (var b = new SolidBrush(Theme.Input)) e.Graphics.FillPath(b, path);
        using var p = new Pen(Box.Focused ? Theme.Amber : Theme.Border);
        e.Graphics.DrawPath(p, path);
    }
}

/// <summary>Header: forest silhouette, icon, product name, author, setup version and the installed version badge.</summary>
internal sealed class Banner : DarkControl
{
    private static readonly Image? Icon256 = LoadIcon();
    public string Installed { get; set; } = "";
    public Dot InstalledDot { get; set; } = Dot.None;

    private static Image? LoadIcon()
    {
        var s = typeof(Banner).Assembly.GetManifestResourceStream("asset\\app.png");
        return s == null ? null : Image.FromStream(s);
    }

    protected override void Draw(Graphics g)
    {
        var r = ClientRectangle;
        using (var b = new LinearGradientBrush(r, Color.FromArgb(20, 34, 25), Theme.Bg, LinearGradientMode.Vertical)) g.FillRectangle(b, r);
        // treeline: two layers of pine silhouettes
        Trees(g, seed: 7, baseY: Height, minH: Height * 0.35f, maxH: Height * 0.75f, color: Color.FromArgb(17, 28, 21), step: 26 * Dpi);
        Trees(g, seed: 3, baseY: Height, minH: Height * 0.18f, maxH: Height * 0.45f, color: Color.FromArgb(12, 19, 14), step: 18 * Dpi);
        using (var fade = new LinearGradientBrush(r, Color.FromArgb(235, 11, 13, 11), Color.FromArgb(0, 11, 13, 11), LinearGradientMode.Horizontal)) g.FillRectangle(fade, 0, 0, Width * 0.62f, Height);
        using (var red = new SolidBrush(Theme.Red)) g.FillRectangle(red, 0, Height - 3 * Dpi, Width, 3 * Dpi);

        float s = Dpi, x = 22 * s;
        if (Icon256 != null) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(Icon256, x, 18 * s, 76 * s, 76 * s); x += 92 * s; }
        using var small = Theme.Semi(9.5f);
        using var big = Theme.Display(23f);
        using var sub = Theme.Ui(9.5f);
        TextRenderer.DrawText(g, "SONS OF THE FOREST", small, new Point((int)x, (int)(20 * s)), Theme.Amber, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, "PERFORMANCE OVERHAUL", big, new Point((int)(x - 2 * s), (int)(38 * s)), Theme.Text, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, L.T("Установщик v0.6.0 Beta  ·  автор TEO", "Setup v0.6.0 Beta  ·  by TEO"), sub, new Point((int)x, (int)(80 * s)), Theme.Dim, TextFormatFlags.NoPrefix);

        if (Installed.Length > 0)   // badge, bottom-right
        {
            using var bf = Theme.Semi(9f);
            var sz = TextRenderer.MeasureText(Installed, bf);
            float bw = sz.Width + 34 * s, bh = 26 * s, bx = Width - bw - 20 * s, by = Height - bh - 16 * s;
            using var path = Theme.Round(new RectangleF(bx, by, bw, bh), 13 * s);
            using (var b = new SolidBrush(Color.FromArgb(210, 15, 20, 17))) g.FillPath(b, path);
            var c = InstalledDot switch { Dot.Ok => Theme.Green, Dot.Warn => Theme.Amber, Dot.Error => Theme.RedHi, _ => Theme.Dim };
            using (var p = new Pen(c)) g.DrawPath(p, path);
            using (var b = new SolidBrush(c)) g.FillEllipse(b, bx + 11 * s, by + bh / 2 - 4 * s, 8 * s, 8 * s);
            TextRenderer.DrawText(g, Installed, bf, new Rectangle((int)(bx + 24 * s), (int)by, (int)(bw - 26 * s), (int)bh), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    private void Trees(Graphics g, int seed, float baseY, float minH, float maxH, Color color, float step)
    {
        var rnd = new Random(seed);
        using var b = new SolidBrush(color);
        for (float x = Width * 0.35f; x < Width + step; x += step * (0.6f + (float)rnd.NextDouble() * 0.8f))
        {
            float h = minH + (float)rnd.NextDouble() * (maxH - minH), w = h * 0.42f;
            for (int t = 0; t < 3; t++)   // three tiers per tree
            {
                float top = baseY - h + t * h * 0.22f, bottom = baseY - h * (0.45f - t * 0.2f), half = w * (0.45f + t * 0.25f) / 2;
                g.FillPolygon(b, new[] { new PointF(x, top), new PointF(x + half, bottom), new PointF(x - half, bottom) });
            }
            g.FillRectangle(b, x - w * 0.05f, baseY - h * 0.1f, w * 0.1f, h * 0.1f);
        }
    }
}

/// <summary>Small dark dialogs (question / message) so the whole setup keeps one look.</summary>
internal static class DarkDialog
{
    public static bool Ask(IWin32Window? owner, string title, string text, string yes, string no) => Show(owner, title, text, yes, no) == DialogResult.Yes;
    public static void Info(IWin32Window? owner, string title, string text) => Show(owner, title, text, "OK", null);

    private static DialogResult Show(IWin32Window? owner, string title, string text, string yes, string? no)
    {
        using var f = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
            StartPosition = owner != null ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen, BackColor = Theme.Panel, AutoScaleMode = AutoScaleMode.Dpi,
        };
        f.HandleCreated += (_, _) => Theme.DarkTitleBar(f.Handle);
        float s = f.DeviceDpi / 96f;
        var body = new StatusLine(Dot.None, 10f) { Text = text, Location = new Point((int)(20 * s), (int)(18 * s)) };
        int w = (int)(520 * s);
        using (var gr = f.CreateGraphics())
            body.Size = new Size(w - (int)(40 * s), TextRenderer.MeasureText(gr, text, body.Font, new Size(w - (int)(40 * s), int.MaxValue), TextFormatFlags.WordBreak).Height + 6);
        var ok = new FlatButton(yes, ButtonKind.Primary);
        ok.Size = new Size(Math.Max((int)(110 * s), ok.PreferredTextWidth()), (int)(34 * s));
        f.ClientSize = new Size(w, body.Bottom + (int)(70 * s));
        ok.Location = new Point(f.ClientSize.Width - ok.Width - (int)(20 * s), f.ClientSize.Height - ok.Height - (int)(16 * s));
        ok.Click += (_, _) => { f.DialogResult = DialogResult.Yes; f.Close(); };
        f.Controls.Add(body); f.Controls.Add(ok);
        if (no != null)
        {
            var cancel = new FlatButton(no) { Size = new Size(Math.Max((int)(110 * s), TextRenderer.MeasureText(no, Theme.Semi(9.5f)).Width + (int)(28 * s)), (int)(34 * s)) };
            cancel.Location = new Point(ok.Left - cancel.Width - (int)(10 * s), ok.Top);
            cancel.Click += (_, _) => { f.DialogResult = DialogResult.No; f.Close(); };
            f.Controls.Add(cancel);
        }
        return owner != null ? f.ShowDialog(owner) : f.ShowDialog();
    }
}

/// <summary>README / licenses viewer (embedded documents).</summary>
internal sealed class DocViewer : Form
{
    public DocViewer(IEnumerable<(string Title, string Text)> docs)
    {
        Text = "Sons of the Forest Performance Overhaul — " + L.T("документы", "documents");
        BackColor = Theme.Bg; StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(900, 640); MinimumSize = new Size(600, 400);
        HandleCreated += (_, _) => Theme.DarkTitleBar(Handle);
        var text = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Theme.Input, ForeColor = Theme.Text,
            Font = Theme.Ui(10f), Dock = DockStyle.Fill,
        };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, BackColor = Theme.Panel, Padding = new Padding(8) };
        var list = docs.ToList();
        foreach (var (title, body) in list)
        {
            var b = new FlatButton(title, ButtonKind.Segment) { Height = 28 };
            b.Width = b.PreferredTextWidth(24);
            b.Click += (_, _) => { foreach (var c in bar.Controls.OfType<FlatButton>()) c.Selected = c == b; text.Text = body.Replace("\r\n", "\n").Replace("\n", "\r\n"); text.SelectionStart = 0; };
            bar.Controls.Add(b);
        }
        Controls.Add(text); Controls.Add(bar);
        if (bar.Controls.Count > 0) Load += (_, _) => ((FlatButton)bar.Controls[0]).PerformClick();
    }
}
