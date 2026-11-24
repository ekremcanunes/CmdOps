using System;
using System.Globalization;
using System.IO;
using Xunit;

namespace CmdOps.Tests;

public class SettingsTests
{
    static void AssertSettings(Settings s, SendMode mode, int delay, int width)
    {
        Assert.Equal(mode, s.Mode);
        Assert.Equal(delay, s.Delay);
        Assert.Equal(width, s.Width);
    }

    [Fact]
    public void Parse_Empty_ReturnsDefaults()
        => AssertSettings(Settings.Parse(""), SendMode.Type, 5, 280);

    [Fact]
    public void Parse_ReadsValues_IgnoresCaseAndComments()
        => AssertSettings(Settings.Parse("mode = paste  # note\nDELAY=15\n# Width = 999\nWidth = 320"),
            SendMode.Paste, 15, 320);

    [Fact]
    public void Parse_InvalidValues_FallBackPerField()
        => AssertSettings(Settings.Parse("Mode = Fast\nDelay = abc\nWidth = 10"), SendMode.Type, 5, 280);

    [Fact]
    public void Parse_NegativeDelay_FallsBack()
        => Assert.Equal(5, Settings.Parse("Delay = -3").Delay);

    [Fact]
    public void Parse_TurkishCulture_ReadsUppercaseKeys()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            Assert.Equal(300, Settings.Parse("WIDTH = 300").Width);
            Assert.Equal(SendMode.Paste, Settings.Parse("MODE = PASTE").Mode);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "CmdOpsTests-" + Guid.NewGuid().ToString("N"));
        AssertSettings(Settings.Load(dir), SendMode.Type, 5, 280);
    }
}
