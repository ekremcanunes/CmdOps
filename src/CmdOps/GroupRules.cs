using System.Collections.Generic;
using System.Linq;

namespace CmdOps;

/// <summary>Which group goes with the window in front.</summary>
public static class GroupRules
{
    /// <summary>
    /// The first group (in file order) with a rule that appears in the window's title or program name.
    /// Null when no rule matches: the panel then keeps the group it shows.
    /// </summary>
    public static string? Pick(IReadOnlyList<CommandGroup> groups, string windowTitle, string processName)
        => groups.FirstOrDefault(g => g.Match.Any(m =>
               CommandSearch.Contains(windowTitle, m) || CommandSearch.Contains(processName, m)))?.Name;
}
