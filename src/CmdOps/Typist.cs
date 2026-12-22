using System;
using System.Linq;
using System.Threading;

namespace CmdOps;

/// <summary>The keyboard and the window in front, as the typist sees them. Faked in tests.</summary>
public interface IInputSink
{
    /// <summary>Sends the events in one go. Returns how many Windows accepted.</summary>
    int Send(KeyStroke[] strokes);

    /// <summary>The window that receives keyboard input right now.</summary>
    IntPtr Foreground { get; }

    /// <summary>The user is still holding Ctrl, Alt, Shift or Win (for example from the shortcut they just pressed).</summary>
    bool ModifierDown { get; }

    /// <summary>We know Windows will drop our input to this window: it runs as administrator and we don't.</summary>
    bool IsBlocked(IntPtr window);

    void Sleep(int ms);
}

public enum TypeOutcome
{
    Completed,
    /// <summary>The user clicked Stop.</summary>
    Cancelled,
    /// <summary>Another window came to the front. The rest was not typed.</summary>
    FocusLost,
    /// <summary>Windows refused the input.</summary>
    Blocked,
    /// <summary>A modifier key was held the whole time; typing with it down would trigger shortcuts.</summary>
    KeysHeld,
}

public readonly struct TypeResult
{
    public TypeResult(TypeOutcome outcome, int stepsDone)
    {
        Outcome = outcome;
        StepsDone = stepsDone;
    }

    public TypeOutcome Outcome { get; }
    public int StepsDone { get; }
}

/// <summary>
/// Sends a plan key by key. Before every step it checks that the target window is still in front, so a
/// window that pops up halfway never receives the rest of the command.
/// </summary>
public sealed class Typist
{
    /// <summary>How long to wait for the user to let go of Ctrl/Alt/Shift before giving up.</summary>
    public const int ModifierWaitMs = 3000;
    const int ModifierPollMs = 20;

    readonly IInputSink sink;
    readonly bool background;
    volatile bool busy, cancel;
    int done, total;

    /// <param name="background">False runs Start on the calling thread (tests).</param>
    public Typist(IInputSink sink, bool background = true)
    {
        this.sink = sink;
        this.background = background;
    }

    public bool Busy => busy;

    /// <summary>0 to 1, for the progress line.</summary>
    public double Progress
    {
        get
        {
            var all = Volatile.Read(ref total);
            return all == 0 ? 0 : Math.Min(1.0, (double)Volatile.Read(ref done) / all);
        }
    }

    public void Cancel() => cancel = true;

    /// <summary>
    /// Types on a background thread so the panel stays responsive. <paramref name="onDone"/> runs on the
    /// thread that called Start when it has a message loop. False if a plan is still being typed.
    /// </summary>
    public bool Start(TypingPlan plan, IntPtr target, int delayMs, Action<TypeResult> onDone)
    {
        if (busy) return false;
        busy = true;
        cancel = false;

        if (!background)
        {
            TypeResult result;
            try { result = Run(plan, target, delayMs); }
            finally { busy = false; }
            onDone(result);
            return true;
        }

        var context = SynchronizationContext.Current;
        var thread = new Thread(() =>
        {
            TypeResult result;
            try { result = Run(plan, target, delayMs); }
            finally { busy = false; }
            if (context != null) context.Post(_ => onDone(result), null);
            else onDone(result);
        }) { IsBackground = true, Name = "CmdOps typist" };
        thread.Start();
        return true;
    }

    /// <summary>Types the plan on the calling thread.</summary>
    public TypeResult Run(TypingPlan plan, IntPtr target, int delayMs)
    {
        Volatile.Write(ref done, 0);
        Volatile.Write(ref total, plan.Steps.Count);

        for (var waited = 0; sink.ModifierDown; waited += ModifierPollMs)
        {
            if (cancel) return new TypeResult(TypeOutcome.Cancelled, 0);
            if (waited >= ModifierWaitMs) return new TypeResult(TypeOutcome.KeysHeld, 0);
            sink.Sleep(ModifierPollMs);
        }

        var last = plan.Steps.Count - 1;
        for (var i = 0; i <= last; i++)
        {
            var step = plan.Steps[i];
            if (cancel) return new TypeResult(TypeOutcome.Cancelled, i);
            if (sink.Foreground != target) return new TypeResult(TypeOutcome.FocusLost, i);
            if (sink.Send(step.Strokes) != step.Strokes.Length)
            {
                ReleaseKeys(step.Strokes);
                return new TypeResult(TypeOutcome.Blocked, i);
            }
            Volatile.Write(ref done, i + 1);

            var pause = step.PauseAfterMs > 0 ? step.PauseAfterMs : i < last ? delayMs : 0;
            if (pause > 0) sink.Sleep(pause);
        }
        return new TypeResult(TypeOutcome.Completed, plan.Steps.Count);
    }

    // If only part of a step went through, a key may be left down: let every key of the step go.
    void ReleaseKeys(KeyStroke[] strokes)
    {
        var ups = strokes.Where(s => s.IsUp && !s.IsCharacter).ToArray();
        if (ups.Length > 0) sink.Send(ups);
    }
}

/// <summary>The real keyboard: SendInput.</summary>
public sealed class Win32Input : IInputSink
{
    static readonly int[] Modifiers =
        { NativeMethods.VK_SHIFT, NativeMethods.VK_CONTROL, NativeMethods.VK_MENU, NativeMethods.VK_LWIN, NativeMethods.VK_RWIN };

    readonly bool selfElevated = NativeMethods.IsSelfElevated();

    public int Send(KeyStroke[] strokes)
    {
        var inputs = new NativeMethods.INPUT[strokes.Length];
        for (var i = 0; i < strokes.Length; i++)
            inputs[i] = NativeMethods.INPUT.Key(strokes[i].Key, strokes[i].Scan, strokes[i].Flags);
        return NativeMethods.Send(inputs);
    }

    public IntPtr Foreground => NativeMethods.GetForegroundWindow();

    public bool ModifierDown => Modifiers.Any(key => (NativeMethods.GetAsyncKeyState(key) & 0x8000) != 0);

    public bool IsBlocked(IntPtr window)
    {
        if (selfElevated) return false;
        NativeMethods.GetWindowThreadProcessId(window, out var processId);
        return processId != 0 && NativeMethods.IsElevatedProcess(processId) == true;
    }

    public void Sleep(int ms) => Thread.Sleep(ms);
}
