using System;
using System.Runtime.InteropServices;

namespace CmdOps;

/// <summary>Win32 constants and calls (user32.dll) that WinForms doesn't expose.</summary>
internal static class NativeMethods
{
    // ----- Keyboard input (SendInput) -----
    // The structs must match Windows' memory layout exactly, hence StructLayout.

    public const uint INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_KEYUP = 0x2;
    public const uint KEYEVENTF_UNICODE = 0x4; // wScan is a character, not a key: independent of keyboard layout
    public const ushort VK_CONTROL = 0x11;
    public const ushort VK_V = 0x56;

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    // Only here so the union has the size Windows expects (MOUSEINPUT is the largest member).
    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; INPUTUNION u;
        public static INPUT Key(ushort vk, ushort scan, uint flags)
        {
            var i = new INPUT { type = INPUT_KEYBOARD };
            i.u.ki.wVk = vk; i.u.ki.wScan = scan; i.u.ki.dwFlags = flags;
            return i;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint count, INPUT[] inputs, int size);

    public static void Send(params INPUT[] inputs)
        => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));

    // ----- Window -----

    // Extended window styles
    public const int WS_EX_NOACTIVATE = 0x08000000; // clicking the window doesn't activate it
    public const int WS_EX_TOOLWINDOW = 0x80;       // no taskbar button, not in Alt+Tab
    public const int WS_EX_TOPMOST = 0x8;           // always on top

    // Sent when the mouse is pressed on an inactive window; the answer decides whether it activates.
    public const int WM_MOUSEACTIVATE = 0x21;
    public const int MA_ACTIVATE = 1;
    public const int MA_NOACTIVATE = 3;

    // ----- Focus (used when the search box was clicked and focus has to go back) -----

    /// <summary>The window that currently receives keyboard input, in any app.</summary>
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    /// <summary>Brings a window to the front. Windows only allows it for the app that got the last input.</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>False once the window has been closed.</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(IntPtr hWnd);

    /// <summary>Frees an icon handle from Bitmap.GetHicon.</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder className, int maxCount);

    /// <summary>The window's class name, e.g. "Progman" for the desktop. Empty if it can't be read.</summary>
    public static string ClassNameOf(IntPtr hWnd)
    {
        var name = new System.Text.StringBuilder(256);
        return GetClassName(hWnd, name, name.Capacity) > 0 ? name.ToString() : "";
    }
}
