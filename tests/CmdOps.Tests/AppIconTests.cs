using Xunit;

namespace CmdOps.Tests;

public class AppIconTests
{
    // The tray asks for the small-icon size, which grows with display scaling (16, 20, 24, 32 px).
    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    public void Create_HasRequestedSize(int size)
    {
        using var icon = AppIcon.Create(size);
        Assert.Equal(size, icon.Width);
        Assert.Equal(size, icon.Height);
    }

    [Fact]
    public void Create_DrawsSomething()
    {
        // Not a blank square: the three lines are lighter than the background.
        using var icon = AppIcon.Create(16);
        using var bmp = icon.ToBitmap();
        var background = bmp.GetPixel(1, 8).GetBrightness();
        var line = bmp.GetPixel(8, 4).GetBrightness();
        Assert.True(line > background + 0.3f, $"line {line} vs background {background}");
    }
}
