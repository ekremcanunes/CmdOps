using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace CmdOps.Tests;

public class ResultPagerTests
{
    static IReadOnlyList<CommandEntry> Commands(int count)
        => Enumerable.Range(1, count).Select(i => new CommandEntry("C" + i, "echo " + i)).ToList();

    static ResultPager Pager(int count)
    {
        var p = new ResultPager();
        p.SetResults(Commands(count));
        return p;
    }

    [Fact]
    public void Empty_HasOnePage_NoSelection()
    {
        var p = Pager(0);
        Assert.Equal(1, p.PageCount);
        Assert.Equal(-1, p.Selected);
        Assert.Equal(-1, p.SelectedOnPage);
        Assert.Null(p.SelectedEntry);
        Assert.Empty(p.CurrentPage);
        Assert.Equal("1 / 1", p.PageLabel);
    }

    [Fact]
    public void Ten_IsOnePage_ElevenIsTwo()
    {
        Assert.Equal(1, Pager(10).PageCount);
        Assert.Equal(2, Pager(11).PageCount);
    }

    [Fact]
    public void SetResults_ResetsToFirstPageAndFirstItem()
    {
        var p = Pager(25);
        p.ChangePage(2);
        p.SetResults(Commands(15));
        Assert.Equal(0, p.Page);
        Assert.Equal(0, p.Selected);
        Assert.Equal("C1", p.SelectedEntry!.Name);
    }

    [Fact]
    public void MoveSelection_CrossesIntoNextPage()
    {
        var p = Pager(15);
        for (var i = 0; i < 9; i++) p.MoveSelection(1);
        Assert.Equal(9, p.Selected);
        Assert.Equal(0, p.Page);

        p.MoveSelection(1);
        Assert.Equal(10, p.Selected);
        Assert.Equal(1, p.Page);
        Assert.Equal(0, p.SelectedOnPage);
        Assert.Equal("2 / 2", p.PageLabel);

        p.MoveSelection(-1);
        Assert.Equal(0, p.Page);
        Assert.Equal(9, p.SelectedOnPage);
    }

    [Fact]
    public void MoveSelection_StopsAtEnds()
    {
        var p = Pager(3);
        p.MoveSelection(-1);
        Assert.Equal(0, p.Selected);
        p.MoveSelection(1); p.MoveSelection(1); p.MoveSelection(1);
        Assert.Equal(2, p.Selected);
    }

    [Fact]
    public void ChangePage_SelectsFirstOfNewPage_StopsAtEnds()
    {
        var p = Pager(25);
        p.MoveSelection(3);
        p.ChangePage(1);
        Assert.Equal(1, p.Page);
        Assert.Equal(10, p.Selected);

        p.ChangePage(5);
        Assert.Equal(2, p.Page);
        Assert.Equal(20, p.Selected);

        p.ChangePage(-9);
        Assert.Equal(0, p.Page);
        Assert.Equal(0, p.Selected);
    }

    [Fact]
    public void CurrentPage_LastPageIsPartial()
    {
        var p = Pager(25);
        p.ChangePage(2);
        Assert.Equal(new[] { "C21", "C22", "C23", "C24", "C25" }, p.CurrentPage.Select(e => e.Name));
    }
}
