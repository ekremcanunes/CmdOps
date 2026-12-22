using System.Collections.Generic;

namespace CmdOps;

/// <summary>
/// The warnings the panel shows in its header. They are all here so a test can check that the longest
/// one still fits at the narrowest panel width.
/// </summary>
public static class Messages
{
    public const string NoTarget = "No target window";
    public const string FocusNotReturned = "Focus not returned";
    public const string ClipboardBusy = "Clipboard busy";
    public const string CannotCreate = "Cannot create commands.txt";
    public const string CannotSave = "Cannot save commands.txt";
    public const string Stopped = "Stopped";
    public const string WindowChanged = "Window changed: typing stopped";
    public const string Blocked = "Blocked: is the window running as admin?";
    public const string AdminWindow = "Can't type into an administrator window";
    public const string KeysHeld = "Release Ctrl, Alt and Shift first";

    public static string CannotType(char c)
        => "Keys mode can't type " + (char.IsControl(c) || char.IsSurrogate(c) ? "U+" + ((int)c).ToString("X4") : "'" + c + "'");

    public static string ShortcutInUse(string combo) => "Shortcut in use: " + combo;

    public static IEnumerable<string> All => new[]
    {
        NoTarget, FocusNotReturned, ClipboardBusy, CannotCreate, CannotSave, Stopped, WindowChanged, Blocked,
        AdminWindow, KeysHeld, CannotType('ş'), ShortcutInUse("Ctrl+Alt+Shift+PageDown"),
    };
}
