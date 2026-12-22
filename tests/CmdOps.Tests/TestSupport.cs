using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace CmdOps.Tests;

/// <summary>A keyboard that records what it is sent instead of typing it.</summary>
sealed class FakeSink : IInputSink
{
    public static readonly IntPtr Target = new(42);

    public readonly List<KeyStroke[]> Sent = new();
    public readonly List<int> Sleeps = new();
    public readonly HashSet<IntPtr> BlockedWindows = new();
    int slept;

    public IntPtr Foreground { get; set; } = Target;

    /// <summary>A modifier key stays held until this much time has been slept.</summary>
    public int HeldForMs { get; set; }

    /// <summary>How many strokes of each batch get through, by batch number. Default: all.</summary>
    public Func<int, int, int>? Accept { get; set; }

    /// <summary>Runs just before a batch goes out, with its number.</summary>
    public Action<int>? BeforeSend { get; set; }

    public bool ModifierDown => slept < HeldForMs;
    public bool IsBlocked(IntPtr window) => BlockedWindows.Contains(window);

    public void Sleep(int ms)
    {
        Sleeps.Add(ms);
        slept += ms;
    }

    public int Send(KeyStroke[] strokes)
    {
        var batch = Sent.Count;
        BeforeSend?.Invoke(batch);
        Sent.Add(strokes);
        return Accept?.Invoke(batch, strokes.Length) ?? strokes.Length;
    }

    /// <summary>The characters that went out in Type mode.</summary>
    public string Typed => new(Sent.SelectMany(b => b).Where(s => s.IsCharacter && !s.IsUp).Select(s => (char)s.Scan).ToArray());

    /// <summary>How many times Left was pressed.</summary>
    public int LeftPresses => Sent.SelectMany(b => b).Count(s => !s.IsUp && (s.Key == 0x25 || (s.IsScanCode && s.Scan == 0x4B)));
}

/// <summary>A clipboard that holds one piece of text.</summary>
sealed class FakeClipboard : IClipboardPort
{
    public string? Text { get; set; }
    public bool Busy { get; set; }
    public int Restores { get; private set; }

    public bool TryCapture(out object? snapshot)
    {
        snapshot = Text;
        return !Busy;
    }

    public bool TrySetText(string text)
    {
        if (Busy) return false;
        Text = text;
        return true;
    }

    public void Restore(object? snapshot)
    {
        Text = snapshot as string;
        Restores++;
    }
}

/// <summary>A clock that only moves when the test says so.</summary>
sealed class FakeClock : IClock
{
    readonly List<Action> pending = new();
    public readonly List<int> Delays = new();

    public void After(int ms, Action action)
    {
        Delays.Add(ms);
        pending.Add(action);
    }

    public void RunAll()
    {
        var actions = pending.ToArray();
        pending.Clear();
        foreach (var action in actions) action();
    }
}

/// <summary>A folder for one test, deleted afterwards.</summary>
sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "CmdOpsTests-" + Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Write(string name, string content) => System.IO.File.WriteAllText(File(name), content);
    public string Read(string name) => System.IO.File.ReadAllText(File(name));
    public bool Has(string name) => System.IO.File.Exists(File(name));

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

/// <summary>Runs code on a thread set up for windows and the clipboard (xUnit's own threads are not).</summary>
static class Sta
{
    public static void Run(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
