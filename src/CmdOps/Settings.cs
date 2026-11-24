using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CmdOps;

public enum SendMode { Type, Paste }

/// <summary>
/// Optional settings.ini next to the exe:  Key = value   (# starts a comment, keys ignore case).
/// A missing file or an invalid value falls back to the default for that field.
/// </summary>
public sealed class Settings
{
    public const string FileName = "settings.ini";

    public static Settings Default { get; } = new Settings(SendMode.Type, 5, 280);

    public Settings(SendMode mode, int delay, int width)
    {
        Mode = mode;
        Delay = delay;
        Width = width;
    }

    /// <summary>Type: character by character. Paste: clipboard + Ctrl+V.</summary>
    public SendMode Mode { get; }
    /// <summary>Delay between characters in Type mode, ms (0..1000).</summary>
    public int Delay { get; }
    /// <summary>Panel width in pixels (240..2000; the header alone needs about 200).</summary>
    public int Width { get; }

    public static Settings Parse(string content)
    {
        var mode = Default.Mode;
        var delay = Default.Delay;
        var width = Default.Width;

        foreach (var raw in Regex.Split(content, "\r?\n"))
        {
            var hash = raw.IndexOf('#');
            var line = hash >= 0 ? raw.Substring(0, hash) : raw;
            var eq = line.IndexOf('=');
            if (eq < 1) continue;

            var key = line.Substring(0, eq).Trim();
            var value = line.Substring(eq + 1).Trim();

            // Ordinal comparisons: under Turkish culture "WIDTH".ToLower() is "wıdth".
            if (Is(key, "Mode"))
            {
                if (Is(value, "Type")) mode = SendMode.Type;
                else if (Is(value, "Paste")) mode = SendMode.Paste;
            }
            else if (Is(key, "Delay") && TryInt(value, 0, 1000, out var d)) delay = d;
            else if (Is(key, "Width") && TryInt(value, 240, 2000, out var w)) width = w;
        }

        return new Settings(mode, delay, width);
    }

    public static Settings Load(string baseDir)
    {
        var path = Path.Combine(baseDir, FileName);
        return File.Exists(path) ? Parse(File.ReadAllText(path, Encoding.UTF8)) : Default;
    }

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    static bool TryInt(string s, int min, int max, out int value)
        => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;
}
