using System.Windows.Forms;

namespace CmdOps;

public enum SearchKeyAction { None, Up, Down, PageUp, PageDown, Send, Clear }

/// <summary>What a key does in the search box, and on which edge of the key press.</summary>
public static class SearchKeys
{
    /// <summary>
    /// Navigation acts on key-down (so it repeats while held). Enter and Esc act on key-up: they hand focus
    /// back to the target window, and by key-up the key is released, so neither it nor its autorepeat can
    /// reach the terminal. That keeps "Enter is never pressed" true even when Enter is held a bit long.
    /// </summary>
    public static SearchKeyAction Map(Keys key, bool keyUp) => (key, keyUp) switch
    {
        (Keys.Up, false) => SearchKeyAction.Up,
        (Keys.Down, false) => SearchKeyAction.Down,
        (Keys.PageUp, false) => SearchKeyAction.PageUp,
        (Keys.PageDown, false) => SearchKeyAction.PageDown,
        (Keys.Enter, true) => SearchKeyAction.Send,
        (Keys.Escape, true) => SearchKeyAction.Clear,
        _ => SearchKeyAction.None,
    };

    /// <summary>Keys the search box must not handle itself (Enter and Esc would "ding", arrows would move the caret).</summary>
    public static bool IsOurs(Keys key)
        => key is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Enter or Keys.Escape;
}
