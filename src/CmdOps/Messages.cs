using System.Collections.Generic;

namespace CmdOps;

/// <summary>
/// The warnings the panel shows in its header, in the current language. They are all here so a test can
/// check that the longest one still fits at the narrowest panel width, in every language.
/// </summary>
public static class Messages
{
    public static string NoTarget => Lang.T.NoTarget;
    public static string FocusNotReturned => Lang.T.FocusNotReturned;
    public static string ClipboardBusy => Lang.T.ClipboardBusy;
    public static string CannotCreate => Lang.T.CannotCreate;
    public static string CannotSave => Lang.T.CannotSave;
    public static string Stopped => Lang.T.Stopped;
    public static string WindowChanged => Lang.T.WindowChanged;
    public static string Blocked => Lang.T.Blocked;
    public static string AdminWindow => Lang.T.AdminWindow;
    public static string KeysHeld => Lang.T.KeysHeld;
    public static string CannotUnlock => Lang.T.CannotUnlock;

    /// <summary>Like CannotType, without naming the character: it is part of a password.</summary>
    public static string CannotTypeSecret => Lang.T.CannotTypeSecret;

    public static string CannotType(char c) => CannotType(Lang.T, c);
    public static string ShortcutInUse(string combo) => string.Format(Lang.T.ShortcutInUse, combo);

    static string CannotType(Texts t, char c)
        => string.Format(t.CannotType, char.IsControl(c) || char.IsSurrogate(c) ? "U+" + ((int)c).ToString("X4") : "'" + c + "'");

    public static IEnumerable<string> All => AllIn(Lang.T);

    /// <summary>Every warning, with the longest values a placeholder can take.</summary>
    public static IEnumerable<string> AllIn(Texts t) => new[]
    {
        t.NoTarget, t.FocusNotReturned, t.ClipboardBusy, t.CannotCreate, t.CannotSave, t.Stopped, t.WindowChanged,
        t.Blocked, t.AdminWindow, t.KeysHeld, t.CannotUnlock, t.CannotTypeSecret, CannotType(t, 'ş'),
        string.Format(t.ShortcutInUse, "Ctrl+Alt+Shift+PageDown"),
    };
}
