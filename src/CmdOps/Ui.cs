using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CmdOps;

/// <summary>The colours of the panel and the editor.</summary>
internal static class Theme
{
    public static readonly Color Window = Color.FromArgb(24, 26, 31);
    public static readonly Color Field = Color.FromArgb(33, 36, 43);
    public static readonly Color Tile = Color.FromArgb(38, 41, 49);
    public static readonly Color TileHover = Color.FromArgb(50, 54, 64);
    public static readonly Color TilePressed = Color.FromArgb(30, 33, 40);
    public static readonly Color TileSelected = Color.FromArgb(36, 54, 90);
    public static readonly Color TileSelectedHover = Color.FromArgb(44, 66, 108);
    public static readonly Color Border = Color.FromArgb(54, 58, 68);
    public static readonly Color Text = Color.FromArgb(232, 234, 238);
    public static readonly Color TextDim = Color.FromArgb(139, 147, 161);
    public static readonly Color Accent = Color.FromArgb(76, 141, 255);
    public static readonly Color AccentHover = Color.FromArgb(108, 162, 255);
    public static readonly Color Warning = Color.FromArgb(245, 185, 70);
    public static readonly Color WarningBack = Color.FromArgb(58, 46, 20);
    public static readonly Color Danger = Color.FromArgb(232, 84, 96);
    public static readonly Color Success = Color.FromArgb(78, 201, 140);

    /// <summary>The colour as Windows wants it for window frames (0x00BBGGRR).</summary>
    public static int ColorRef(Color c) => c.R | c.G << 8 | c.B << 16;
}

/// <summary>Icons from Segoe MDL2 Assets, the icon font that ships with Windows 10 and 11.</summary>
internal static class Glyphs
{
    public const string Menu = "\uE700";
    public const string Add = "\uE710";
    public const string Edit = "\uE70F";
    public const string Stop = "\uE71A";
    public const string Search = "\uE721";
    public const string Delete = "\uE74D";
    public const string Up = "\uE74A";
    public const string Down = "\uE74B";
    public const string ChevronLeft = "\uE76B";
    public const string ChevronRight = "\uE76C";
    public const string Paste = "\uE77F";
    public const string Warning = "\uE7BA";
    public const string Close = "\uE8BB";
    public const string Minimize = "\uE921";
    public const string Info = "\uE946";
    public const string Settings = "\uE713";
    public const string Back = "\uE72B";
    public const string Show = "\uE7B3";
    public const string Hide = "\uED1A";
}

/// <summary>
/// Sizes and fonts for one display scale. Every pixel value in the windows goes through <see cref="Px"/>,
/// so they stay sharp at 125%, 150% and so on instead of being stretched by Windows.
/// </summary>
public sealed class Ui : IDisposable
{
    public Ui(float scale)
    {
        Scale = scale;
        Text = Make("Segoe UI", 12f, FontStyle.Regular);
        Bold = Make("Segoe UI Semibold", 12f, FontStyle.Regular);
        Small = Make("Segoe UI", 10.5f, FontStyle.Regular);
        Mono = Make(MonoFamily, 11.5f, FontStyle.Regular);
        Icons = Make("Segoe MDL2 Assets", 12f, FontStyle.Regular);
        IconsSmall = Make("Segoe MDL2 Assets", 9.5f, FontStyle.Regular);
    }

    /// <summary>1 at 100% (96 DPI), 1.5 at 150%.</summary>
    public float Scale { get; }

    public Font Text { get; }
    public Font Bold { get; }
    public Font Small { get; }
    public Font Mono { get; }
    public Font Icons { get; }
    public Font IconsSmall { get; }

    /// <summary>A size given for 100% scaling, in pixels at this scale.</summary>
    public int Px(int value) => (int)Math.Round(value * Scale);

    /// <summary>The scale of the main display, for before a window exists.</summary>
    public static float SystemScale()
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        return g.DpiX / 96f;
    }

    /// <summary>A rectangle with rounded corners.</summary>
    public static GraphicsPath Round(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 1)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// Draws an icon in the middle of the bounds. Icons are smoothed in grey, not with ClearType: their
    /// thin strokes would pick up blue and orange fringes and look tinted.
    /// </summary>
    public static void DrawGlyph(Graphics g, string glyph, Font font, Rectangle bounds, Color color)
    {
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using (var brush = new SolidBrush(color))
        using (var format = new StringFormat(StringFormat.GenericTypographic))
        {
            format.Alignment = StringAlignment.Center;
            format.LineAlignment = StringAlignment.Center;
            format.FormatFlags |= StringFormatFlags.NoClip;
            g.DrawString(glyph, font, brush, bounds, format);
        }
        g.TextRenderingHint = hint;
    }

    /// <summary>The width an icon takes: icon fonts are as wide as they are tall.</summary>
    public static int GlyphWidth(Font font) => (int)Math.Ceiling(font.Size) + 1;

    // Sizes are in pixels, not points: the scale is ours to apply, per monitor.
    Font Make(string family, float size, FontStyle style) => new(family, size * Scale, style, GraphicsUnit.Pixel);

    // Cascadia Mono comes with Windows 11; Consolas is on every Windows.
    static readonly string MonoFamily = FontExists("Cascadia Mono") ? "Cascadia Mono" : "Consolas";

    static bool FontExists(string family)
    {
        using var font = new Font(family, 10f);
        return string.Equals(font.Name, family, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        Text.Dispose();
        Bold.Dispose();
        Small.Dispose();
        Mono.Dispose();
        Icons.Dispose();
        IconsSmall.Dispose();
    }
}
