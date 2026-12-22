using System;
using System.Collections.Generic;
using System.Text;

namespace CmdOps;

/// <summary>Which keyboard the far end has, for Keys mode.</summary>
public enum KeyLayoutKind
{
    /// <summary>A US keyboard: consoles and remote machines that decide the character from the key position.</summary>
    US,
    /// <summary>The same keyboard as the window you type into on this machine.</summary>
    Local,
}

/// <summary>How to press one character on a keyboard: which key, with which modifiers.</summary>
public readonly struct KeyChord
{
    public KeyChord(ushort scan, bool shift = false, bool altGr = false, bool dead = false)
    {
        Scan = scan;
        Shift = shift;
        AltGr = altGr;
        Dead = dead;
    }

    /// <summary>The physical key position (hardware scan code).</summary>
    public ushort Scan { get; }
    public bool Shift { get; }
    public bool AltGr { get; }
    /// <summary>The key is an accent that waits for a letter; Space after it gives the character itself.</summary>
    public bool Dead { get; }
}

public interface IKeyLayout
{
    /// <summary>False when the keyboard has no key for this character.</summary>
    bool TryMap(char c, out KeyChord chord);
}

/// <summary>The US QWERTY keyboard, built in so it works whatever layouts this machine has installed.</summary>
public sealed class UsKeyLayout : IKeyLayout
{
    public static UsKeyLayout Instance { get; } = new();

    readonly Dictionary<char, KeyChord> keys = new();

    UsKeyLayout()
    {
        // Each row of the keyboard: scan code of its first key, then the characters without and with Shift.
        Row(0x29, "`", "~");
        Row(0x02, "1234567890-=", "!@#$%^&*()_+");
        Row(0x10, "qwertyuiop[]", "QWERTYUIOP{}");
        Row(0x1E, "asdfghjkl;'", "ASDFGHJKL:\"");
        Row(0x2B, "\\", "|");
        Row(0x2C, "zxcvbnm,./", "ZXCVBNM<>?");
        keys[' '] = new KeyChord(0x39);
        keys['\t'] = new KeyChord(0x0F);
    }

    void Row(ushort firstScan, string plain, string shifted)
    {
        for (var i = 0; i < plain.Length; i++)
        {
            keys[plain[i]] = new KeyChord((ushort)(firstScan + i));
            keys[shifted[i]] = new KeyChord((ushort)(firstScan + i), shift: true);
        }
    }

    public bool TryMap(char c, out KeyChord chord) => keys.TryGetValue(c, out chord);
}

/// <summary>A keyboard layout installed on this machine, read from Windows.</summary>
public sealed class LocalKeyLayout : IKeyLayout
{
    const int Shift = 1, Ctrl = 2, Alt = 4;

    readonly IntPtr layout;
    readonly Dictionary<char, KeyChord?> cache = new();

    public LocalKeyLayout(IntPtr layout) => this.layout = layout;

    /// <summary>The layout the given window types with.</summary>
    public static LocalKeyLayout ForWindow(IntPtr window) => new(NativeMethods.LayoutOfWindow(window));

    public bool TryMap(char c, out KeyChord chord)
    {
        if (!cache.TryGetValue(c, out var known)) cache[c] = known = Map(c);
        chord = known ?? default;
        return known != null;
    }

    KeyChord? Map(char c)
    {
        var result = NativeMethods.VkKeyScanEx(c, layout);
        if (result == -1) return null;

        var key = (uint)(result & 0xFF);
        var state = (result >> 8) & 0xFF;
        var shift = (state & Shift) != 0;
        var altGr = (state & (Ctrl | Alt)) == (Ctrl | Alt);
        // Ctrl or Alt alone would be a shortcut, and the higher bits are for Japanese keyboards.
        if ((state & ~Shift) != 0 && !altGr) return null;
        if ((state & ~(Shift | Ctrl | Alt)) != 0) return null;

        var scan = NativeMethods.MapVirtualKeyEx(key, NativeMethods.MAPVK_VK_TO_VSC, layout);
        if (scan == 0) return null;

        return new KeyChord((ushort)scan, shift, altGr, IsDeadKey(key, scan, shift, altGr));
    }

    bool IsDeadKey(uint key, uint scan, bool shift, bool altGr)
    {
        var keyState = new byte[256];
        if (shift) keyState[NativeMethods.VK_SHIFT] = 0x80;
        if (altGr) keyState[NativeMethods.VK_CONTROL] = keyState[NativeMethods.VK_MENU] = 0x80;
        // Flag 4: only ask, don't leave the accent waiting in the keyboard state.
        return NativeMethods.ToUnicodeEx(key, scan, keyState, new StringBuilder(8), 8, 4, layout) < 0;
    }
}
