using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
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

/// <summary>
/// Design system «Showcase» (concept B, chosen 2026-12-09): the cold moonlit black-blue of the game's key art, white for the one
/// main action, the red of the Sons of the Forest logo only as the selection mark. Status colours are always paired with an icon
/// and a word. Contrast (WCAG): Text 17.2:1, Muted 9.2:1 on Bg; OnAccent 17.2:1 on Accent; LineStrong 3.6:1 (control borders).
/// </summary>
internal static class Theme
{
    public static readonly Color Bg = Color.FromArgb(0x0C, 0x11, 0x16);        // canvas (black-blue of the key art)
    public static readonly Color Footer = Color.FromArgb(0x0A, 0x0E, 0x12);
    public static readonly Color Surface = Color.FromArgb(0x12, 0x19, 0x20);
    public static readonly Color Raised = Color.FromArgb(0x1A, 0x23, 0x2C);
    public static readonly Color Hover = Color.FromArgb(0x18, 0x21, 0x2A);
    public static readonly Color Pressed = Color.FromArgb(0x20, 0x2B, 0x35);
    public static readonly Color Line = Color.FromArgb(0x24, 0x30, 0x39);
    public static readonly Color LineStrong = Color.FromArgb(0x5E, 0x6E, 0x7B);
    public static readonly Color Text = Color.FromArgb(0xF1, 0xF4, 0xF6);
    public static readonly Color Muted = Color.FromArgb(0xA9, 0xB6, 0xC1);
    public static readonly Color Faint = Color.FromArgb(0x6D, 0x7B, 0x87);
    public static readonly Color Accent = Color.FromArgb(0xE6, 0xEC, 0xF0);      // main action: the brightest thing on screen (15.6:1 with OnAccent)
    public static readonly Color AccentHover = Color.White;                          // hover must read as a change, not a 2 % shift
    public static readonly Color AccentPressed = Color.FromArgb(0xC9, 0xD3, 0xDA);
    public static readonly Color OnAccent = Color.FromArgb(0x0C, 0x11, 0x16);
    public static readonly Color Link = Color.FromArgb(0xD7, 0xE1, 0xE8);
    public static readonly Color SegOn = Color.FromArgb(0x24, 0x31, 0x3C);
    public static readonly Color Brand = Color.FromArgb(0xE3, 0x34, 0x2A);       // Sons of the Forest logo red: selection mark only
    public static readonly Color Ok = Color.FromArgb(0x7C, 0xC7, 0x9A);
    public static readonly Color Warn = Color.FromArgb(0xE9, 0xBD, 0x62);
    public static readonly Color Error = Color.FromArgb(0xF0, 0x7A, 0x6B);
    public static readonly Color Focus = Color.FromArgb(0xF1, 0xF4, 0xF6);

    // Fonts (all built into Windows 10/11 with Cyrillic): Bahnschrift — an instrument-like DIN face for titles and mode names,
    // Segoe UI Variable (Windows 11; Segoe UI on 10) for text, Segoe Fluent Icons / MDL2 Assets for icons, Consolas for the log.
    // Fonts are created in PIXELS for the DPI of the window they are drawn in (see DpiOf), so the text keeps its size when the window
    // moves to a monitor with another scale (per-monitor DPI v2) — point fonts would stay at the system DPI.
    public enum Face { Ui, Semi, Head, Display, Icons, Mono }

    public static Font Make(Face face, float pt, int dpi) => face switch
    {
        Face.Semi => Pick(pt, dpi, FontStyle.Regular, "Segoe UI Variable Text Semibold", "Segoe UI Semibold", "Segoe UI"),
        Face.Head => Pick(pt, dpi, FontStyle.Regular, "Bahnschrift SemiBold SemiConden", "Bahnschrift SemiBold", "Segoe UI Semibold"),
        Face.Display => Pick(pt, dpi, FontStyle.Bold, "Bahnschrift Condensed", "Bahnschrift", "Segoe UI"),
        Face.Icons => Pick(pt, dpi, FontStyle.Regular, "Segoe Fluent Icons", "Segoe MDL2 Assets"),
        Face.Mono => Pick(pt, dpi, FontStyle.Regular, "Cascadia Mono", "Consolas"),
        _ => Pick(pt, dpi, FontStyle.Regular, "Segoe UI Variable Text", "Segoe UI"),
    };

    private static readonly HashSet<string> Installed = new(FontFamily.Families.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
    private static Font Pick(float pt, int dpi, FontStyle style, params string[] families)
    {
        float px = pt * dpi / 72f;
        foreach (var f in families)
            if (Installed.Contains(f)) return new Font(f, px, style, GraphicsUnit.Pixel);
        return new Font(FontFamily.GenericSansSerif, px, style, GraphicsUnit.Pixel);
    }

    /// <summary>Screenshot QA only: render the window exactly as at this DPI (all metrics and fonts follow it). Null = the real DPI.</summary>
    public static int? SimulatedDpi;
    public static int DpiOf(Control c) => SimulatedDpi ?? c.DeviceDpi;

    /// <summary>
    /// Core messages are bilingual ("Папка не найдена / folder not found: D:\\…"). Shows the half in the UI language and keeps the
    /// detail after the first ": " of the English half (paths, codes). Anything that does not look like "ru / en" is shown as is.
    /// </summary>
    public static string OneLanguage(string message)
    {
        int i = message.IndexOf(" / ", StringComparison.Ordinal);
        if (i <= 0 || message.IndexOf(" / ", i + 3, StringComparison.Ordinal) >= 0) return message;
        string ru = message[..i], en = message[(i + 3)..];
        bool cyr(string t) => t.Any(ch => ch is >= 'А' and <= 'я' or 'ё' or 'Ё');
        if (!cyr(ru) || en.Length == 0 || !char.IsAscii(en[0]) || !char.IsLetter(en[0])) return message;
        if (!L.Ru) return char.ToUpperInvariant(en[0]) + en[1..];
        int d = en.IndexOf(": ", StringComparison.Ordinal);
        return d >= 0 && !ru.Contains(": ") && !cyr(en[(d + 2)..]) ? ru + en[d..] : ru;
    }

    /// <summary>Multipliers in Core status texts are written "x2"; the interface writes "×2".</summary>
    public static string Pretty(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"(?<![\w])x([234])(?![\w])", "×$1");

    /// <summary>Segoe Fluent Icons code points used by the setup (verified to render on Windows 10 MDL2 and Windows 11 Fluent).</summary>
    public static class Glyph
    {
        public const string Check = "\uE73E", Warning = "\uE7BA", Error = "\uE783", Info = "\uE946", Repair = "\uE90F", Power = "\uE7E8",
            Undo = "\uE7A7", Delete = "\uE74D", Log = "\uE81C", Play = "\uE768", Folder = "\uE8B7", Download = "\uE896", Globe = "\uE774",
            Document = "\uE8A5", ChevronDown = "\uE70D", Completed = "\uE930";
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

    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    /// <summary>Dark window frame; on Windows 11 the caption takes the canvas colour so the title bar merges with the cover art.</summary>
    public static void DarkTitleBar(IntPtr hwnd)
    {
        int on = 1;
        try { if (DwmSetWindowAttribute(hwnd, 20, ref on, 4) != 0) DwmSetWindowAttribute(hwnd, 19, ref on, 4); } catch { }
        int caption = ColorRef(Bg), text = ColorRef(Muted), border = ColorRef(Line);
        try { DwmSetWindowAttribute(hwnd, 35, ref caption, 4); DwmSetWindowAttribute(hwnd, 36, ref text, 4); DwmSetWindowAttribute(hwnd, 34, ref border, 4); } catch { }
    }

    private static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}

/// <summary>
/// Sons of the Forest key art from the user's own Steam library cache (Steam\appcache\librarycache\1326470\library_hero.jpg).
/// Read at run time only, never embedded in the EXE or the release; without it the cover is the plain canvas colour.
/// </summary>
internal static class CoverArt
{
    private static Image? _hero;
    private static bool _tried;
    /// <summary>Screenshot mode --no-cover: images for public pages are rendered without the game's artwork (the plain canvas a user without the Steam cache sees).</summary>
    public static bool Disabled;

    public static Image? Hero
    {
        get
        {
            if (Disabled) return null;
            if (_tried) return _hero;
            _tried = true;
            foreach (var root in GameLocator.SteamRoots())
            {
                foreach (var rel in new[] { @"appcache\librarycache\1326470\library_hero.jpg", @"appcache\librarycache\1326470_library_hero.jpg" })
                {
                    var p = Path.Combine(root, rel);
                    try
                    {
                        if (!File.Exists(p) || new FileInfo(p).Length > 8 << 20) continue;
                        using var fs = File.OpenRead(p);
                        using var img = Image.FromStream(fs);
                        _hero = new Bitmap(img);           // detached copy: the cache file is not kept open
                        return _hero;
                    }
                    catch { }
                }
            }
            return null;
        }
    }
}
