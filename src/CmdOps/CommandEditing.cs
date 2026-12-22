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
    public static string? Validate(string name, string text, string group, KeyCombo? hotkey,
        IReadOnlyList<CommandEntry> others, KeyCombo? searchHotkey)
    {
        name = name.Trim();
        if (name.Length == 0) return "Give the command a name";
        if (name.Contains("=")) return "The name can't contain =";
        if (name[0] == '#' || name[0] == '[') return "The name can't start with # or [";
        CommandDocument.SplitHotkey(name, out _, out var hidden);
        if (hidden != null) return "The name can't end with | and a shortcut";

        if (CleanText(text).Length == 0) return "Type the command to send";

        group = group.Trim();
        if (group.IndexOfAny(new[] { '[', ']', '=', '@' }) >= 0) return "The group can't contain [ ] = or @";
        if (group.StartsWith("#")) return "The group can't start with #";

        if (hotkey is { } combo)
        {
            if (!combo.IsGlobal) return "A shortcut needs Ctrl, Alt or Win";
            if (searchHotkey is { } search && search.Equals(combo)) return combo + " already opens the search box";
            var clash = others.FirstOrDefault(o => o.Hotkey is { } taken && taken.Equals(combo));
            if (clash != null) return combo + " is already used by " + clash.Name;
        }
        return null;
    }

    /// <summary>
    /// The command as it is stored: one line (Enter is never typed, so line breaks become spaces), without
    /// leading spaces (the file format drops them). Trailing spaces stay: the cursor waits there.
    /// </summary>
    public static string CleanText(string text) => text.Replace("\r", "").Replace('\n', ' ').TrimStart();
}
