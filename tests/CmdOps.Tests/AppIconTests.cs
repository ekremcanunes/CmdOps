using System;
using System.Drawing;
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

    // Explorer and shortcuts take their icon from inside the exe. Without one they show an empty page.
    [Fact]
    public void TheExe_CarriesTheSameIcon()
    {
        var exe = new Uri(typeof(AppIcon).Assembly.CodeBase).LocalPath;
        using var icon = Icon.ExtractAssociatedIcon(exe);
        using var actual = icon!.ToBitmap();
        using var expected = AppIcon.Draw(actual.Width);
        for (var x = 0; x < actual.Width; x++)
            for (var y = 0; y < actual.Height; y++)
                Assert.Equal(expected.GetPixel(x, y).ToArgb(), actual.GetPixel(x, y).ToArgb());
    }
}
