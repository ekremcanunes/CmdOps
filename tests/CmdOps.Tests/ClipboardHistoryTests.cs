using System;
using System.IO;
using System.Linq;
using Xunit;

namespace CmdOps.Tests;

public class ClipboardHistoryTests
{
    [Fact]
    public void Add_NewestFirst_AndTheSameTextOnlyOnce()
    {
        var h = new ClipboardHistory();
        foreach (var text in new[] { "a", "b", "c", "a" }) Assert.True(h.Add(text));
        Assert.Equal(new[] { "a", "c", "b" }, h.Items.Select(i => i.Text));
    }

    [Fact]
    public void Add_ForgetsTheOldestWhenFull()
    {
        var h = new ClipboardHistory();
        for (var i = 1; i <= ClipboardHistory.Capacity + 3; i++) h.Add("t" + i);
        Assert.Equal(ClipboardHistory.Capacity, h.Items.Count);
        Assert.Equal("t23", h.Items[0].Text);
        Assert.Equal("t4", h.Items[h.Items.Count - 1].Text);
    }

    [Fact]
    public void Add_SkipsBlankAndVeryLongTexts()
    {
        var h = new ClipboardHistory();
        Assert.False(h.Add(null));
        Assert.False(h.Add(" \r\n\t"));
        Assert.False(h.Add(new string('x', ClipboardHistory.MaxLength + 1)));
        Assert.Empty(h.Items);
    }

    [Fact]
    public void Add_KeepsTheTextExactly_AndShowsItOnOneLine()
    {
        var h = new ClipboardHistory();
        h.Add("  one\r\n\ttwo  three ");
        Assert.Equal("  one\r\n\ttwo  three ", h.Items[0].Text);
        Assert.Equal("one ⏎ two three", h.Items[0].Name);
        Assert.Equal(2, ClipboardHistory.LineCount("a\r\n\r\n b\n"));
    }

    [Theory]
    [InlineData(240, 1f)]
    [InlineData(280, 1.25f)]
    [InlineData(280, 2f)]
    public void Panel_CopiedTextsTakeTheWholeWidth_FivePerPage(int width, float scale)
    {
        using var dir = new TempDir();
        dir.Write(CommandFile.UserFileName, "Disk = df -h\r\n");
        using var form = new PanelForm(dir.Path, new Settings(SendMode.Type, 5, width), scale);
        var command = form.Places().Single(p => p.Key == "tile Disk").Value;
        form.SetClipboardHistory(true);
        form.SelectGroup(ClipboardHistory.Group);
        for (var i = 0; i < 12; i++) form.AddCopied("copy " + i);

        Assert.Equal("1 / 3", form.PageLabelText);
        Assert.Equal(5, form.VisibleCommandNames.Length);
        var places = form.Places().ToList();
        var client = new System.Drawing.Rectangle(System.Drawing.Point.Empty, form.PanelPreferredSize);
        foreach (var tile in places.Where(p => p.Key.StartsWith("tile") || p.Key == "clear"))
        {
            Assert.True(client.Contains(tile.Value));
            if (tile.Key != "clear") Assert.True(tile.Value.Width >= 2 * command.Width);
            Assert.DoesNotContain(places, p => p.Key != tile.Key && p.Value.IntersectsWith(tile.Value));
        }

        form.SelectGroup("");
        Assert.Equal(command, form.Places().Single(p => p.Key == "tile Disk").Value); // and back to two columns
    }

    // ----- On the panel -----

    static PanelForm Form(TempDir dir) => new(dir.Path, Settings.Default, 1f);

    [Fact]
    public void Panel_WhenOff_SaysHowToTurnItOn()
    {
        using var dir = new TempDir();
        using var form = Form(dir);
        form.SelectGroup(ClipboardHistory.Group);
        Assert.False(form.ClipboardHistoryOn);
        Assert.Equal(Lang.T.ClipOff, form.EmptyText);
        form.SetClipboardHistory(true);
        Assert.Equal(Lang.T.ClipEmpty, form.EmptyText);
    }

    [Fact]
    public void Panel_CopiedTextsStayOnTheirOwnTab()
    {
        using var dir = new TempDir();
        dir.Write(CommandFile.UserFileName, "Disk = df -h\r\n");
        using var form = Form(dir);
        form.SetClipboardHistory(true);
        form.AddCopied("copied secret");

        Assert.Equal(new[] { "Disk" }, form.VisibleCommandNames);
        form.SetSearchText("copied");
        Assert.Empty(form.VisibleCommandNames); // a search among the commands doesn't show it either

        form.SetSearchText("");
        form.SelectGroup(ClipboardHistory.Group);
        Assert.Equal(new[] { "copied secret" }, form.VisibleCommandNames);
        form.SetSearchText("disk");
        Assert.Empty(form.VisibleCommandNames);
        Assert.Equal(Lang.T.ClipNoMatches, form.EmptyText);
    }

    [Fact]
    public void Panel_TurningItOff_ForgetsEverything()
    {
        using var dir = new TempDir();
        using var form = Form(dir);
        form.SelectGroup(ClipboardHistory.Group);
        form.SetClipboardHistory(true);
        form.AddCopied("x");
        form.SetClipboardHistory(false);
        form.SetClipboardHistory(true);
        Assert.Empty(form.VisibleCommandNames);
    }

    [Fact]
    public void Panel_ClearEmptiesTheList_AndTheHistoryStaysOn()
    {
        using var dir = new TempDir();
        using var form = Form(dir);
        Assert.DoesNotContain(form.Places(), p => p.Key == "clear"); // only on its own tab
        form.SelectGroup(ClipboardHistory.Group);
        form.SetClipboardHistory(true);
        Assert.Contains(form.Places(), p => p.Key == "clear");
        Assert.False(form.ClearButtonEnabled);

        form.AddCopied("x");
        Assert.True(form.ClearButtonEnabled);
        form.ClearCopied();
        Assert.Empty(form.VisibleCommandNames);
        Assert.False(form.ClearButtonEnabled);
        Assert.True(form.ClipboardHistoryOn);
    }

    [Fact]
    public void Panel_ReloadStaysOnTheClipboardTab()
    {
        using var dir = new TempDir();
        using var form = Form(dir);
        form.SetClipboardHistory(true);
        form.SelectGroup(ClipboardHistory.Group);
        form.AddCopied("x");
        form.Reload();
        Assert.Equal(new[] { "x" }, form.VisibleCommandNames);
    }

    [Fact]
    public void State_RemembersOnlyTheSwitch()
    {
        Assert.True(PanelState.Parse("").ClipboardHistory); // on in a fresh copy
        foreach (var on in new[] { true, false })
            Assert.Equal(on, PanelState.Parse(new PanelState { ClipboardHistory = on }.Format()).ClipboardHistory);
    }

    [Fact]
    public void Editor_KeepsACopiedText_AsANewCommand()
    {
        using var dir = new TempDir();
        using var editor = new CommandEditorForm(dir.Path, null, () => { }, 1f);
        editor.StartNew(null, "", "docker ps\r\n");
        Assert.Equal("docker ps ", editor.CommandText);
        Assert.Equal("", editor.NameText);
    }
}
