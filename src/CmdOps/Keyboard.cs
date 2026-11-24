using System.Threading;
using static CmdOps.NativeMethods;

namespace CmdOps;

/// <summary>Sends text to the active window as keyboard input.</summary>
public static class Keyboard
{
    static volatile bool busy;

    /// <summary>True while a TypeAsync call is still typing.</summary>
    public static bool Busy => busy;

    /// <summary>The text exactly as it will be typed: never an Enter, so newlines become spaces.</summary>
    public static string ToTypedText(string text) => text.Replace("\r", "").Replace('\n', ' ');

    /// <summary>
    /// Types the text on a background thread so the panel stays responsive. Each character is sent as
    /// a Unicode character (not a key), so it comes out right whatever the local or remote layout is.
    /// No callback into the UI from here: Busy is polled by the panel instead.
    /// </summary>
    public static void TypeAsync(string text, int delayMs)
    {
        busy = true;
        var typed = ToTypedText(text);
        var thread = new Thread(() =>
        {
            try
            {
                foreach (var c in typed)
                {
                    Send(INPUT.Key(0, c, KEYEVENTF_UNICODE), INPUT.Key(0, c, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP));
                    if (delayMs > 0) Thread.Sleep(delayMs);
                }
            }
            finally { busy = false; }
        }) { IsBackground = true };
        thread.Start();
    }

    public static void CtrlV()
        => Send(INPUT.Key(VK_CONTROL, 0, 0), INPUT.Key(VK_V, 0, 0),
                INPUT.Key(VK_V, 0, KEYEVENTF_KEYUP), INPUT.Key(VK_CONTROL, 0, KEYEVENTF_KEYUP));
}
