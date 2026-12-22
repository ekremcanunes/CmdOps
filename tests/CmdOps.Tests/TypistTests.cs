using System;
using System.Linq;
using System.Threading;
using Xunit;

namespace CmdOps.Tests;

public class TypistTests
{
    static readonly IntPtr Target = FakeSink.Target;
    static TypingPlan Plan(string text) => TypingPlan.Unicode(TypedText.Parse(text));

    [Fact]
    public void Run_TypesEverything_WithTheDelayBetweenCharacters()
    {
        var sink = new FakeSink();
        var result = new Typist(sink).Run(Plan("abc"), Target, 5);

        Assert.Equal(TypeOutcome.Completed, result.Outcome);
        Assert.Equal(3, result.StepsDone);
        Assert.Equal("abc", sink.Typed);
        Assert.Equal(new[] { 5, 5 }, sink.Sleeps); // between the characters, not after the last
    }

    [Fact]
    public void Run_NoDelay_NeverSleeps()
    {
        var sink = new FakeSink();
        new Typist(sink).Run(Plan("abc"), Target, 0);
        Assert.Empty(sink.Sleeps);
    }

    // The reason for the guard: a window that pops up halfway must not get the rest of the command.
    [Fact]
    public void Run_AnotherWindowComesToTheFront_StopsThere()
    {
        var sink = new FakeSink();
        sink.BeforeSend = batch => { if (batch == 1) sink.Foreground = new IntPtr(7); };

        var result = new Typist(sink).Run(Plan("abcdef"), Target, 0);

        Assert.Equal(TypeOutcome.FocusLost, result.Outcome);
        Assert.Equal(2, result.StepsDone);
        Assert.Equal("ab", sink.Typed);
    }

    [Fact]
    public void Run_TargetIsNotInFront_TypesNothing()
    {
        var sink = new FakeSink { Foreground = IntPtr.Zero }; // e.g. focus is changing hands
        var result = new Typist(sink).Run(Plan("abc"), Target, 0);

        Assert.Equal(TypeOutcome.FocusLost, result.Outcome);
        Assert.Empty(sink.Sent);
    }

    [Fact]
    public void Cancel_StopsBeforeTheNextCharacter()
    {
        var sink = new FakeSink();
        var typist = new Typist(sink);
        sink.BeforeSend = batch => { if (batch == 1) typist.Cancel(); };

        var result = typist.Run(Plan("abcdef"), Target, 0);

        Assert.Equal(TypeOutcome.Cancelled, result.Outcome);
        Assert.Equal("ab", sink.Typed);
    }

    [Fact]
    public void Run_WindowsRefusesTheInput_ReportsBlocked()
    {
        var sink = new FakeSink { Accept = (_, _) => 0 };
        var result = new Typist(sink).Run(Plan("abc"), Target, 0);

        Assert.Equal(TypeOutcome.Blocked, result.Outcome);
        Assert.Equal(0, result.StepsDone);
        Assert.Single(sink.Sent); // it doesn't keep trying
    }

    [Fact]
    public void Run_OnlyPartOfAKeyPressGetsThrough_LetsTheKeysGo()
    {
        var plan = TypingPlan.Keys(TypedText.Parse("A"), UsKeyLayout.Instance, out _)!; // Shift↓ a↓ a↑ Shift↑
        var sink = new FakeSink { Accept = (batch, count) => batch == 0 ? 2 : count };

        var result = new Typist(sink).Run(plan, Target, 0);

        Assert.Equal(TypeOutcome.Blocked, result.Outcome);
        Assert.Equal(2, sink.Sent.Count);
        Assert.All(sink.Sent[1], stroke => Assert.True(stroke.IsUp)); // Shift is not left held
        Assert.Contains(sink.Sent[1], stroke => stroke.Scan == 0x2A);
    }

    // A shortcut like Ctrl+Alt+D is still held when its command starts: typing then would trigger shortcuts.
    [Fact]
    public void Run_WaitsUntilModifierKeysAreReleased()
    {
        var sink = new FakeSink { HeldForMs = 60 };
        var result = new Typist(sink).Run(Plan("ab"), Target, 0);

        Assert.Equal(TypeOutcome.Completed, result.Outcome);
        Assert.Equal("ab", sink.Typed);
        Assert.Equal(60, sink.Sleeps.Sum());
    }

    [Fact]
    public void Run_ModifierNeverReleased_GivesUpWithoutTyping()
    {
        var sink = new FakeSink { HeldForMs = int.MaxValue };
        var result = new Typist(sink).Run(Plan("ab"), Target, 0);

        Assert.Equal(TypeOutcome.KeysHeld, result.Outcome);
        Assert.Empty(sink.Sent);
        Assert.Equal(Typist.ModifierWaitMs, sink.Sleeps.Sum());
    }

    [Fact]
    public void Run_PasteWithCursor_WaitsForThePasteToLand()
    {
        var sink = new FakeSink();
        var plan = TypingPlan.Paste(Settings.DefaultPasteKey, 2, _ => 0x2F);

        new Typist(sink).Run(plan, Target, 5);

        Assert.Equal(new[] { TypingPlan.PasteSettleMs, 5 }, sink.Sleeps);
        Assert.Equal(2, sink.LeftPresses);
    }

    [Fact]
    public void Progress_FollowsTheSteps()
    {
        var sink = new FakeSink();
        var typist = new Typist(sink);
        double halfway = -1;
        sink.BeforeSend = batch => { if (batch == 2) halfway = typist.Progress; };

        typist.Run(Plan("abcd"), Target, 0);

        Assert.Equal(0.5, halfway);
        Assert.Equal(1.0, typist.Progress);
    }

    [Fact]
    public void Start_InTheForeground_ReportsWhenDone()
    {
        var sink = new FakeSink();
        var typist = new Typist(sink, background: false);
        TypeResult? result = null;

        Assert.True(typist.Start(Plan("ab"), Target, 0, r => result = r));

        Assert.Equal(TypeOutcome.Completed, result?.Outcome);
        Assert.False(typist.Busy);
    }

    [Fact]
    public void Start_InTheBackground_TypesAndReports()
    {
        var sink = new FakeSink();
        var typist = new Typist(sink);
        using var done = new ManualResetEventSlim();
        TypeResult result = default;

        Assert.True(typist.Start(Plan("abc"), Target, 0, r => { result = r; done.Set(); }));
        Assert.True(done.Wait(TimeSpan.FromSeconds(5)), "typing did not finish");

        Assert.Equal(TypeOutcome.Completed, result.Outcome);
        Assert.Equal("abc", sink.Typed);
        Assert.False(typist.Busy);
    }

    [Fact]
    public void Start_WhileTyping_IsRefused()
    {
        var sink = new FakeSink();
        var typist = new Typist(sink);
        using var release = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        sink.BeforeSend = _ => { started.Set(); release.Wait(TimeSpan.FromSeconds(5)); };

        typist.Start(Plan("a"), Target, 0, _ => done.Set());
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));

        Assert.True(typist.Busy);
        Assert.False(typist.Start(Plan("b"), Target, 0, _ => { }));

        release.Set();
        Assert.True(done.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal("a", sink.Typed);
    }
}

public class TextSenderTests
{
    static readonly IntPtr Target = FakeSink.Target;

    sealed class Rig
    {
        public readonly FakeSink Sink = new();
        public readonly FakeClipboard Clipboard = new() { Text = "what I had copied" };
        public readonly FakeClock Clock = new();
        public string? Status;
        public readonly TextSender Sender;

        public Rig(SendMode mode)
        {
            Sender = new TextSender(Sink, Clipboard, Clock, s => Status = s, background: false) { Mode = mode };
        }
    }

    [Fact]
    public void TypeMode_TypesTheCommand()
    {
        var rig = new Rig(SendMode.Type);
        rig.Sender.Send("df -h", Target);

        Assert.Equal("df -h", rig.Sink.Typed);
        Assert.Null(rig.Status);
        Assert.False(rig.Sender.IsBusy);
        Assert.Equal("what I had copied", rig.Clipboard.Text); // type mode never touches the clipboard
    }

    [Fact]
    public void TypeMode_CursorMarker_MovesTheCursorBack()
    {
        var rig = new Rig(SendMode.Type);
        rig.Sender.Send("docker exec -it {cursor} bash", Target);

        Assert.Equal("docker exec -it  bash", rig.Sink.Typed);
        Assert.Equal(5, rig.Sink.LeftPresses);
    }

    [Fact]
    public void ClipboardText_IsTypedAsItIs()
    {
        var rig = new Rig(SendMode.Type);
        rig.Sender.Send("a{cursor}b", Target, markers: false);

        Assert.Equal("a{cursor}b", rig.Sink.Typed);
        Assert.Equal(0, rig.Sink.LeftPresses);
    }

    [Fact]
    public void PasteMode_BorrowsTheClipboard_AndGivesItBack()
    {
        var rig = new Rig(SendMode.Paste);
        string? atPaste = null;
        rig.Sink.BeforeSend = _ => atPaste = rig.Clipboard.Text;

        rig.Sender.Send("docker ps", Target);

        Assert.Equal("docker ps", atPaste);
        Assert.Single(rig.Sink.Sent); // the paste key, once
        Assert.True(rig.Sender.IsBusy, "the clipboard is not back yet");
        Assert.Equal(new[] { TextSender.ClipboardRestoreMs }, rig.Clock.Delays);

        rig.Clock.RunAll();

        Assert.Equal("what I had copied", rig.Clipboard.Text);
        Assert.False(rig.Sender.IsBusy);
    }

    [Fact]
    public void PasteMode_PressesTheConfiguredKey()
    {
        var rig = new Rig(SendMode.Paste);
        Assert.True(KeyCombo.TryParse("Shift+Insert", out var combo));
        rig.Sender.PasteKey = combo;

        rig.Sender.Send("x", Target);

        Assert.Equal(new ushort[] { 0x10, 0x2D, 0x2D, 0x10 }, rig.Sink.Sent[0].Select(s => s.Key));
    }

    [Fact]
    public void PasteMode_WhilePutTingTheClipboardBack_IgnoresTheNextCommand()
    {
        var rig = new Rig(SendMode.Paste);
        rig.Sender.Send("first", Target);
        rig.Sender.Send("second", Target);

        Assert.Single(rig.Sink.Sent);
        Assert.Equal("first", rig.Clipboard.Text);
    }

    [Fact]
    public void PasteMode_ClipboardBusy_SendsNothing()
    {
        var rig = new Rig(SendMode.Paste);
        rig.Clipboard.Busy = true;

        rig.Sender.Send("docker ps", Target);

        Assert.Equal(Messages.ClipboardBusy, rig.Status);
        Assert.Empty(rig.Sink.Sent);
        Assert.False(rig.Sender.IsBusy);
    }

    [Fact]
    public void PasteMode_FocusLost_StillGivesTheClipboardBack()
    {
        var rig = new Rig(SendMode.Paste);
        rig.Sink.Foreground = new IntPtr(7);

        rig.Sender.Send("docker ps", Target);
        rig.Clock.RunAll();

        Assert.Equal(Messages.WindowChanged, rig.Status);
        Assert.Empty(rig.Sink.Sent);
        Assert.Equal("what I had copied", rig.Clipboard.Text);
    }

    [Fact]
    public void Dispose_RightAfterAPaste_GivesTheClipboardBack()
    {
        var rig = new Rig(SendMode.Paste);
        rig.Sender.Send("docker ps", Target);

        rig.Sender.Dispose();

        Assert.Equal("what I had copied", rig.Clipboard.Text);
    }

    [Fact]
    public void KeysMode_UsesTheUsKeyboardByDefault()
    {
        var rig = new Rig(SendMode.Keys);
        rig.Sender.Send("a", Target);

        Assert.Equal(new[] { KeyStroke.ScanCode(0x1E, false, false), KeyStroke.ScanCode(0x1E, false, true) }, rig.Sink.Sent[0]);
    }

    [Fact]
    public void KeysMode_CharacterTheKeyboardLacks_TypesNothingAndSaysWhy()
    {
        var rig = new Rig(SendMode.Keys);
        rig.Sender.Send("echo ş", Target);

        Assert.Equal(Messages.CannotType('ş'), rig.Status);
        Assert.Empty(rig.Sink.Sent);
    }

    [Fact]
    public void KeysMode_LocalLayout_AsksForTheKeyboardOfTheTargetWindow()
    {
        var rig = new Rig(SendMode.Keys);
        IntPtr asked = IntPtr.Zero;
        rig.Sender.Layout = KeyLayoutKind.Local;
        rig.Sender.LocalLayout = window => { asked = window; return UsKeyLayout.Instance; };

        rig.Sender.Send("a", Target);

        Assert.Equal(Target, asked);
        Assert.Single(rig.Sink.Sent);
    }

    [Fact]
    public void AdministratorWindow_TypesNothingAndSaysWhy()
    {
        var rig = new Rig(SendMode.Type);
        rig.Sink.BlockedWindows.Add(Target);

        rig.Sender.Send("df -h", Target);

        Assert.Equal(Messages.AdminWindow, rig.Status);
        Assert.Empty(rig.Sink.Sent);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void WindowChangesWhileTyping_StopsAndSaysSo(int afterBatch)
    {
        var rig = new Rig(SendMode.Type);
        rig.Sink.BeforeSend = batch => { if (batch == afterBatch) rig.Sink.Foreground = new IntPtr(7); };

        rig.Sender.Send("abcdef", Target);

        Assert.Equal(Messages.WindowChanged, rig.Status);
        Assert.Equal(afterBatch + 1, rig.Sink.Typed.Length);
    }

    [Fact]
    public void InputRefused_SaysSo()
    {
        var rig = new Rig(SendMode.Type);
        rig.Sink.Accept = (_, _) => 0;

        rig.Sender.Send("abc", Target);

        Assert.Equal(Messages.Blocked, rig.Status);
    }

    [Fact]
    public void ModifierHeld_SaysSo()
    {
        var rig = new Rig(SendMode.Type);
        rig.Sink.HeldForMs = int.MaxValue;

        rig.Sender.Send("abc", Target);

        Assert.Equal(Messages.KeysHeld, rig.Status);
        Assert.Empty(rig.Sink.Sent);
    }

    [Fact]
    public void EmptyText_DoesNothing()
    {
        var rig = new Rig(SendMode.Type);
        rig.Sender.Send("", Target);
        rig.Sender.Send("{cursor}", Target);

        Assert.Empty(rig.Sink.Sent);
        Assert.Null(rig.Status);
    }
}
