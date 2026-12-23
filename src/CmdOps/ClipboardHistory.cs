using System;
using System.Collections.Generic;
using System.Linq;

namespace CmdOps;

/// <summary>
/// The last texts that were copied, newest first. Kept in memory only: nothing is written to disk, and
/// closing the app or turning the history off forgets everything.
/// </summary>
public sealed class ClipboardHistory
{
    public const int Capacity = 20;

    /// <summary>Longer texts are left out: they are documents, not something to type into a terminal.</summary>
    public const int MaxLength = 10000;

    /// <summary>The group its entries carry. Starts with a character that can't be in a real group name.</summary>
    public const string Group = "\0clipboard";

    const int PreviewLength = 200;

    readonly List<CommandEntry> items = new();

    public IReadOnlyList<CommandEntry> Items => items;

    /// <summary>Puts the text at the top. A text that was already in the list moves there instead of appearing twice.</summary>
    public bool Add(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text!.Length > MaxLength) return false;
        items.RemoveAll(i => i.Text == text);
        items.Insert(0, new CommandEntry(Preview(text), text, Group));
        if (items.Count > Capacity) items.RemoveRange(Capacity, items.Count - Capacity);
        return true;
    }

    public void Remove(CommandEntry entry) => items.Remove(entry);
    public void Clear() => items.Clear();

    public static bool Owns(CommandEntry entry) => entry.Group == Group;

    static IEnumerable<string> Lines(string text)
        => text.Split('\r', '\n').Where(l => l.Trim().Length > 0);

    /// <summary>How many lines of the text have something on them.</summary>
    public static int LineCount(string text) => Lines(text).Count();

    /// <summary>One line for the button: ⏎ shows where a line ended, runs of spaces and tabs become one space.</summary>
    static string Preview(string text)
    {
        var line = string.Join(" ⏎ ", Lines(text).Select(l =>
            string.Join(" ", l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
        return line.Length <= PreviewLength ? line : line.Substring(0, PreviewLength) + "…";
    }
}
