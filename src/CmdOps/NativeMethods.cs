namespace CmdOps;

/// <summary>Win32 constants and calls (user32.dll) that WinForms doesn't expose.</summary>
internal static class NativeMethods
{
    // Extended window styles
    public const int WS_EX_NOACTIVATE = 0x08000000; // clicking the window doesn't activate it
    public const int WS_EX_TOOLWINDOW = 0x80;       // no taskbar button, not in Alt+Tab
    public const int WS_EX_TOPMOST = 0x8;           // always on top

    // Sent when the mouse is pressed on an inactive window; the answer decides whether it activates.
    public const int WM_MOUSEACTIVATE = 0x21;
    public const int MA_NOACTIVATE = 3;
}
