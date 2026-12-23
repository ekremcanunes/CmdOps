using System;
using System.Runtime.InteropServices;
using System.Text;

namespace CmdOps;

/// <summary>Win32 constants and calls that WinForms doesn't expose.</summary>
internal static class NativeMethods
{
    // ----- Keyboard input (SendInput) -----
    // The structs must match Windows' memory layout exactly, hence StructLayout.

    public const uint INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_EXTENDEDKEY = 0x1; // the key is on the "grey" cluster (arrows, Insert, right Alt)
    public const uint KEYEVENTF_KEYUP = 0x2;
    public const uint KEYEVENTF_UNICODE = 0x4;     // wScan is a character, not a key: independent of keyboard layout
    public const uint KEYEVENTF_SCANCODE = 0x8;    // wScan is a physical key position; wVk is ignored

    public const ushort VK_LBUTTON = 0x01, VK_RBUTTON = 0x02;
    public const ushort VK_SHIFT = 0x10;
    public const ushort VK_CONTROL = 0x11;
    public const ushort VK_MENU = 0x12; // Alt
    public const ushort VK_SPACE = 0x20;
    public const ushort VK_LEFT = 0x25;
    public const ushort VK_LWIN = 0x5B;
    public const ushort VK_RWIN = 0x5C;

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

    /// <summary>Returns how many of the events Windows accepted. Fewer than sent means it was blocked.</summary>
    public static int Send(INPUT[] inputs)
        => (int)SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));

    /// <summary>The high bit is set while the key is physically held down.</summary>
    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vk);

    // ----- Keyboard layouts (Keys mode) -----

    public const uint MAPVK_VK_TO_VSC = 0;

    [DllImport("user32.dll")]
    public static extern uint MapVirtualKey(uint code, uint mapType);

    [DllImport("user32.dll")]
    public static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr layout);

    /// <summary>Low byte: the key. High byte: 1 = Shift, 2 = Ctrl, 4 = Alt. -1 when the layout has no such key.</summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern short VkKeyScanEx(char ch, IntPtr layout);

    [DllImport("user32.dll")]
    public static extern IntPtr GetKeyboardLayout(uint threadId);

    [DllImport("user32.dll")]
    public static extern int GetKeyboardLayoutList(int count, [Out] IntPtr[]? list);

    /// <summary>Negative when the key is a dead key (an accent waiting for its letter).</summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int ToUnicodeEx(uint vk, uint scan, byte[] keyState, [Out] StringBuilder buffer, int size, uint flags, IntPtr layout);

    /// <summary>The layout the window's own thread types with. Falls back to ours when it can't be read.</summary>
    public static IntPtr LayoutOfWindow(IntPtr window)
    {
        var layout = GetKeyboardLayout(GetWindowThreadProcessId(window, out _));
        return layout != IntPtr.Zero ? layout : GetKeyboardLayout(0);
    }

    // ----- Global hotkeys (RegisterHotKey: Windows tells us about these combinations only, no keyboard hook) -----

    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    // ----- Window -----

    // Extended window styles
    public const int WS_EX_NOACTIVATE = 0x08000000; // clicking the window doesn't activate it
    public const int WS_EX_TOOLWINDOW = 0x80;       // no taskbar button, not in Alt+Tab
    public const int WS_EX_TOPMOST = 0x8;           // always on top

    // Sent when the mouse is pressed on an inactive window; the answer decides whether it activates.
    public const int WM_MOUSEACTIVATE = 0x21;
    public const int MA_ACTIVATE = 1;
    public const int MA_NOACTIVATE = 3;

    /// <summary>Greyed hint text in an empty text box.</summary>
    public const int EM_SETCUEBANNER = 0x1501;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

    // ----- Display scaling -----

    /// <summary>The window moved to a monitor with another scale. wParam: the new DPI, lParam: the suggested bounds.</summary>
    public const int WM_DPICHANGED = 0x02E0;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(IntPtr hWnd);

    /// <summary>The DPI of the monitor the window is on (96 = 100%).</summary>
    public static int DpiOf(IntPtr hWnd)
    {
        try
        {
            var dpi = (int)GetDpiForWindow(hWnd);
            return dpi > 0 ? dpi : 96;
        }
        catch (EntryPointNotFoundException) { return 96; } // before Windows 10 1607
    }

    // ----- Window frame (rounded corners and dark title bar, Windows 11; ignored where unsupported) -----

    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const int DWMWA_BORDER_COLOR = 34;
    public const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);

    public static bool SetFrameAttribute(IntPtr hWnd, int attribute, int value)
    {
        try { return DwmSetWindowAttribute(hWnd, attribute, ref value, sizeof(int)) == 0; }
        catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { return false; }
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hWnd, string? appName, string? idList);

    /// <summary>Dark scroll bars for a list in a dark window (Windows 10 1809 and later; ignored before).</summary>
    public static void UseDarkScrollBars(IntPtr hWnd)
    {
        try { SetWindowTheme(hWnd, "DarkMode_Explorer", null); }
        catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { }
    }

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

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    /// <summary>Frees an icon handle from Bitmap.GetHicon.</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

    /// <summary>The window's class name, e.g. "Progman" for the desktop. Empty if it can't be read.</summary>
    public static string ClassNameOf(IntPtr hWnd)
    {
        var name = new StringBuilder(256);
        return GetClassName(hWnd, name, name.Capacity) > 0 ? name.ToString() : "";
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    /// <summary>The window's title bar text. Reading another app's title never waits for that app.</summary>
    public static string TitleOf(IntPtr hWnd)
    {
        var text = new StringBuilder(512);
        return GetWindowText(hWnd, text, text.Capacity) > 0 ? text.ToString() : "";
    }

    // ----- Is the window's process running as administrator? (Windows drops our input to those) -----

    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    const uint TOKEN_QUERY = 0x8;
    const int TokenElevation = 20;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);

    static bool? IsElevated(IntPtr process)
    {
        if (!OpenProcessToken(process, TOKEN_QUERY, out var token)) return null;
        try { return GetTokenInformation(token, TokenElevation, out var elevated, sizeof(int), out _) ? elevated != 0 : null; }
        finally { CloseHandle(token); }
    }

    /// <summary>True or false when Windows lets us find out, null when it doesn't.</summary>
    public static bool? IsElevatedProcess(uint processId)
    {
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == IntPtr.Zero) return null;
        try { return IsElevated(process); }
        finally { CloseHandle(process); }
    }

    public static bool IsSelfElevated() => IsElevated(GetCurrentProcess()) == true;

    // ----- Clipboard (raw access, so every format can be saved and put back) -----

    public const uint CF_UNICODETEXT = 13;
    public const uint GMEM_MOVEABLE = 0x2;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool OpenClipboard(IntPtr owner);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EmptyClipboard();

    [DllImport("user32.dll")]
    public static extern uint EnumClipboardFormats(uint format);

    /// <summary>Sent to registered windows after the clipboard changed.</summary>
    public const int WM_CLIPBOARDUPDATE = 0x031D;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AddClipboardFormatListener(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RemoveClipboardFormatListener(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsClipboardFormatAvailable(uint format);

    /// <summary>The window that last put something on the clipboard. Zero if it is gone.</summary>
    [DllImport("user32.dll")]
    public static extern IntPtr GetClipboardOwner();

    [DllImport("user32.dll")]
    public static extern IntPtr GetClipboardData(uint format);

    [DllImport("user32.dll")]
    public static extern IntPtr SetClipboardData(uint format, IntPtr memory);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RegisterClipboardFormat(string name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClipboardFormatName(uint format, StringBuilder name, int maxCount);

    /// <summary>The name of a registered clipboard format. Empty for the built-in ones.</summary>
    public static string ClipboardFormatName(uint format)
    {
        var name = new StringBuilder(128);
        return GetClipboardFormatName(format, name, name.Capacity) > 0 ? name.ToString() : "";
    }

    [DllImport("kernel32.dll")]
    public static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll")]
    public static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GlobalUnlock(IntPtr memory);

    [DllImport("kernel32.dll")]
    public static extern UIntPtr GlobalSize(IntPtr memory);

    [DllImport("kernel32.dll")]
    public static extern IntPtr GlobalFree(IntPtr memory);
}
