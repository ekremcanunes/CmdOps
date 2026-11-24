using System;
using Xunit;

namespace CmdOps.Tests;

public class FocusRulesTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Route_PanelNotForeground_IsDirect(bool targetUsable)
        // Nobody touched the search box: focus is already in the terminal, type as before.
        => Assert.Equal(SendRoute.Direct, FocusRules.Route(panelIsForeground: false, targetUsable, foregroundUsable: true));

    [Fact]
    public void Route_PanelNotForeground_DesktopInFront_IsNoTarget()
        // The desktop or taskbar has focus: letters would select icons, a space would press Start.
        => Assert.Equal(SendRoute.NoTarget, FocusRules.Route(panelIsForeground: false, targetUsable: true, foregroundUsable: false));

    [Fact]
    public void Route_PanelForeground_ReturnsFocusFirst()
        => Assert.Equal(SendRoute.ReturnFocusFirst, FocusRules.Route(panelIsForeground: true, targetUsable: true, foregroundUsable: false));

    [Fact]
    public void Route_TargetGone_IsNoTarget()
        // Typing now would go into the panel's own search box.
        => Assert.Equal(SendRoute.NoTarget, FocusRules.Route(panelIsForeground: true, targetUsable: false, foregroundUsable: false));

    // Never a place to type into: the desktop (and its wallpaper layer) and the taskbars.
    [Theory]
    [InlineData("Progman", true)]
    [InlineData("WorkerW", true)]
    [InlineData("Shell_TrayWnd", true)]
    [InlineData("Shell_SecondaryTrayWnd", true)]
    [InlineData("Notepad", false)]
    [InlineData("CASCADIA_HOSTING_WINDOW_CLASS", false)] // Windows Terminal
    [InlineData("progman", false)]                       // class names are matched exactly
    [InlineData("", false)]
    public void IsShellWindow_DesktopAndTaskbarOnly(string className, bool expected)
        => Assert.Equal(expected, FocusRules.IsShellWindow(className));

    // The panel may only take focus for a real click on the search box, while idle and with no warning over it.
    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, false)] // anywhere else on the panel
    [InlineData(true, true, false, false)]   // the warning covers the search box: the click is for the warning
    [InlineData(true, false, true, false)]   // still typing: the rest would land in the search box
    public void ShouldActivate_OnlyForSearchBox_WhenIdleAndNoWarning(bool overSearchBox, bool warningShowing, bool busy, bool expected)
        => Assert.Equal(expected, FocusRules.ShouldActivate(overSearchBox, warningShowing, busy));

    [Fact]
    public void TargetAfterClick_OtherWindow_BecomesTarget()
        => Assert.Equal(new IntPtr(2), FocusRules.TargetAfterClick(foreground: new IntPtr(2), panel: new IntPtr(1), current: new IntPtr(3)));

    [Fact]
    public void TargetAfterClick_PanelAlreadyActive_KeepsTarget()
        => Assert.Equal(new IntPtr(3), FocusRules.TargetAfterClick(foreground: new IntPtr(1), panel: new IntPtr(1), current: new IntPtr(3)));

    [Fact]
    public void TargetAfterClick_NoForegroundWindow_ClearsTarget()
        // Keeping the old target could type into a window the user left long ago.
        => Assert.Equal(IntPtr.Zero, FocusRules.TargetAfterClick(foreground: IntPtr.Zero, panel: new IntPtr(1), current: new IntPtr(3)));

    [Fact]
    public void FocusReturned_OnlyWhenForegroundIsTarget()
    {
        var target = new IntPtr(0x1234);
        Assert.True(FocusRules.FocusReturned(target, target));
        Assert.False(FocusRules.FocusReturned(new IntPtr(0x9999), target));
        Assert.False(FocusRules.FocusReturned(IntPtr.Zero, IntPtr.Zero));
    }
}
