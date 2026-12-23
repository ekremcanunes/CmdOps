using System;
using System.Collections.Generic;
using System.Linq;

namespace CmdOps;

/// <summary>Full-text search over the command list.</summary>
public static class CommandSearch
{
    /// <summary>
    /// Every word of the query must appear in the button name, the description or the command (case-insensitive,
    /// independent of the Windows language). Commands whose name holds all the words come first;
    /// within each group the file order is kept. An empty query returns the whole list.
    /// </summary>
    public static IReadOnlyList<CommandEntry> Filter(IReadOnlyList<CommandEntry> all, string? query)
    {
        var words = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return all;

        var nameMatches = new List<CommandEntry>();
        var otherMatches = new List<CommandEntry>();
        foreach (var e in all)
        {
            if (words.All(w => Contains(e.Name, w))) nameMatches.Add(e);
            // A secret's text is never searched: it must not be guessable by trying searches.
            else if (words.All(w => Contains(e.Name, w) || Contains(e.Description, w) || (!e.IsSecret && Contains(e.Text, w))))
                otherMatches.Add(e);
        }
        nameMatches.AddRange(otherMatches);
        return nameMatches;
    }

    // Ordinal: under Turkish culture "LIST".ToLower() is "lıst", which would miss "list".
    // But OrdinalIgnoreCase only folds ASCII letters, so Turkish İ and ı are folded to i first:
    // "LİST" (CapsLock on a Turkish keyboard) finds "list", and "izin" finds "İzinler".
    internal static bool Contains(string text, string word)
        => FoldTurkishI(text).IndexOf(FoldTurkishI(word), StringComparison.OrdinalIgnoreCase) >= 0;

    static string FoldTurkishI(string s) => s.Replace('İ', 'i').Replace('ı', 'i');
}
