using System;
using System.IO;
using System.Linq;
using Xunit;

namespace CmdOps.Tests;

public class PanelFormTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "CmdOpsTests-" + Guid.NewGuid().ToString("N"));

    public PanelFormTests() => Directory.CreateDirectory(dir);
    public void Dispose() => Directory.Delete(dir, recursive: true);

    void WriteCommands(params string[] lines)
        => File.WriteAllLines(Path.Combine(dir, CommandFile.UserFileName), lines);

    static string[] Numbered(int count, string text = "echo")
        => Enumerable.Range(1, count).Select(i => $"C{i} = {text} {i}").ToArray();

    PanelForm Form(int width = 280) => new(dir, new Settings(SendMode.Type, 5, width));

    // The longest status message the panel shows must be readable even at the narrowest allowed width.
    [Theory]
    [InlineData(240)]
    [InlineData(280)]
    public void ShowStatus_LongestMessage_IsFullyVisible(int width)
    {
        using var form = Form(width);
        form.ShowStatus("Cannot create commands.txt");
        Assert.True(form.StatusFits, "status text is cut off at Width = " + width);
    }

    [Fact]
    public void Header_TitleFitsAtMinimumWidth()
    {
        using var form = Form(240);
        Assert.True(form.TitleFits);
    }

    [Fact]
    public void Panel_SizeDoesNotDependOnCommandCount()
    {
        WriteCommands(Numbered(3));
        using var few = Form();
        WriteCommands(Numbered(30));
        using var many = Form();
        Assert.Equal(few.PanelPreferredSize, many.PanelPreferredSize);
    }

    [Fact]
    public void Pages_ShowTenPerPage()
    {
        WriteCommands(Numbered(25));
        using var form = Form();
        Assert.Equal("1 / 3", form.PageLabelText);
        Assert.Equal(Enumerable.Range(1, 10).Select(i => "C" + i), form.VisibleCommandNames);
    }

    [Fact]
    public void Search_FiltersAndResetsPage()
    {
        WriteCommands(Numbered(25).Concat(new[] { "Follow logs = docker logs -f" }).ToArray());
        using var form = Form();
        form.SetSearchText("docker log");
        Assert.Equal("1 / 1", form.PageLabelText);
        Assert.Equal(new[] { "Follow logs" }, form.VisibleCommandNames);
    }

    [Fact]
    public void Reload_KeepsSearch()
    {
        WriteCommands(Numbered(2, "docker logs"));
        using var form = Form();
        form.SetSearchText("docker log");
        Assert.Equal("1 / 1", form.PageLabelText);

        WriteCommands(Numbered(12, "docker logs"));
        form.Reload();
        Assert.Equal("1 / 2", form.PageLabelText);
    }
}
