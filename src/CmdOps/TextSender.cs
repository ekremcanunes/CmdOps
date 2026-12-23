using System;
using System.Collections.Generic;

namespace CmdOps;

/// <summary>Runs something on the UI thread a little later. Faked in tests.</summary>
public interface IClock
{
    void After(int ms, Action action);
}

/// <summary>One-shot WinForms timers.</summary>
public sealed class UiClock : IClock, IDisposable
{
    readonly List<System.Windows.Forms.Timer> timers = new();

    public void After(int ms, Action action)
    {
        var timer = new System.Windows.Forms.Timer { Interval = ms };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timers.Remove(timer);
            timer.Dispose();
            action();
        };
        timers.Add(timer);
        timer.Start();
    }

    public void Dispose()
    {
        foreach (var timer in timers) timer.Dispose();
        timers.Clear();
    }
}

/// <summary>Sends a command in the current mode. Ignores new sends until the previous one is done.</summary>
public sealed class TextSender : IDisposable
{
    /// <summary>Paste mode: put the old clipboard back this long after pasting, giving the VDI client time to read it.</summary>
    public const int ClipboardRestoreMs = 500;

    readonly IInputSink sink;
    readonly IClipboardPort clipboard;
    readonly IClock clock;
    readonly Action<string> showStatus;
    readonly Typist typist;
    object? snapshot;
    bool pasting, restorePending;

    public TextSender(Action<string> showStatus)
        : this(new Win32Input(), new SystemClipboard(), new UiClock(), showStatus, background: true) { }

    public TextSender(IInputSink sink, IClipboardPort clipboard, IClock clock, Action<string> showStatus, bool background)
    {
        this.sink = sink;
        this.clipboard = clipboard;
        this.clock = clock;
        this.showStatus = showStatus;
        typist = new Typist(sink, background);
    }

    public SendMode Mode { get; set; }
    public int Delay { get; set; }
    public KeyCombo PasteKey { get; set; } = Settings.DefaultPasteKey;
    public KeyLayoutKind Layout { get; set; }

    /// <summary>The keyboard of the window being typed into, for Keys mode with Layout = Local.</summary>
    public Func<IntPtr, IKeyLayout> LocalLayout { get; set; } = LocalKeyLayout.ForWindow;

    public bool IsBusy => typist.Busy || restorePending;

    /// <summary>Keys are going out right now (as opposed to waiting to put the clipboard back).</summary>
    public bool IsTyping => typist.Busy;

    public double Progress => typist.Progress;

    public void Stop() => typist.Cancel();

    /// <summary>
    /// Sends the text to <paramref name="target"/>, which must be the window in front. Nothing is typed
    /// unless everything checks out first; if that window loses focus on the way, the rest is dropped.
    /// </summary>
    /// <param name="markers">False for text that isn't a command (the clipboard): {cursor} stays as written.</param>
    /// <param name="secret">A password or token: typed literally, and never by way of the clipboard.</param>
    public void Send(string text, IntPtr target, bool markers = true, bool secret = false)
    {
        if (string.IsNullOrEmpty(text) || IsBusy) return;

        if (sink.IsBlocked(target))
        {
            showStatus(Messages.AdminWindow);
            return;
        }

        var typed = TypedText.Parse(text, markers && !secret);
        if (typed.Text.Length == 0) return;

        TypingPlan? plan;
        switch (secret && Mode == SendMode.Paste ? SendMode.Type : Mode)
        {
            case SendMode.Keys:
                var layout = Layout == KeyLayoutKind.US ? UsKeyLayout.Instance : LocalLayout(target);
                plan = TypingPlan.Keys(typed, layout, out var error);
                if (plan == null)
                {
                    showStatus(secret ? Messages.CannotTypeSecret : error!);
                    return;
                }
                break;

            case SendMode.Paste:
                if (!clipboard.TryCapture(out snapshot) || !clipboard.TrySetText(typed.Text))
                {
                    snapshot = null;
                    showStatus(Messages.ClipboardBusy);
                    return;
                }
                pasting = true;
                plan = TypingPlan.Paste(PasteKey, typed.CursorBack);
                break;

            default:
                plan = TypingPlan.Unicode(typed);
                break;
        }

        typist.Start(plan, target, Delay, OnDone);
    }

    void OnDone(TypeResult result)
    {
        if (pasting)
        {
            pasting = false;
            restorePending = true;
            clock.After(ClipboardRestoreMs, RestoreClipboard);
        }

        switch (result.Outcome)
        {
            case TypeOutcome.Cancelled: showStatus(Messages.Stopped); break;
            case TypeOutcome.FocusLost: showStatus(Messages.WindowChanged); break;
            case TypeOutcome.Blocked: showStatus(Messages.Blocked); break;
            case TypeOutcome.KeysHeld: showStatus(Messages.KeysHeld); break;
        }
    }

    void RestoreClipboard()
    {
        if (!restorePending) return;
        restorePending = false;
        clipboard.Restore(snapshot);
        snapshot = null;
    }

    public void Dispose()
    {
        typist.Cancel();
        RestoreClipboard(); // closing right after a paste must not leave the command on the clipboard
        (clock as IDisposable)?.Dispose();
        (clipboard as IDisposable)?.Dispose();
    }
}
