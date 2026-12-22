using System;
using System.Collections.Generic;
using System.Globalization;
using static CmdOps.NativeMethods;

namespace CmdOps;

/// <summary>One keyboard event to inject: a key going down or up.</summary>
public readonly struct KeyStroke : IEquatable<KeyStroke>
{
    public KeyStroke(ushort key, ushort scan, uint flags)
    {
        Key = key;
        Scan = scan;
        Flags = flags;
    }

    public ushort Key { get; }
    public ushort Scan { get; }
    public uint Flags { get; }

    public bool IsUp => (Flags & KEYEVENTF_KEYUP) != 0;
    public bool IsCharacter => (Flags & KEYEVENTF_UNICODE) != 0;
    public bool IsScanCode => (Flags & KEYEVENTF_SCANCODE) != 0;
    public bool IsExtended => (Flags & KEYEVENTF_EXTENDEDKEY) != 0;

    /// <summary>A character sent as itself: comes out right whatever the keyboard layouts are.</summary>
    public static KeyStroke Character(char c, bool up)
        => new(0, c, KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0));

    /// <summary>A physical key position: what a real keyboard sends.</summary>
    public static KeyStroke ScanCode(ushort scan, bool extended, bool up)
        => new(0, scan, KEYEVENTF_SCANCODE | (extended ? KEYEVENTF_EXTENDEDKEY : 0) | (up ? KEYEVENTF_KEYUP : 0));

    /// <summary>A named key (Ctrl, V, Left...), with its position filled in for clients that read positions.</summary>
    public static KeyStroke Named(ushort key, ushort scan, bool extended, bool up)
        => new(key, scan, (extended ? KEYEVENTF_EXTENDEDKEY : 0) | (up ? KEYEVENTF_KEYUP : 0));

    public bool Equals(KeyStroke other) => Key == other.Key && Scan == other.Scan && Flags == other.Flags;
    public override bool Equals(object? obj) => obj is KeyStroke other && Equals(other);
    public override int GetHashCode() => (Key << 16 | Scan) ^ (int)(Flags << 28);

    public override string ToString()
        => (IsCharacter ? "'" + (char)Scan + "'" : IsScanCode ? "sc" + Scan.ToString("X2") : "vk" + Key.ToString("X2"))
         + (IsExtended ? "e" : "") + (IsUp ? "↑" : "↓");
}

/// <summary>Events that go out in one call, so nothing else can slip in between them.</summary>
public sealed class KeyStep
{
    public KeyStep(KeyStroke[] strokes, int pauseAfterMs = 0)
    {
        Strokes = strokes;
        PauseAfterMs = pauseAfterMs;
    }

    public KeyStroke[] Strokes { get; }

    /// <summary>Wait this long afterwards instead of the usual delay between characters.</summary>
    public int PauseAfterMs { get; }
}

/// <summary>The text exactly as it will be typed, and where the cursor should end up.</summary>
public sealed class TypedText
{
    /// <summary>Put this in a command where the cursor should wait once the command is typed.</summary>
    public const string CursorMarker = "{cursor}";

    TypedText(string text, int cursorBack)
    {
        Text = text;
        CursorBack = cursorBack;
    }

    public string Text { get; }

    /// <summary>How many times Left is pressed after typing, to bring the cursor back to the marker.</summary>
    public int CursorBack { get; }

    /// <summary>
    /// Enter is never typed, so line breaks become spaces. With <paramref name="markers"/>, the first
    /// {cursor} is taken out and remembered; clipboard text is typed as it is.
    /// </summary>
    public static TypedText Parse(string text, bool markers = true)
    {
        var typed = text.Replace("\r", "").Replace('\n', ' ');
        var at = markers ? typed.IndexOf(CursorMarker, StringComparison.Ordinal) : -1;
        if (at < 0) return new TypedText(typed, 0);

        var after = typed.Substring(at + CursorMarker.Length);
        // One press of Left per visible character: an emoji is two chars but one step.
        return new TypedText(typed.Substring(0, at) + after, new StringInfo(after).LengthInTextElements);
    }
}

/// <summary>Everything that will be sent for one command, worked out before the first key goes out.</summary>
public sealed class TypingPlan
{
    /// <summary>After the paste key, wait for the far end to take the text before moving the cursor.</summary>
    public const int PasteSettleMs = 350;

    const ushort ScanLeftShift = 0x2A, ScanRightAlt = 0x38, ScanSpace = 0x39, ScanLeft = 0x4B;

    public TypingPlan(IReadOnlyList<KeyStep> steps) => Steps = steps;

    public IReadOnlyList<KeyStep> Steps { get; }

    /// <summary>Type mode: every character goes out as itself.</summary>
    public static TypingPlan Unicode(TypedText text)
    {
        var steps = new List<KeyStep>();
        var s = text.Text;
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                // The two halves of an emoji stay together.
                steps.Add(new KeyStep(new[]
                {
                    KeyStroke.Character(s[i], false), KeyStroke.Character(s[i], true),
                    KeyStroke.Character(s[i + 1], false), KeyStroke.Character(s[i + 1], true),
                }));
                i++;
            }
            else steps.Add(new KeyStep(new[] { KeyStroke.Character(s[i], false), KeyStroke.Character(s[i], true) }));
        }
        AddCursorBack(steps, text.CursorBack, scanOnly: false);
        return new TypingPlan(steps);
    }

    /// <summary>
    /// Keys mode: every character becomes the key presses for it on the given keyboard. Returns null, with
    /// the reason, when that keyboard can't produce one of the characters; nothing is typed then.
    /// </summary>
    public static TypingPlan? Keys(TypedText text, IKeyLayout layout, out string? error)
    {
        var steps = new List<KeyStep>();
        foreach (var c in text.Text)
        {
            if (!layout.TryMap(c, out var chord))
            {
                error = Messages.CannotType(c);
                return null;
            }
            steps.Add(new KeyStep(Press(chord)));
        }
        AddCursorBack(steps, text.CursorBack, scanOnly: true);
        error = null;
        return new TypingPlan(steps);
    }

    /// <summary>Paste mode: the paste key, then the cursor moves once the text has landed.</summary>
    public static TypingPlan Paste(KeyCombo pasteKey, int cursorBack, Func<ushort, ushort>? scanOf = null)
    {
        var steps = new List<KeyStep> { new(Press(pasteKey, scanOf), cursorBack > 0 ? PasteSettleMs : 0) };
        AddCursorBack(steps, cursorBack, scanOnly: false);
        return new TypingPlan(steps);
    }

    static void AddCursorBack(List<KeyStep> steps, int count, bool scanOnly)
    {
        for (var i = 0; i < count; i++)
        {
            steps.Add(scanOnly
                ? new KeyStep(new[] { KeyStroke.ScanCode(ScanLeft, true, false), KeyStroke.ScanCode(ScanLeft, true, true) })
                : new KeyStep(new[] { KeyStroke.Named(VK_LEFT, ScanLeft, true, false), KeyStroke.Named(VK_LEFT, ScanLeft, true, true) }));
        }
    }

    // Modifiers go down before the key and come up after it, all in one step: a stop can't leave Shift held.
    static KeyStroke[] Press(KeyChord chord)
    {
        var strokes = new List<KeyStroke>(8);
        if (chord.Shift) strokes.Add(KeyStroke.ScanCode(ScanLeftShift, false, false));
        if (chord.AltGr) strokes.Add(KeyStroke.ScanCode(ScanRightAlt, true, false));
        strokes.Add(KeyStroke.ScanCode(chord.Scan, false, false));
        strokes.Add(KeyStroke.ScanCode(chord.Scan, false, true));
        if (chord.AltGr) strokes.Add(KeyStroke.ScanCode(ScanRightAlt, true, true));
        if (chord.Shift) strokes.Add(KeyStroke.ScanCode(ScanLeftShift, false, true));
        if (chord.Dead)
        {
            strokes.Add(KeyStroke.ScanCode(ScanSpace, false, false));
            strokes.Add(KeyStroke.ScanCode(ScanSpace, false, true));
        }
        return strokes.ToArray();
    }

    static KeyStroke[] Press(KeyCombo combo, Func<ushort, ushort>? scanOf)
    {
        scanOf ??= key => (ushort)MapVirtualKey(key, MAPVK_VK_TO_VSC);

        var held = new List<(ushort key, ushort scan, bool extended)>();
        if ((combo.Mods & KeyMods.Ctrl) != 0) held.Add((VK_CONTROL, 0x1D, false));
        if ((combo.Mods & KeyMods.Alt) != 0) held.Add((VK_MENU, 0x38, false));
        if ((combo.Mods & KeyMods.Shift) != 0) held.Add((VK_SHIFT, ScanLeftShift, false));
        if ((combo.Mods & KeyMods.Win) != 0) held.Add((VK_LWIN, 0x5B, true));

        var strokes = new List<KeyStroke>(held.Count * 2 + 2);
        foreach (var (key, scan, extended) in held) strokes.Add(KeyStroke.Named(key, scan, extended, false));
        var main = scanOf(combo.Key);
        strokes.Add(KeyStroke.Named(combo.Key, main, IsExtendedKey(combo.Key), false));
        strokes.Add(KeyStroke.Named(combo.Key, main, IsExtendedKey(combo.Key), true));
        for (var i = held.Count - 1; i >= 0; i--) strokes.Add(KeyStroke.Named(held[i].key, held[i].scan, held[i].extended, true));
        return strokes.ToArray();
    }

    // PageUp..Down (0x21-0x28), Insert and Delete share their positions with the number pad; the flag tells them apart.
    static bool IsExtendedKey(ushort key) => (key >= 0x21 && key <= 0x28) || key == 0x2D || key == 0x2E;
}
