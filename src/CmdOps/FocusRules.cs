using System;

namespace CmdOps;

public enum SendRoute
{
    /// <summary>The panel isn't active: the target already has focus, type right away.</summary>
    Direct,
    /// <summary>The panel is active (the search box was used): give focus back to the target, then type.</summary>
    ReturnFocusFirst,
    /// <summary>The panel is active but the target window is gone: type nothing.</summary>
    NoTarget,
}

/// <summary>
/// When it is safe to type. The rule behind both: text is only ever sent while the target window
/// is the foreground window, never into the panel itself or some other window.
/// </summary>
public static class FocusRules
{
    public static SendRoute Route(bool panelIsForeground, bool targetExists)
        => !panelIsForeground ? SendRoute.Direct
         : targetExists ? SendRoute.ReturnFocusFirst
         : SendRoute.NoTarget;

    /// <summary>After handing focus back: did the target really become the foreground window?</summary>
    public static bool FocusReturned(IntPtr foreground, IntPtr target)
        => target != IntPtr.Zero && foreground == target;
}
