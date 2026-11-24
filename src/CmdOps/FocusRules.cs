using System;

namespace CmdOps;

public enum SendRoute
{
    /// <summary>The panel isn't active: the window in front already has focus, type right away.</summary>
    Direct,
    /// <summary>The panel is active (the search box was used): give focus back to the target, then type.</summary>
    ReturnFocusFirst,
    /// <summary>There is nowhere sensible to type (target gone, or only the desktop / taskbar): type nothing.</summary>
    NoTarget,
}

/// <summary>
/// When it is safe to type. The rule behind both: text is only ever sent while the target window
/// is the foreground window, never into the panel itself or some other window.
/// </summary>
public static class FocusRules
{
    /// <param name="panelIsForeground">The search box was used, so the panel has focus.</param>
    /// <param name="targetUsable">The remembered target still exists and isn't the desktop or taskbar.</param>
    /// <param name="foregroundUsable">The window in front isn't the desktop or taskbar.</param>
    public static SendRoute Route(bool panelIsForeground, bool targetUsable, bool foregroundUsable)
        => !panelIsForeground ? (foregroundUsable ? SendRoute.Direct : SendRoute.NoTarget)
         : targetUsable ? SendRoute.ReturnFocusFirst
         : SendRoute.NoTarget;

    /// <summary>
    /// The desktop (Progman, and WorkerW behind the wallpaper) and the taskbars are never a place to type:
    /// letters select desktop icons, and a space on the taskbar presses the Start button.
    /// </summary>
    public static bool IsShellWindow(string className)
        => className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    /// <summary>
    /// The only click that may activate the panel: on the search box itself, not on the warning that can
    /// cover it, and not while a command is still being sent (its remaining keys would land in the box).
    /// </summary>
    public static bool ShouldActivate(bool overSearchBox, bool warningShowing, bool busy)
        => overSearchBox && !warningShowing && !busy;

    /// <summary>
    /// Who gets the commands after a search-box click: the window that had focus. If the panel already had
    /// it, keep the previous target. If nothing had focus, there is no target (never fall back to an old one).
    /// </summary>
    public static IntPtr TargetAfterClick(IntPtr foreground, IntPtr panel, IntPtr current)
        => foreground == panel ? current : foreground;

    /// <summary>After handing focus back: did the target really become the foreground window?</summary>
    public static bool FocusReturned(IntPtr foreground, IntPtr target)
        => target != IntPtr.Zero && foreground == target;
}
