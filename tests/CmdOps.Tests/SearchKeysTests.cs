using System.Windows.Forms;
using Xunit;

namespace CmdOps.Tests;

public class SearchKeysTests
{
    // Enter and Esc hand focus back to the target window. Acting on key-up means the key is already
    // released by then, so neither it nor its autorepeat can reach the terminal.
    [Theory]
    [InlineData(Keys.Enter, SearchKeyAction.Send)]
    [InlineData(Keys.Escape, SearchKeyAction.Clear)]
    public void FocusMovingKeys_ActOnKeyUpOnly(Keys key, SearchKeyAction action)
    {
        Assert.Equal(SearchKeyAction.None, SearchKeys.Map(key, keyUp: false));
        Assert.Equal(action, SearchKeys.Map(key, keyUp: true));
    }

    // Navigation stays in the panel, so it acts on key-down and repeats while held.
    [Theory]
    [InlineData(Keys.Up, SearchKeyAction.Up)]
    [InlineData(Keys.Down, SearchKeyAction.Down)]
    [InlineData(Keys.PageUp, SearchKeyAction.PageUp)]
    [InlineData(Keys.PageDown, SearchKeyAction.PageDown)]
    public void NavigationKeys_ActOnKeyDown(Keys key, SearchKeyAction action)
    {
        Assert.Equal(action, SearchKeys.Map(key, keyUp: false));
        Assert.Equal(SearchKeyAction.None, SearchKeys.Map(key, keyUp: true));
    }

    [Theory]
    [InlineData(Keys.Left)]
    [InlineData(Keys.A)]
    public void OtherKeys_StayInTheSearchBox(Keys key)
    {
        Assert.Equal(SearchKeyAction.None, SearchKeys.Map(key, keyUp: false));
        Assert.Equal(SearchKeyAction.None, SearchKeys.Map(key, keyUp: true));
    }
}
