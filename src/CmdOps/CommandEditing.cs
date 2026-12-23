using System.Collections.Generic;
using System.Linq;

namespace CmdOps;

/// <summary>The rules a command has to meet before the editor saves it.</summary>
public static class CommandEditing
{
    /// <summary>
    /// Null when the command can be saved, otherwise what to fix. The checks exist because of the file
    /// format: a name that looked like a comment, a header or a shortcut would be read back as something else.
    /// </summary>
    /// <param name="others">Every other command in the file (not the one being edited).</param>
    /// <param name="searchHotkey">The shortcut that opens the search box.</param>
    /// <param name="secret">The text is a password or token.</param>
    public static string? Validate(string name, string text, string group, KeyCombo? hotkey,
        IReadOnlyList<CommandEntry> others, KeyCombo? searchHotkey, bool secret = false)
    {
        var t = Lang.T;
        name = name.Trim();
        if (name.Length == 0) return t.GiveName;
        if (name.Contains("=")) return t.NameNoEquals;
        if (name[0] == '#' || name[0] == '[') return t.NameNoStart;
        CommandDocument.SplitAttributes(name, out _, out var hiddenHotkey, out var hiddenMark);
        if (hiddenHotkey != null || hiddenMark) return t.NameNoAttribute;

        if (secret && text.Length == 0) return t.TypeSecret;
        if (!secret && CleanText(text).Length == 0) return t.TypeCommand;

        group = group.Trim();
        if (group.IndexOfAny(new[] { '[', ']', '=', '@' }) >= 0) return t.GroupBadChars;
        if (group.StartsWith("#")) return t.GroupNoHash;

        if (hotkey is { } combo)
        {
            if (!combo.IsGlobal) return t.ShortcutNeedsModifier;
            if (searchHotkey is { } search && search.Equals(combo)) return string.Format(t.ShortcutOpensSearch, combo);
            var clash = others.FirstOrDefault(o => o.Hotkey is { } taken && taken.Equals(combo));
            if (clash != null) return string.Format(t.ShortcutUsedBy, combo, clash.Name);
        }
        return null;
    }

    /// <summary>
    /// The command as it is stored: one line (Enter is never typed, so line breaks become spaces), without
    /// leading spaces (the file format drops them). Trailing spaces stay: the cursor waits there.
    /// </summary>
    public static string CleanText(string text) => text.Replace("\r", "").Replace('\n', ' ').TrimStart();
}
