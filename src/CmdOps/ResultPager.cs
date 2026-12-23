using System;
using System.Collections.Generic;
using System.Linq;

namespace CmdOps;

/// <summary>
/// Splits search results into pages of 10 and tracks the selected one. The page always follows the
/// selection (page = selected / 10), so the two can never disagree.
/// </summary>
public sealed class ResultPager
{
    public const int PageSize = 10;

    /// <summary>How many fit on a page now: fewer when each takes a whole row. Set before SetResults.</summary>
    public int PerPage { get; set; } = PageSize;

    IReadOnlyList<CommandEntry> results = Array.Empty<CommandEntry>();

    /// <summary>Index of the selected result in the whole list, or -1 when there are no results.</summary>
    public int Selected { get; private set; } = -1;

    public int Page => Selected < 0 ? 0 : Selected / PerPage;
    public int PageCount => Math.Max(1, (results.Count + PerPage - 1) / PerPage);
    public int SelectedOnPage => Selected < 0 ? -1 : Selected % PerPage;
    public CommandEntry? SelectedEntry => Selected < 0 ? null : results[Selected];
    public IReadOnlyList<CommandEntry> CurrentPage => results.Skip(Page * PerPage).Take(PerPage).ToList();
    public string PageLabel => $"{Page + 1} / {PageCount}";

    /// <summary>New results: back to the first page, first result selected.</summary>
    public void SetResults(IReadOnlyList<CommandEntry> newResults)
    {
        results = newResults;
        Selected = results.Count > 0 ? 0 : -1;
    }

    /// <summary>Moves the selection; crossing a page edge turns the page. Stops at both ends.</summary>
    public void MoveSelection(int delta)
    {
        if (results.Count == 0) return;
        Selected = Clamp(Selected + delta, 0, results.Count - 1);
    }

    /// <summary>Turns pages and selects the first result there. Stops at both ends.</summary>
    public void ChangePage(int delta)
    {
        if (results.Count == 0) return;
        Selected = Clamp(Page + delta, 0, PageCount - 1) * PerPage;
    }

    static int Clamp(int value, int min, int max) => Math.Min(Math.Max(value, min), max);
}
