using System;
using System.IO;
using System.Linq;
using Xunit;

namespace CmdOps.Tests;

public class SecretBoxTests
{
    [Theory]
    [InlineData("hunter2")]
    [InlineData(" spaces at both ends ")]
    [InlineData("şifre=ğ|{cursor}#\"'")]
    public void Protect_ThenUnprotect_GivesTheSameText(string plain)
    {
        var stored = SecretBox.Protect(plain);
        Assert.StartsWith(SecretBox.Prefix, stored);
        Assert.DoesNotContain(plain, stored);
        Assert.True(SecretBox.TryUnprotect(stored, out var back));
        Assert.Equal(plain, back);
    }

    [Fact]
    public void Protect_SameTextTwice_LooksDifferent() // equal passwords must not be recognisable in the file
        => Assert.NotEqual(SecretBox.Protect("hunter2"), SecretBox.Protect("hunter2"));

    [Theory]
    [InlineData("dpapi:not base64!")]
    [InlineData("dpapi:")]
    [InlineData("dpapi:AAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // base64, but not something this account encrypted
    public void TryUnprotect_DamagedOrForeign_IsRefused(string stored)
    {
        Assert.False(SecretBox.TryUnprotect(stored, out var plain));
        Assert.Equal("", plain);
    }

    [Fact]
    public void TryUnprotect_WrittenByHand_IsReturnedAsItIs()
    {
        Assert.True(SecretBox.TryUnprotect("hunter2", out var plain));
        Assert.Equal("hunter2", plain);
    }
}

public class SecretFileTests
{
    static readonly KeyCombo CtrlAltP = new(KeyMods.Ctrl | KeyMods.Alt, 0x50);

    /// <summary>The text must not be readable in any file of the folder, backup and leftovers included.</summary>
    internal static void AssertNowhere(string dir, string plain)
    {
        foreach (var file in Directory.GetFiles(dir))
            Assert.False(File.ReadAllText(file).Contains(plain), Path.GetFileName(file) + " still shows the secret");
    }

    [Theory]
    [InlineData("DB | secret = x", null)]
    [InlineData("DB | SECRET = x", null)]
    [InlineData("DB | Ctrl+Alt+P | secret = x", "Ctrl+Alt+P")]
    [InlineData("DB | secret | Ctrl+Alt+P = x", "Ctrl+Alt+P")]
    public void Parse_SecretMark(string line, string? hotkey)
    {
        var e = CommandDocument.Parse(line).Entries.Single();
        Assert.Equal("DB", e.Name);
        Assert.True(e.IsSecret);
        Assert.Equal(hotkey, e.Hotkey?.ToString());
        Assert.Equal("x", e.Text);
    }

    [Theory]
    [InlineData("show | secrets = x", "show | secrets")]
    [InlineData("| secret = x", "| secret")]
    [InlineData("secret = x", "secret")]
    public void Parse_OtherTextAfterABar_IsPartOfTheName(string line, string name)
    {
        var e = CommandDocument.Parse(line).Entries.Single();
        Assert.Equal(name, e.Name);
        Assert.False(e.IsSecret);
    }

    [Fact]
    public void Add_ReadsBackTheSame()
    {
        var stored = SecretBox.Protect("hunter2");
        var d = CommandDocument.Parse("");
        d.Add("DB", stored, "Prod", CtrlAltP, secret: true);

        Assert.Equal("[Prod]\r\nDB | Ctrl+Alt+P | secret = " + stored + "\r\n", d.ToString().TrimStart('\r', '\n'));
        var e = CommandDocument.Parse(d.ToString()).Entries.Single();
        Assert.True(e.IsSecret);
        Assert.Equal(CtrlAltP, e.Hotkey);
        Assert.Equal(stored, e.Text);
    }

    [Fact]
    public void Save_SecretWrittenByHand_IsEncrypted_AndNoReadableCopyIsKept()
    {
        using var dir = new TempDir();
        dir.Write(CommandFile.UserFileName, "A = 1\r\nDB | secret = hunter2\r\n");
        dir.Write(CommandFile.BackupFileName, "DB = hunter2\r\n"); // from before it was marked as a secret

        var document = CommandFile.LoadDocument(dir.Path);
        document.Add("B", "2", "", null);
        CommandFile.Save(dir.Path, document);

        AssertNowhere(dir.Path, "hunter2");
        var secret = CommandFile.Load(dir.Path).Single(e => e.Name == "DB");
        Assert.True(SecretBox.TryUnprotect(secret.Text, out var plain));
        Assert.Equal("hunter2", plain);
    }

    [Fact]
    public void Save_AfterThat_KeepsBackupsAgain()
    {
        using var dir = new TempDir();
        dir.Write(CommandFile.UserFileName, "DB | secret = hunter2\r\n");
        var document = CommandFile.LoadDocument(dir.Path);
        CommandFile.Save(dir.Path, document);
        Assert.False(dir.Has(CommandFile.BackupFileName));

        document.Add("B", "2", "", null);
        CommandFile.Save(dir.Path, document);

        Assert.True(dir.Has(CommandFile.BackupFileName));
        AssertNowhere(dir.Path, "hunter2");
    }

    [Fact]
    public void Search_FindsASecretByName_NeverByItsText()
    {
        var all = new[] { new CommandEntry("DB password", "hunter2", "", null, secret: true), new CommandEntry("Echo", "echo hunter2") };
        Assert.Equal(new[] { "Echo" }, CommandSearch.Filter(all, "hunter2").Select(e => e.Name));
        Assert.Equal(new[] { "DB password" }, CommandSearch.Filter(all, "password").Select(e => e.Name));
        Assert.Empty(CommandSearch.Filter(all, "db hunter2"));
    }
}

public class SecretSendingTests
{
    static readonly IntPtr Target = FakeSink.Target;

    static (TextSender sender, FakeSink sink, FakeClipboard clipboard, Func<string?> status) Rig(SendMode mode)
    {
        var sink = new FakeSink();
        var clipboard = new FakeClipboard { Text = "what I had copied" };
        string? status = null;
        var sender = new TextSender(sink, clipboard, new FakeClock(), s => status = s, background: false) { Mode = mode };
        return (sender, sink, clipboard, () => status);
    }

    [Fact]
    public void PasteMode_TypesTheSecretInstead_AndLeavesTheClipboardAlone()
    {
        var (sender, sink, clipboard, _) = Rig(SendMode.Paste);
        sink.BeforeSend = _ => Assert.Equal("what I had copied", clipboard.Text);

        sender.Send("hunter2", Target, markers: false, secret: true);

        Assert.Equal("hunter2", sink.Typed);
        Assert.Equal(0, clipboard.Restores);
        Assert.Equal(SendMode.Paste, sender.Mode); // only this once
    }

    [Fact]
    public void CursorMarkerInsideAPassword_IsJustText()
    {
        var (sender, sink, _, _) = Rig(SendMode.Type);
        sender.Send("a{cursor}b", Target, markers: true, secret: true);
        Assert.Equal("a{cursor}b", sink.Typed);
        Assert.Equal(0, sink.LeftPresses);
    }

    [Fact]
    public void KeysMode_CharacterTheKeyboardLacks_IsNotNamed()
    {
        var (sender, sink, _, status) = Rig(SendMode.Keys);
        sender.Send("pa§word", Target, markers: false, secret: true);
        Assert.Empty(sink.Sent);
        Assert.Equal(Messages.CannotTypeSecret, status());
        Assert.DoesNotContain("§", status());
    }
}

public class SecretWindowTests
{
    const string Plain = "hunter2-ğ";

    sealed class Rig : IDisposable
    {
        public readonly TempDir Dir = new();
        public CommandEditorForm Editor;

        public Rig(string content)
        {
            Dir.Write(CommandFile.UserFileName, content);
            Editor = new CommandEditorForm(Dir.Path, null, () => { }, 1f);
        }

        public CommandEntry Entry(string name) => CommandFile.Load(Dir.Path).Single(e => e.Name == name);
        public string PlainOf(string name) { Assert.True(SecretBox.TryUnprotect(Entry(name).Text, out var p)); return p; }
        public void Dispose() { Editor.Dispose(); Dir.Dispose(); }
    }

    static string Line(string name, string plain) => name + " | secret = " + SecretBox.Protect(plain) + "\r\n";

    [Fact]
    public void Panel_ShowsDots_AndTheTooltipSaysNothing()
    {
        using var dir = new TempDir();
        dir.Write(CommandFile.UserFileName, "Disk = df -h\r\n" + Line("DB", Plain) + "By hand | secret = " + Plain + "\r\n");
        using var form = new PanelForm(dir.Path, Settings.Default, 1f);

        Assert.Equal(new[] { "df -h", SecretBox.Mask, SecretBox.Mask }, form.VisibleDetails);
        Assert.All(form.VisibleTips, tip => Assert.DoesNotContain(Plain, tip));
        Assert.All(form.VisibleTips, tip => Assert.DoesNotContain(SecretBox.Prefix, tip));
    }

    [Fact]
    public void Editor_AddsASecret_Encrypted()
    {
        using var rig = new Rig("Disk = df -h\r\n");
        rig.Editor.SetFields("DB", Plain, group: "Prod", secret: true);

        Assert.True(rig.Editor.Save());

        SecretFileTests.AssertNowhere(rig.Dir.Path, Plain);
        Assert.True(rig.Entry("DB").IsSecret);
        Assert.Equal(Plain, rig.PlainOf("DB"));
        Assert.Equal("", rig.Editor.SecretText); // cleared for the next command
        Assert.False(rig.Editor.IsSecret);
    }

    [Fact]
    public void Editor_OpensASecretHidden_AndTheEyeShowsIt()
    {
        using var rig = new Rig(Line("DB", Plain) + Line("Other", "x"));
        rig.Editor.SelectEntry(rig.Entry("DB"));

        Assert.True(rig.Editor.SecretIsHidden);
        Assert.Equal("", rig.Editor.CommandText); // the ordinary box, which would show it, stays empty

        rig.Editor.PressEye();
        Assert.False(rig.Editor.SecretIsHidden);
        Assert.Equal(Plain, rig.Editor.SecretText);

        rig.Editor.SelectEntry(rig.Entry("Other"));
        Assert.True(rig.Editor.SecretIsHidden); // the next one starts hidden again
    }

    [Fact]
    public void Editor_RenamingASecret_KeepsTheStoredValue()
    {
        using var rig = new Rig(Line("DB", Plain));
        var before = rig.Entry("DB").Text;
        rig.Editor.SelectEntry(rig.Entry("DB"));

        rig.Editor.SetFields("DB prod", rig.Editor.SecretText, secret: true);
        Assert.True(rig.Editor.Save());

        Assert.Equal(before, rig.Entry("DB prod").Text);
    }

    [Fact]
    public void Editor_ChangingASecret_StoresTheNewOne()
    {
        using var rig = new Rig(Line("DB", Plain));
        rig.Editor.SelectEntry(rig.Entry("DB"));
        rig.Editor.SetFields("DB", "new one", secret: true);
        Assert.True(rig.Editor.Save());
        Assert.Equal("new one", rig.PlainOf("DB"));
        SecretFileTests.AssertNowhere(rig.Dir.Path, "new one");
    }

    [Fact]
    public void Editor_TurningACommandIntoASecret_LeavesNoReadableCopy()
    {
        using var rig = new Rig("DB = " + Plain + "\r\n");
        rig.Editor.SetFields("Other", "x");
        Assert.True(rig.Editor.Save()); // makes a backup that shows the password
        Assert.Contains(Plain, rig.Dir.Read(CommandFile.BackupFileName));

        rig.Editor.SelectEntry(rig.Entry("DB"));
        rig.Editor.SetFields("DB", Plain, secret: true);
        Assert.True(rig.Editor.Save());

        SecretFileTests.AssertNowhere(rig.Dir.Path, Plain);
        Assert.Equal(Plain, rig.PlainOf("DB"));
    }

    [Fact]
    public void Editor_SecretFromAnotherPc_SurvivesARename()
    {
        const string foreign = "dpapi:AAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        using var rig = new Rig("DB | secret = " + foreign + "\r\n");
        rig.Editor.SelectEntry(rig.Entry("DB"));
        Assert.Equal("", rig.Editor.SecretText);

        rig.Editor.SetFields("DB old", "", secret: true);
        Assert.True(rig.Editor.Save());
        Assert.Equal(foreign, rig.Entry("DB old").Text);
    }

    [Fact]
    public void Editor_EmptySecret_IsRefused()
    {
        using var rig = new Rig(Line("DB", Plain));
        rig.Editor.SetFields("New", "", secret: true);
        Assert.False(rig.Editor.Save());

        rig.Editor.SetFields("", "", secret: false);
        rig.Editor.SelectEntry(rig.Entry("DB"));
        rig.Editor.SetFields("DB", "", secret: true); // emptied, not left alone
        Assert.False(rig.Editor.Save());
        Assert.Equal(Plain, rig.PlainOf("DB"));
    }

    [Fact]
    public void Editor_TurningTheSecretOff_IsAnOrdinaryCommandAgain()
    {
        using var rig = new Rig(Line("Echo", "echo hi"));
        rig.Editor.SelectEntry(rig.Entry("Echo"));
        rig.Editor.SetFields("Echo", "echo hi", secret: false);
        Assert.True(rig.Editor.Save());
        Assert.Equal("Echo = echo hi\r\n", rig.Dir.Read(CommandFile.UserFileName));
    }

    // ----- + and ✎ open the same window, but not in the same state -----

    [Fact]
    public void Editor_HeadingTellsNewFromEdit()
    {
        using var rig = new Rig("Disk = df -h\r\n");
        Assert.Equal(Lang.T.NewCommand, rig.Editor.Heading);
        rig.Editor.SelectEntry(rig.Entry("Disk"));
        Assert.Contains("Disk", rig.Editor.Heading);
    }

    [Fact]
    public void Editor_OpeningAnotherCommand_DoesNotThrowAwayWhatWasTyped()
    {
        using var rig = new Rig("Disk = df -h\r\nMem = free -h\r\n");
        rig.Editor.SetFields("Half done", ""); // can't be saved yet

        rig.Editor.SelectEntry(rig.Entry("Mem"));
        Assert.Equal("Half done", rig.Editor.NameText);
        Assert.NotEqual("", rig.Editor.StatusText);

        rig.Editor.SetFields("Done", "echo ok"); // now it can: it is saved on the way
        rig.Editor.SelectEntry(rig.Entry("Mem"));
        Assert.Equal("Mem", rig.Editor.NameText);
        Assert.Equal("echo ok", rig.Entry("Done").Text);
    }
}
