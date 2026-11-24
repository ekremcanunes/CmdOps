using System;
using Xunit;

namespace CmdOps.Tests;

public class FocusRulesTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Route_PanelNotForeground_IsDirect(bool targetExists)
        // Nobody touched the search box: focus is already in the terminal, type as before.
        => Assert.Equal(SendRoute.Direct, FocusRules.Route(panelIsForeground: false, targetExists));

    [Fact]
    public void Route_PanelForeground_ReturnsFocusFirst()
        => Assert.Equal(SendRoute.ReturnFocusFirst, FocusRules.Route(panelIsForeground: true, targetExists: true));

    [Fact]
    public void Route_TargetGone_IsNoTarget()
        // Typing now would go into the panel's own search box.
        => Assert.Equal(SendRoute.NoTarget, FocusRules.Route(panelIsForeground: true, targetExists: false));

    [Fact]
    public void FocusReturned_OnlyWhenForegroundIsTarget()
    {
        var target = new IntPtr(0x1234);
        Assert.True(FocusRules.FocusReturned(target, target));
        Assert.False(FocusRules.FocusReturned(new IntPtr(0x9999), target));
        Assert.False(FocusRules.FocusReturned(IntPtr.Zero, IntPtr.Zero));
    }
}
