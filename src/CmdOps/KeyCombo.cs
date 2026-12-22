using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace CmdOps;

[Flags]
public enum KeyMods { None = 0, Ctrl = 1, Alt = 2, Shift = 4, Win = 8 }

/// <summary>
/// A key combination written as text, e.g. "Ctrl+Alt+D" or "Shift+Insert". Used for the global shortcuts
/// and for the key that paste mode presses.
/// </summary>
public readonly struct KeyCombo : IEquatable<KeyCombo>
{
    static readonly Dictionary<string, ushort> ByName = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<ushort, string> ByKey = new();

    static KeyCombo()
    {
        void Add(ushort vk, string name, params string[] aliases)
        {
            ByKey[vk] = name;
            ByName[name] = vk;
            foreach (var alias in aliases) ByName[alias] = vk;
        }

        for (var c = 'A'; c <= 'Z'; c++) Add(c, c.ToString());
        for (var c = '0'; c <= '9'; c++) Add(c, c.ToString());
        for (var i = 1; i <= 24; i++) Add((ushort)(0x6F + i), "F" + i);
        Add(0x20, "Space");
        Add(0x09, "Tab");
        Add(0x0D, "Enter", "Return");
        Add(0x1B, "Esc", "Escape");
        Add(0x08, "Backspace", "Back");
        Add(0x2D, "Insert", "Ins");
        Add(0x2E, "Delete", "Del");
        Add(0x24, "Home");
        Add(0x23, "End");
        Add(0x21, "PageUp", "PgUp");
        Add(0x22, "PageDown", "PgDn");
        Add(0x25, "Left");
        Add(0x26, "Up");
        Add(0x27, "Right");
        Add(0x28, "Down");
        Add(0x13, "Pause");
        Add(0xBB, "Plus");
        Add(0xBD, "Minus");
        Add(0xBC, "Comma");
        Add(0xBE, "Period");
    }

    public KeyCombo(KeyMods mods, ushort key)
    {
        Mods = mods;
        Key = key;
    }

    public KeyMods Mods { get; }

    /// <summary>The virtual-key code of the main key.</summary>
    public ushort Key { get; }

    /// <summary>
    /// Safe to take over system-wide: it has Ctrl, Alt or Win. A bare key or Shift+key would swallow normal typing.
    /// </summary>
    public bool IsGlobal => (Mods & (KeyMods.Ctrl | KeyMods.Alt | KeyMods.Win)) != 0;

    public static bool TryParse(string? text, out KeyCombo combo)
    {
        combo = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text!.Split('+');
        var mods = KeyMods.None;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            switch (Fold(parts[i]).ToUpperInvariant())
            {
                case "CTRL": case "CONTROL": mods |= KeyMods.Ctrl; break;
                case "ALT": mods |= KeyMods.Alt; break;
                case "SHIFT": mods |= KeyMods.Shift; break;
                case "WIN": case "WINDOWS": mods |= KeyMods.Win; break;
                default: return false;
            }
        }

        if (!ByName.TryGetValue(Fold(parts[parts.Length - 1]), out var key)) return false;
        combo = new KeyCombo(mods, key);
        return true;
    }

    /// <summary>The combination from a WinForms key event. False for keys we have no name for, and for a modifier alone.</summary>
    public static bool TryFromKeys(Keys keyData, out KeyCombo combo)
    {
        combo = default;
        var key = (ushort)(keyData & Keys.KeyCode);
        if (!ByKey.ContainsKey(key)) return false;

        var mods = KeyMods.None;
        if ((keyData & Keys.Control) != 0) mods |= KeyMods.Ctrl;
        if ((keyData & Keys.Alt) != 0) mods |= KeyMods.Alt;
        if ((keyData & Keys.Shift) != 0) mods |= KeyMods.Shift;
        combo = new KeyCombo(mods, key);
        return true;
    }

    // "SHİFT" and "ınsert" from a Turkish keyboard are the same words as "SHIFT" and "insert".
    static string Fold(string s) => s.Trim().Replace('İ', 'I').Replace('ı', 'i');

    public override string ToString()
    {
        var text = "";
        if ((Mods & KeyMods.Ctrl) != 0) text += "Ctrl+";
        if ((Mods & KeyMods.Alt) != 0) text += "Alt+";
        if ((Mods & KeyMods.Shift) != 0) text += "Shift+";
        if ((Mods & KeyMods.Win) != 0) text += "Win+";
        return text + (ByKey.TryGetValue(Key, out var name) ? name : "0x" + Key.ToString("X2"));
    }

    public bool Equals(KeyCombo other) => Mods == other.Mods && Key == other.Key;
    public override bool Equals(object? obj) => obj is KeyCombo other && Equals(other);
    public override int GetHashCode() => ((int)Mods << 16) | Key;
}
