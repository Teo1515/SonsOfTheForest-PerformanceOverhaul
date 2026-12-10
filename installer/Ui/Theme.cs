using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using SotfPerfInstaller.Core;

namespace SotfPerfInstaller.Ui;

/// <summary>UI language: Russian or English (auto from the OS culture, toggle in the header).</summary>
internal static class L
{
    public static bool Ru = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "ru" or "uk" or "be" or "kk";
    public static string T(string ru, string en) => Ru ? ru : en;
    public static string T(Txt t) => Ru ? t.Ru : t.En;
}

/// <summary>"Sons of the Forest" dark theme: near-black, dark green / charcoal panels, bone-white text, blood-red and amber accents.</summary>
internal static class Theme
{
    public static readonly Color Bg = Color.FromArgb(11, 13, 11);
    public static readonly Color Panel = Color.FromArgb(22, 29, 24);
    public static readonly Color PanelHi = Color.FromArgb(29, 38, 32);
    public static readonly Color Border = Color.FromArgb(40, 52, 44);
    public static readonly Color Input = Color.FromArgb(15, 20, 17);
    public static readonly Color Text = Color.FromArgb(232, 226, 208);
    public static readonly Color Dim = Color.FromArgb(150, 150, 136);
    public static readonly Color Faint = Color.FromArgb(88, 94, 86);
    public static readonly Color Amber = Color.FromArgb(217, 164, 65);
    public static readonly Color Red = Color.FromArgb(179, 54, 44);
    public static readonly Color RedHi = Color.FromArgb(204, 72, 60);
    public static readonly Color Green = Color.FromArgb(112, 170, 96);
    public static readonly Color Forest = Color.FromArgb(28, 52, 36);

    public static Font Ui(float size, FontStyle style = FontStyle.Regular) => new("Segoe UI", size, style, GraphicsUnit.Point);
    public static Font Semi(float size) => Pick(size, FontStyle.Regular, "Segoe UI Semibold", "Segoe UI");
    public static Font Display(float size) => Pick(size, FontStyle.Bold, "Bahnschrift", "Segoe UI");
    public static Font Mono(float size) => Pick(size, FontStyle.Regular, "Cascadia Mono", "Consolas");

    private static Font Pick(float size, FontStyle style, params string[] families)
    {
        foreach (var f in families)
            if (FontFamily.Families.Any(x => x.Name.Equals(f, StringComparison.OrdinalIgnoreCase))) return new Font(f, size, style, GraphicsUnit.Point);
        return new Font(FontFamily.GenericSansSerif, size, style, GraphicsUnit.Point);
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void Hq(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
    }

    /// <summary>Dark window title bar (Windows 10 20H1+ / 11).</summary>
    public static void DarkTitleBar(IntPtr hwnd)
    {
        int on = 1;
        try { if (DwmSetWindowAttribute(hwnd, 20, ref on, 4) != 0) DwmSetWindowAttribute(hwnd, 19, ref on, 4); } catch { }
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
