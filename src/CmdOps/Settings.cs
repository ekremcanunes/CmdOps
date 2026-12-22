using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CmdOps;

public enum SendMode
{
    /// <summary>Character by character, each sent as itself.</summary>
    Type,
    /// <summary>Clipboard, then the paste key.</summary>
    Paste,
    /// <summary>Real key presses, for consoles that ignore typed characters.</summary>
    Keys,
}

/// <summary>
/// Optional settings.ini next to the exe:  Key = value   (# starts a comment, keys ignore case).
/// A missing file or an invalid value falls back to the default for that field.
/// </summary>
public sealed class Settings
{
    public const string FileName = "settings.ini";

    public static readonly KeyCombo DefaultPasteKey = new(KeyMods.Ctrl, 0x56);                    // Ctrl+V
    public static readonly KeyCombo DefaultHotkey = new(KeyMods.Alt | KeyMods.Shift, 0x20);       // Alt+Shift+Space

    public static Settings Default { get; } = new Settings(SendMode.Type, 5, 280);

    public Settings(SendMode mode, int delay, int width)
        : this(mode, delay, width, DefaultPasteKey, KeyLayoutKind.US, DefaultHotkey) { }

    public Settings(SendMode mode, int delay, int width, KeyCombo pasteKey, KeyLayoutKind layout, KeyCombo? hotkey)
    {
        Mode = mode;
        Delay = delay;
        Width = width;
        PasteKey = pasteKey;
        Layout = layout;
        Hotkey = hotkey;
    }

    /// <summary>Type: character by character. Paste: clipboard + the paste key. Keys: real key presses.</summary>
    public SendMode Mode { get; }
    /// <summary>Delay between characters, ms (0..1000).</summary>
    public int Delay { get; }
    /// <summary>Width of one column in pixels at 100% scaling (240..2000).</summary>
    public int Width { get; }
    /// <summary>What paste mode presses. Linux terminals usually want Ctrl+Shift+V or Shift+Insert.</summary>
    public KeyCombo PasteKey { get; }
    /// <summary>Keys mode: the keyboard at the far end.</summary>
    public KeyLayoutKind Layout { get; }
    /// <summary>Opens the search box from any window. Null: no global shortcut.</summary>
    public KeyCombo? Hotkey { get; }

    public static Settings Parse(string content)
    {
        var mode = Default.Mode;
        var delay = Default.Delay;
        var width = Default.Width;
        var pasteKey = Default.PasteKey;
        var layout = Default.Layout;
        var hotkey = Default.Hotkey;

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
                else if (Is(value, "Keys")) mode = SendMode.Keys;
            }
            else if (Is(key, "Delay") && TryInt(value, 0, 1000, out var d)) delay = d;
            else if (Is(key, "Width") && TryInt(value, 240, 2000, out var w)) width = w;
            else if (Is(key, "PasteKey") && KeyCombo.TryParse(value, out var paste)) pasteKey = paste;
            else if (Is(key, "Layout"))
            {
                if (Is(value, "US")) layout = KeyLayoutKind.US;
                else if (Is(value, "Local")) layout = KeyLayoutKind.Local;
            }
            else if (Is(key, "Hotkey"))
            {
                if (Is(value, "None") || Is(value, "Off")) hotkey = null;
                else if (KeyCombo.TryParse(value, out var combo) && combo.IsGlobal) hotkey = combo;
            }
        }

        return new Settings(mode, delay, width, pasteKey, layout, hotkey);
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
