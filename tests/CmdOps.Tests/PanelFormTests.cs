using System;
using System.IO;
using Xunit;

namespace CmdOps.Tests;

public class PanelFormTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "CmdOpsTests-" + Guid.NewGuid().ToString("N"));

    public PanelFormTests() => Directory.CreateDirectory(dir);
    public void Dispose() => Directory.Delete(dir, recursive: true);

    // The longest status message the panel shows must be readable even at the narrowest allowed width.
    [Theory]
    [InlineData(240)]
    [InlineData(280)]
    public void ShowStatus_LongestMessage_IsFullyVisible(int width)
    {
        using var form = new PanelForm(dir, new Settings(SendMode.Type, 5, width));
        form.ShowStatus("Cannot create commands.txt");
        Assert.True(form.StatusFits, "status text is cut off at Width = " + width);
    }
}
