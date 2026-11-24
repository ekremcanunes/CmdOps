using System;
using System.Windows.Forms;

namespace CmdOps;

/// <summary>Sends a command in the current mode. Ignores new sends until the previous one is done.</summary>
public sealed class TextSender : IDisposable
{
    readonly Action<string> showStatus;
    // Paste mode: put the old clipboard text back after 500 ms, giving the VDI client time to read it.
    readonly Timer restoreTimer = new() { Interval = 500 };
    string? oldClipboard;

    public TextSender(Action<string> showStatus)
    {
        this.showStatus = showStatus;
        restoreTimer.Tick += (_, _) => RestoreClipboard();
    }

    public SendMode Mode { get; set; }
    public int Delay { get; set; }
    public bool IsBusy => Keyboard.Busy || restoreTimer.Enabled;

    public void Send(string text)
    {
        if (string.IsNullOrEmpty(text) || IsBusy) return;

        if (Mode == SendMode.Type)
        {
            Keyboard.TypeAsync(text, Delay);
            return;
        }

        if (!ClipboardHelper.TryGetText(out oldClipboard) || !ClipboardHelper.TrySetText(text))
        {
            showStatus("Clipboard busy");
            return;
        }
        Keyboard.CtrlV();
        restoreTimer.Start();
    }

    void RestoreClipboard()
    {
        restoreTimer.Stop();
        // Text only: images or files that were on the clipboard can't be restored.
        if (oldClipboard != null) ClipboardHelper.TrySetText(oldClipboard);
        oldClipboard = null;
    }

    public void Dispose() => restoreTimer.Dispose();
}
