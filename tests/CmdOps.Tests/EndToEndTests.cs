using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace CmdOps.Tests;

/// <summary>
/// The real thing: a real window, real SendInput, the real clipboard. These prove what the other tests
/// can only assume, that what is sent arrives as the same text. They take the keyboard focus for a
/// moment, so they only run with CMDOPS_E2E=1 (see <see cref="EndToEndFactAttribute"/>).
///
/// They are safe to run while other windows are open: every key goes through the Typist, which refuses
/// to type unless the test's own window is in front.
/// </summary>
[Collection("uses the keyboard")] // one at a time: they share the keyboard focus
public class EndToEndTests
{
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber(); // goes up with every change
    const uint WM_CLOSE = 0x0010;

    /// <summary>A window with one text box, brought to the front for the test and closed after it.</summary>
    sealed class TargetWindow : IDisposable
    {
        readonly Form form = new()
        {
            Text = "CmdOps end-to-end test",
            StartPosition = FormStartPosition.CenterScreen,
            Size = new Size(720, 220),
            TopMost = true,
        };
        readonly TextBox box = new() { Multiline = true, AcceptsTab = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 11f) };
        readonly IntPtr previous = NativeMethods.GetForegroundWindow();

        public TargetWindow()
        {
            form.Controls.Add(box);
            form.Show();
            if (!BringToFront()) throw new InvalidOperationException("Could not bring the test window to the front.");
            box.Focus();
            Pump(100);
        }

        public IntPtr Handle => form.Handle;
        public string Text => box.Text;
        public int Caret => box.SelectionStart;
        public void Clear() => box.Clear();

        /// <summary>Waits until another program has typed the text here (or the time is up), then lets it settle.</summary>
        public void WaitForText(string expected, int timeoutMs = 8000)
        {
            var watch = Stopwatch.StartNew();
            while (box.Text != expected && watch.ElapsedMilliseconds < timeoutMs) Pump(20);
            Pump(400); // the cursor keys follow the text
        }

        // Windows only lets the program the user is working in take the focus. Joining that program's
        // input queue for a moment is the documented way for a test to be allowed.
        bool BringToFront()
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                form.Activate();
                NativeMethods.SetForegroundWindow(form.Handle);
                Pump(50);
                if (NativeMethods.GetForegroundWindow() == form.Handle) return true;

                var other = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out _);
                var mine = GetCurrentThreadId();
                AttachThreadInput(mine, other, true);
                BringWindowToTop(form.Handle);
                NativeMethods.SetForegroundWindow(form.Handle);
                AttachThreadInput(mine, other, false);
                Pump(100);
                if (NativeMethods.GetForegroundWindow() == form.Handle) return true;
            }
            return false;
        }

        /// <summary>Types the plan with the real keyboard and waits until the window has taken it all in.</summary>
        public TypeResult Type(TypingPlan plan, IntPtr? target = null)
        {
            TypeResult result = default;
            var done = false;
            var thread = new Thread(() =>
            {
                result = new Typist(new Win32Input()).Run(plan, target ?? form.Handle, 0);
                done = true;
            });
            thread.Start();
            var watch = Stopwatch.StartNew();
            while (!Volatile.Read(ref done) && watch.ElapsedMilliseconds < 15000) Pump(10);
            thread.Join(1000);

            // The keys are in Windows' queue now; wait until the text has stopped changing.
            var last = (box.Text, box.SelectionStart);
            for (var quiet = 0; quiet < 6 && watch.ElapsedMilliseconds < 20000;)
            {
                Pump(50);
                var now = (box.Text, box.SelectionStart);
                quiet = now == last ? quiet + 1 : 0;
                last = now;
            }
            return result;
        }

        public static void Pump(int ms)
        {
            var watch = Stopwatch.StartNew();
            do
            {
                Application.DoEvents();
                Thread.Sleep(5);
            } while (watch.ElapsedMilliseconds < ms);
        }

        public void Dispose()
        {
            form.Close();
            form.Dispose();
            if (previous != IntPtr.Zero) NativeMethods.SetForegroundWindow(previous); // give the focus back
            Pump(50);
        }
    }

    static IntPtr FindWindow(int processId, string title)
    {
        var found = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out var owner);
            if (owner != processId || !IsWindowVisible(hWnd) || NativeMethods.TitleOf(hWnd) != title) return true;
            found = hWnd;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    static IntPtr WaitFor(Func<IntPtr> find, string otherwise, int timeoutMs = 8000)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            var found = find();
            if (found != IntPtr.Zero) return found;
            TargetWindow.Pump(50);
        }
        throw new InvalidOperationException(otherwise);
    }

    // The app types into whatever is in front, so a shortcut is only pressed while that is our own window.
    static void Press(Win32Input keys, string combo, IntPtr window)
    {
        if (NativeMethods.GetForegroundWindow() != window)
            throw new InvalidOperationException("Another window came to the front: don't use the computer while this test runs.");
        Assert.True(KeyCombo.TryParse(combo, out var parsed));
        var strokes = TypingPlan.Paste(parsed, 0).Steps[0].Strokes; // down in order, up in reverse
        Assert.Equal(strokes.Length, keys.Send(strokes));
    }

    // The whole chain with the real exe: a global shortcut, the search box, focus going there and back,
    // and the command arriving in the window the user was in.
    [EndToEndFact]
    public void RealApp_ShortcutsAndSearchBox_TypeIntoTheWindowYouWereIn() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var exe = new Uri(typeof(PanelForm).Assembly.CodeBase).LocalPath; // CodeBase: not the test runner's shadow copy
        File.Copy(exe, dir.File("CmdOps.exe"));
        if (File.Exists(exe + ".config")) File.Copy(exe + ".config", dir.File("CmdOps.exe.config"));
        dir.Write(CommandFile.UserFileName,
            "Whoami = whoami\r\nFollow logs = docker logs -f --tail 100 \r\nShell | Ctrl+Alt+F9 = docker exec -it {cursor} bash\r\n"
            + "DB | Ctrl+Alt+F8 | secret = " + SecretBox.Protect("pa{cursor}ss ğ|1") + "\r\n");
        // Paste mode, to prove that a secret is typed anyway and stays off the clipboard.
        dir.Write(Settings.FileName, "Hotkey = Ctrl+Alt+F10\r\nDelay = 0\r\nMode = Paste\r\n");
        using var clipboard = new SystemClipboard();
        Assert.True(clipboard.TryCapture(out var mine)); // whatever the person running the tests had copied

        using var app = Process.Start(new ProcessStartInfo(dir.File("CmdOps.exe")) { UseShellExecute = false })!;
        var panel = IntPtr.Zero;
        try
        {
            panel = WaitFor(() => app.HasExited ? throw new InvalidOperationException("CmdOps exited (is another one running?)")
                                                : FindWindow(app.Id, "CmdOps"), "the panel did not appear");
            using var window = new TargetWindow();
            var keys = new Win32Input();

            // 0. A secret arrives as the plain text, character by character, and the clipboard never changes.
            Clipboard.SetText("what I had copied");
            var sequence = GetClipboardSequenceNumber();
            Press(keys, "Ctrl+Alt+F8", window.Handle);
            window.WaitForText("pa{cursor}ss ğ|1");
            Assert.Equal("pa{cursor}ss ğ|1", window.Text);
            Assert.Equal(sequence, GetClipboardSequenceNumber());
            window.Clear();

            // 1. A command's own shortcut types it into the window in front and leaves the cursor at {cursor}.
            Press(keys, "Ctrl+Alt+F9", window.Handle);
            window.WaitForText("docker exec -it  bash");
            Assert.Equal("docker exec -it  bash", window.Text);
            Assert.Equal("docker exec -it ".Length, window.Caret);
            window.Clear();

            // 2. The search shortcut moves the keyboard to the panel's search box...
            TargetWindow.Pump(TextSender.ClipboardRestoreMs + 300); // shortcuts are ignored until the clipboard is back
            Press(keys, "Ctrl+Alt+F10", window.Handle);
            WaitFor(() => NativeMethods.GetForegroundWindow() == panel ? panel : IntPtr.Zero, "the search box did not take the focus");

            // ...typing there narrows the list, and Enter sends the match to the window we came from.
            var typist = new Typist(keys);
            Assert.Equal(TypeOutcome.Completed, typist.Run(TypingPlan.Unicode(TypedText.Parse("follow")), panel, 5).Outcome);
            var enter = new TypingPlan(new[] { new KeyStep(new[] { KeyStroke.Named(0x0D, 0x1C, false, false), KeyStroke.Named(0x0D, 0x1C, false, true) }) });
            Assert.Equal(TypeOutcome.Completed, typist.Run(enter, panel, 0).Outcome);

            window.WaitForText("docker logs -f --tail 100 ");
            Assert.Equal("docker logs -f --tail 100 ", window.Text); // and Enter itself was not typed
            Assert.Equal(window.Handle, NativeMethods.GetForegroundWindow());

            // 3. Closing while the search box has the keyboard is a clean exit, not an error dialog.
            TargetWindow.Pump(TextSender.ClipboardRestoreMs + 300); // shortcuts are ignored until the clipboard is back
            Press(keys, "Ctrl+Alt+F10", window.Handle);
            WaitFor(() => NativeMethods.GetForegroundWindow() == panel ? panel : IntPtr.Zero, "the search box did not take the focus again");
            PostMessage(panel, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            Assert.True(app.WaitForExit(5000), "CmdOps did not close: it is probably showing an error");
            Assert.Equal(0, app.ExitCode);
        }
        finally
        {
            if (!app.HasExited)
            {
                if (panel != IntPtr.Zero) PostMessage(panel, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); // a normal close: the tray icon goes too
                if (!app.WaitForExit(3000)) app.Kill();
            }
            clipboard.Restore(mine);
        }
    });

    const string Tricky = "docker ps --format '{{.Names}}: {{.Status}}' | grep \"$X\" > ~/out_[1].txt; echo ş ğ İ ı ö ç ü ≡ € 😀";

    [EndToEndFact]
    public void TypeMode_EveryCharacterArrivesAsItself() => Sta.Run(() =>
    {
        using var window = new TargetWindow();
        var result = window.Type(TypingPlan.Unicode(TypedText.Parse(Tricky)));

        Assert.Equal(TypeOutcome.Completed, result.Outcome);
        Assert.Equal(Tricky, window.Text);
    });

    [EndToEndFact]
    public void TypeMode_CursorMarker_LeavesTheCursorThere() => Sta.Run(() =>
    {
        using var window = new TargetWindow();
        var result = window.Type(TypingPlan.Unicode(TypedText.Parse("docker exec -it {cursor} bash")));

        Assert.Equal(TypeOutcome.Completed, result.Outcome);
        Assert.Equal("docker exec -it  bash", window.Text);
        Assert.Equal("docker exec -it ".Length, window.Caret);
    });

    [EndToEndFact]
    public void TypeMode_LineBreaks_NeverPressEnter() => Sta.Run(() =>
    {
        using var window = new TargetWindow();
        window.Type(TypingPlan.Unicode(TypedText.Parse("echo a\r\necho b\n")));

        Assert.Equal("echo a echo b ", window.Text);
    });

    // Keys mode with Layout = Local: real key presses that the window's own keyboard layout turns into
    // characters. Whatever layout this machine has, the text has to come out the same, including the
    // characters that need AltGr or sit on accent keys.
    [EndToEndFact]
    public void KeysMode_LocalLayout_TypesWhatTheKeyboardCanProduce() => Sta.Run(() =>
    {
        using var window = new TargetWindow();
        var layout = LocalKeyLayout.ForWindow(window.Handle);
        const string wanted = "echo \"a|b\" > ~/x_{1}.txt; ls -la \\ # @ [ ] ^ ` ' $ & * ( ) = + < > ? ! % ş ğ ü ö ç ı İ";
        var typeable = new string(wanted.Where(c => layout.TryMap(c, out _)).ToArray());
        Assert.True(typeable.Length > 20, "this keyboard layout can type almost none of the test text");

        var plan = TypingPlan.Keys(TypedText.Parse(typeable), layout, out var error);
        Assert.Null(error);
        var result = window.Type(plan!);

        Assert.Equal(TypeOutcome.Completed, result.Outcome);
        Assert.Equal(typeable, window.Text);
    });

    [EndToEndFact]
    public void KeysMode_CursorMarker_LeavesTheCursorThere() => Sta.Run(() =>
    {
        using var window = new TargetWindow();
        var plan = TypingPlan.Keys(TypedText.Parse("ab{cursor}cd"), LocalKeyLayout.ForWindow(window.Handle), out _);
        window.Type(plan!);

        Assert.Equal("abcd", window.Text);
        Assert.Equal(2, window.Caret);
    });

    [EndToEndFact]
    public void AnotherWindowIsTheTarget_NothingIsTyped() => Sta.Run(() =>
    {
        using var window = new TargetWindow();
        var elsewhere = new IntPtr(0x7FFF0001); // not the window in front
        var result = window.Type(TypingPlan.Unicode(TypedText.Parse("must not appear")), elsewhere);

        Assert.Equal(TypeOutcome.FocusLost, result.Outcome);
        Assert.Equal("", window.Text);
    });

    [EndToEndFact]
    public void PasteMode_PastesTheCommand_AndPutsTheClipboardBack() => Sta.Run(() =>
    {
        using var clipboard = new SystemClipboard();
        Assert.True(clipboard.TryCapture(out var mine)); // whatever the person running the tests had copied
        try
        {
            Clipboard.SetText("what I had copied");
            using var window = new TargetWindow();

            Assert.True(clipboard.TryCapture(out var before));
            Assert.True(clipboard.TrySetText("docker ps -a"));
            var result = window.Type(TypingPlan.Paste(Settings.DefaultPasteKey, 0));
            clipboard.Restore(before);

            Assert.Equal(TypeOutcome.Completed, result.Outcome);
            Assert.Equal("docker ps -a", window.Text);
            Assert.Equal("what I had copied", Clipboard.GetText());
        }
        finally { clipboard.Restore(mine); }
    });

    [EndToEndFact]
    public void Secret_InPasteMode_IsTyped_AndTheClipboardNeverChanges() => Sta.Run(() =>
    {
        using var clipboard = new SystemClipboard();
        Assert.True(clipboard.TryCapture(out var mine));
        try
        {
            Clipboard.SetText("what I had copied");
            using var window = new TargetWindow();
            string? status = null;
            using var sender = new TextSender(new Win32Input(), new SystemClipboard(), new UiClock(), s => status = s, background: true)
                { Mode = SendMode.Paste, Delay = 0 };

            var sequence = GetClipboardSequenceNumber();
            sender.Send("pa{cursor}ss ğ|1", window.Handle, markers: false, secret: true);
            window.WaitForText("pa{cursor}ss ğ|1");

            Assert.Equal("pa{cursor}ss ğ|1", window.Text);
            Assert.Null(status);
            Assert.Equal(sequence, GetClipboardSequenceNumber());
        }
        finally { clipboard.Restore(mine); }
    });

    // Copies in another process, since the panel ignores copies made by its own.
    static void CopyElsewhere(string text, string? mark = null)
    {
        var script = "Add-Type -A System.Windows.Forms; $d = New-Object Windows.Forms.DataObject; $d.SetText('" + text + "');"
            + (mark == null ? "" : "$d.SetData('" + mark + "', $false, (New-Object IO.MemoryStream(,[byte[]](0,0,0,0))));")
            + "[Windows.Forms.Clipboard]::SetDataObject($d, $true, 10, 50)";
        using var p = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -STA -Command \"" + script + "\"")
            { UseShellExecute = false, CreateNoWindow = true })!;
        while (!p.WaitForExit(20)) Application.DoEvents();
        Assert.Equal(0, p.ExitCode);
        TargetWindow.Pump(400);
    }

    [EndToEndFact]
    public void History_FollowsTheRealClipboard_ButNotWhatAsksToBeLeftOut() => Sta.Run(() =>
    {
        using var clipboard = new SystemClipboard();
        Assert.True(clipboard.TryCapture(out var mine));
        try
        {
            using var dir = new TempDir();
            dir.Write(Settings.FileName, "Hotkey = None\r\n");
            dir.Write(PanelState.FileName, "ClipboardHistory = Off\r\n");
            using var form = new PanelForm(dir.Path, Settings.Load(dir.Path), 1f);
            using var window = new TargetWindow(); // in front, so the button has nowhere else to type
            form.Show();
            form.SelectGroup(ClipboardHistory.Group);

            CopyElsewhere("before it was on");
            Assert.Empty(form.VisibleCommandNames);
            form.SetClipboardHistory(true); // takes in what is on the clipboard at that moment
            TargetWindow.Pump(300);
            Assert.Equal(new[] { "before it was on" }, form.VisibleCommandNames);
            CopyElsewhere("uptime");
            CopyElsewhere("password one", "ExcludeClipboardContentFromMonitorProcessing");
            CopyElsewhere("password two", "CanIncludeInClipboardHistory");
            Clipboard.SetText("our own copy");
            TargetWindow.Pump(300);
            CopyElsewhere("df -h");
            Assert.Equal(new[] { "df -h", "uptime", "before it was on" }, form.VisibleCommandNames);

            // Deleted from the list, then typed with the button: it is back.
            form.ClearCopied();
            Assert.Empty(form.VisibleCommandNames);
            form.TypeClipboard();
            form.StopTyping();
            TargetWindow.Pump(300);
            Assert.Equal(new[] { "df -h" }, form.VisibleCommandNames);

            form.SetClipboardHistory(false);
            CopyElsewhere("copied while off");
            CopyElsewhere("password three", "ExcludeClipboardContentFromMonitorProcessing");
            form.SetClipboardHistory(true);
            TargetWindow.Pump(300);
            Assert.Empty(form.VisibleCommandNames);

            form.AddCopied("never on disk");
            form.Close();
            foreach (var file in Directory.GetFiles(dir.Path)) Assert.DoesNotContain("never on disk", File.ReadAllText(file));
            Assert.Contains("ClipboardHistory = On", dir.Read(PanelState.FileName));
        }
        finally { clipboard.Restore(mine); }
    });

    [EndToEndFact]
    public void Clipboard_AnImage_SurvivesBeingBorrowed() => Sta.Run(() =>
    {
        using var clipboard = new SystemClipboard();
        Assert.True(clipboard.TryCapture(out var mine));
        try
        {
            using (var image = new Bitmap(40, 30))
            {
                using (var g = Graphics.FromImage(image)) g.Clear(Color.FromArgb(200, 40, 90));
                Clipboard.SetImage(image);
            }

            Assert.True(clipboard.TryCapture(out var before));
            Assert.True(clipboard.TrySetText("a command"));
            Assert.Equal("a command", Clipboard.GetText());
            clipboard.Restore(before);

            Assert.False(Clipboard.ContainsText());
            using var back = Clipboard.GetImage();
            Assert.NotNull(back);
            Assert.Equal(new Size(40, 30), back!.Size);
            Assert.Equal(Color.FromArgb(200, 40, 90).ToArgb(), ((Bitmap)back).GetPixel(20, 15).ToArgb() | unchecked((int)0xFF000000));
        }
        finally { clipboard.Restore(mine); }
    });

    [EndToEndFact]
    public void Clipboard_CopiedFiles_SurviveBeingBorrowed() => Sta.Run(() =>
    {
        using var clipboard = new SystemClipboard();
        Assert.True(clipboard.TryCapture(out var mine));
        try
        {
            var files = new System.Collections.Specialized.StringCollection { Environment.SystemDirectory + "\\notepad.exe" };
            Clipboard.SetFileDropList(files);

            Assert.True(clipboard.TryCapture(out var before));
            Assert.True(clipboard.TrySetText("a command"));
            clipboard.Restore(before);

            Assert.True(Clipboard.ContainsFileDropList());
            Assert.Equal(files[0], Clipboard.GetFileDropList()[0]);
        }
        finally { clipboard.Restore(mine); }
    });
}
