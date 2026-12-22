using System.Linq;
using Xunit;

namespace CmdOps.Tests;

public class CommandDocumentTests
{
    static readonly KeyCombo CtrlAltL = new(KeyMods.Ctrl | KeyMods.Alt, 0x4C);

    static CommandEntry Find(CommandDocument d, string name) => d.Entries.Single(e => e.Name == name);

    // ----- Reading -----

    [Theory]
    [InlineData("# my commands\r\n\r\nDisk = df -h\r\n  Indented   =   x  \r\n[Docker] @ prod\r\nPs = docker ps\r\nnot a command\r\n")]
    [InlineData("A = 1\nB = 2 \n")]            // Unix line ends
    [InlineData("A = 1\r\nB = 2")]            // no line end after the last line
    [InlineData("\r\n\r\nA = 1\r\n\r\n")]     // blank lines at both ends
    [InlineData("")]
    public void ToString_UntouchedFile_ComesOutExactlyAsItWentIn(string text)
        => Assert.Equal(text, CommandDocument.Parse(text).ToString());

    [Fact]
    public void Parse_CommandsBelongToTheHeaderAboveThem()
    {
        var d = CommandDocument.Parse("A = 1\n[Docker]\nB = 2\nC = 3\n[K8s] @ k8s; kubectl\nD = 4");
        Assert.Equal(new[] { "", "Docker", "Docker", "K8s" }, d.Entries.Select(e => e.Group));
        Assert.Equal(new[] { "Docker", "K8s" }, d.Groups.Select(g => g.Name));
        Assert.Empty(d.Groups[0].Match);
        Assert.Equal(new[] { "k8s", "kubectl" }, d.Groups[1].Match);
        Assert.Equal("k8s; kubectl", d.Groups[1].MatchText);
    }

    [Fact]
    public void Parse_AGroupWrittenTwice_IsOneGroup()
    {
        var d = CommandDocument.Parse("[Docker]\nA = 1\n[Git]\nB = 2\n[docker] @ prod\nC = 3");
        Assert.Equal(new[] { "Docker", "Git" }, d.Groups.Select(g => g.Name));
        Assert.Equal(new[] { "prod" }, d.Groups[0].Match);
    }

    [Fact]
    public void Parse_Shortcut_IsSplitFromTheName()
    {
        var e = CommandDocument.Parse("Follow logs | Ctrl+Alt+L = docker logs -f ").Entries.Single();
        Assert.Equal("Follow logs", e.Name);
        Assert.Equal(CtrlAltL, e.Hotkey);
        Assert.Equal("docker logs -f ", e.Text);
    }

    [Theory]
    [InlineData("ps | grep = ps aux | grep x", "ps | grep")]   // not a key combination: part of the name
    [InlineData("Caps | Shift+A = x", "Caps | Shift+A")]       // would swallow a capital A everywhere: not accepted
    [InlineData("| Ctrl+Alt+L = x", "| Ctrl+Alt+L")]           // nothing before the bar: no name to keep
    public void Parse_BarWithoutAUsableShortcut_StaysInTheName(string line, string name)
    {
        var e = CommandDocument.Parse(line).Entries.Single();
        Assert.Equal(name, e.Name);
        Assert.Null(e.Hotkey);
    }

    // Files written before groups existed: these lines were commands then and still are.
    [Theory]
    [InlineData("[x] = y", "[x]")]
    [InlineData("[prod] restart = systemctl restart app", "[prod] restart")]
    public void Parse_NameInBrackets_IsStillACommand(string line, string name)
    {
        var d = CommandDocument.Parse(line);
        Assert.Equal(name, d.Entries.Single().Name);
        Assert.Empty(d.Groups);
    }

    [Fact]
    public void Parse_CommandMayContainBracketsAndAt()
    {
        var d = CommandDocument.Parse("Test = [ -f x ] && echo user@host");
        Assert.Equal("[ -f x ] && echo user@host", d.Entries.Single().Text);
    }

    // ----- Adding -----

    [Fact]
    public void Add_ToAnEmptyFile()
    {
        var d = CommandDocument.Parse("");
        d.Add("Disk", "df -h", "", null);
        Assert.Equal("Disk = df -h\r\n", d.ToString());
    }

    [Fact]
    public void Add_WithoutGroup_GoesAfterTheLastCommandAboveTheGroups()
    {
        var d = CommandDocument.Parse("A = 1\r\n\r\n[Docker]\r\nB = 2\r\n");
        d.Add("C", "3", "", null);
        Assert.Equal("A = 1\r\nC = 3\r\n\r\n[Docker]\r\nB = 2\r\n", d.ToString());
    }

    [Fact]
    public void Add_WithoutGroup_WhenTheFileStartsWithAGroup_GoesAboveIt()
    {
        var d = CommandDocument.Parse("[Docker]\r\nB = 2\r\n");
        d.Add("C", "3", "", null);
        Assert.Equal("C = 3\r\n\r\n[Docker]\r\nB = 2\r\n", d.ToString());
        Assert.Equal("", Find(d, "C").Group);
        Assert.Equal("Docker", Find(d, "B").Group);
    }

    [Fact]
    public void Add_WithoutGroup_StaysBelowTheCommentsAtTheTop()
    {
        var d = CommandDocument.Parse("# top\r\n\r\n[Docker]\r\nB = 2\r\n");
        d.Add("C", "3", "", null);
        Assert.Equal("# top\r\nC = 3\r\n\r\n[Docker]\r\nB = 2\r\n", d.ToString());
    }

    [Fact]
    public void Add_ToAGroup_GoesAtTheEndOfThatGroup_WhateverTheCase()
    {
        var d = CommandDocument.Parse("[Docker]\r\nB = 2\r\n\r\n[Git]\r\nS = git status\r\n");
        var added = d.Add("Logs", "docker logs ", "docker", null);
        Assert.Equal("[Docker]\r\nB = 2\r\nLogs = docker logs \r\n\r\n[Git]\r\nS = git status\r\n", d.ToString());
        Assert.Equal("Docker", added.Group);
    }

    [Fact]
    public void Add_ToANewGroup_StartsItAtTheEnd()
    {
        var d = CommandDocument.Parse("A = 1\r\n");
        d.Add("Pods", "kubectl get pods", "K8s", new KeyCombo(KeyMods.Ctrl | KeyMods.Alt, 0x50));
        Assert.Equal("A = 1\r\n\r\n[K8s]\r\nPods | Ctrl+Alt+P = kubectl get pods\r\n", d.ToString());
    }

    [Fact]
    public void Add_KeepsTheLineEndsOfTheFile()
    {
        var d = CommandDocument.Parse("A = 1\n");
        d.Add("B", "2", "", null);
        Assert.Equal("A = 1\nB = 2\n", d.ToString());
    }

    [Fact]
    public void Add_ToAFileWithoutAFinalLineEnd()
    {
        var d = CommandDocument.Parse("A = 1");
        d.Add("B", "2", "", null);
        Assert.Equal("A = 1\r\nB = 2\r\n", d.ToString());
    }

    [Fact]
    public void Add_ReadsBackTheSame()
    {
        var d = CommandDocument.Parse("");
        d.Add("Follow logs", "docker logs -f --tail 100 ", "Docker", CtrlAltL);
        var e = CommandDocument.Parse(d.ToString()).Entries.Single();
        Assert.Equal("Follow logs", e.Name);
        Assert.Equal("docker logs -f --tail 100 ", e.Text); // the trailing space survives
        Assert.Equal("Docker", e.Group);
        Assert.Equal(CtrlAltL, e.Hotkey);
    }

    // ----- Changing -----

    [Fact]
    public void Update_ChangesOnlyThatLine()
    {
        var d = CommandDocument.Parse("# c\r\nA = 1\r\n  B   =   2\r\n");
        d.Update(Find(d, "A"), "A2", "one ", "", CtrlAltL);
        Assert.Equal("# c\r\nA2 | Ctrl+Alt+L = one \r\n  B   =   2\r\n", d.ToString());
    }

    [Fact]
    public void Update_WithNothingChanged_KeepsTheLineAsWritten()
    {
        var d = CommandDocument.Parse("  A   =   1\r\n");
        d.Update(Find(d, "A"), "A", "1", "", null);
        Assert.Equal("  A   =   1\r\n", d.ToString());
    }

    [Fact]
    public void Update_ToAnotherGroup_MovesTheLine()
    {
        var d = CommandDocument.Parse("[One]\r\nA = 1\r\nB = 2\r\n\r\n[Two]\r\nC = 3\r\n");
        var moved = d.Update(Find(d, "A"), "A", "1", "Two", null);
        Assert.Equal("[One]\r\nB = 2\r\n\r\n[Two]\r\nC = 3\r\nA = 1\r\n", d.ToString());
        Assert.Equal("Two", moved.Group);
    }

    [Fact]
    public void Update_OutOfAGroup_MovesItAboveTheGroups()
    {
        var d = CommandDocument.Parse("X = 0\r\n\r\n[One]\r\nA = 1\r\nB = 2\r\n");
        d.Update(Find(d, "A"), "A", "1", "", null);
        Assert.Equal("X = 0\r\nA = 1\r\n\r\n[One]\r\nB = 2\r\n", d.ToString());
    }

    // ----- Removing -----

    [Fact]
    public void Remove_TakesTheLineOut()
    {
        var d = CommandDocument.Parse("A = 1\r\n# keep\r\nB = 2\r\n");
        d.Remove(Find(d, "A"));
        Assert.Equal("# keep\r\nB = 2\r\n", d.ToString());
    }

    [Fact]
    public void Remove_TheLastCommandOfAGroup_TakesTheGroupToo()
    {
        var d = CommandDocument.Parse("A = 1\r\n\r\n[One]\r\nB = 2\r\n\r\n[Two]\r\nC = 3\r\n");
        d.Remove(Find(d, "B"));
        Assert.Equal("A = 1\r\n\r\n[Two]\r\nC = 3\r\n", d.ToString());
        Assert.Equal(new[] { "Two" }, d.Groups.Select(g => g.Name));
    }

    [Fact]
    public void Remove_TheLastCommandOfTheLastGroup_LeavesNoBlankTail()
    {
        var d = CommandDocument.Parse("A = 1\r\n\r\n[One]\r\nB = 2\r\n");
        d.Remove(Find(d, "B"));
        Assert.Equal("A = 1\r\n", d.ToString());
    }

    [Fact]
    public void Remove_KeepsAGroupThatStillHasComments()
    {
        var d = CommandDocument.Parse("[One]\r\n# note to self\r\nB = 2\r\n");
        d.Remove(Find(d, "B"));
        Assert.Equal("[One]\r\n# note to self\r\n", d.ToString());
    }

    // ----- Reordering -----

    [Fact]
    public void Move_SwapsWithTheNextCommand_AndCommentsStayPut()
    {
        var d = CommandDocument.Parse("A = 1\r\n# c\r\nB = 2\r\n[G]\r\nC = 3\r\n");
        Assert.True(d.Move(Find(d, "A"), 1));
        Assert.Equal("B = 2\r\n# c\r\nA = 1\r\n[G]\r\nC = 3\r\n", d.ToString());
    }

    [Fact]
    public void Move_StopsAtTheEdgeOfTheGroup()
    {
        var d = CommandDocument.Parse("A = 1\r\n[G]\r\nC = 3\r\n");
        Assert.False(d.Move(Find(d, "A"), 1));
        Assert.False(d.Move(Find(d, "A"), -1));
        Assert.False(d.Move(Find(d, "C"), -1));
        Assert.False(d.Move(Find(d, "C"), 1));
        Assert.Equal("A = 1\r\n[G]\r\nC = 3\r\n", d.ToString());
    }

    // ----- Which windows a group belongs to -----

    [Fact]
    public void SetGroupMatch_WritesTheRuleOnTheHeader_AndEmptyRemovesIt()
    {
        var d = CommandDocument.Parse("[Prod]\r\nA = 1\r\n");
        Assert.True(d.SetGroupMatch("prod", " prod-db ;live; "));
        Assert.Equal("[Prod] @ prod-db; live\r\nA = 1\r\n", d.ToString());
        Assert.Equal(new[] { "prod-db", "live" }, d.Groups.Single().Match);

        d.SetGroupMatch("Prod", "");
        Assert.Equal("[Prod]\r\nA = 1\r\n", d.ToString());
    }

    [Fact]
    public void SetGroupMatch_SameRule_LeavesTheHeaderAsWritten()
    {
        var d = CommandDocument.Parse("[ Prod ]   @   prod\r\nA = 1\r\n");
        d.SetGroupMatch("Prod", "prod");
        Assert.Equal("[ Prod ]   @   prod\r\nA = 1\r\n", d.ToString());
    }

    [Fact]
    public void SetGroupMatch_UnknownGroup_ChangesNothing()
    {
        var d = CommandDocument.Parse("A = 1\r\n");
        Assert.False(d.SetGroupMatch("Nope", "x"));
        Assert.Equal("A = 1\r\n", d.ToString());
    }
}

public class GroupRulesTests
{
    static readonly CommandGroup[] Groups =
    {
        new("Plain", new string[0]),
        new("Prod", new[] { "prod-db", "LIVE" }),
        new("VDI", new[] { "vmware-view" }),
        new("Late", new[] { "prod" }),
    };

    [Fact]
    public void Pick_ByWindowTitle_IgnoringCase()
        => Assert.Equal("Prod", GroupRules.Pick(Groups, "root@live-web-01: ~", "WindowsTerminal"));

    [Fact]
    public void Pick_ByProgramName()
        => Assert.Equal("VDI", GroupRules.Pick(Groups, "Desktop 3", "vmware-view"));

    [Fact]
    public void Pick_TheFirstGroupInTheFileWins()
        => Assert.Equal("Prod", GroupRules.Pick(Groups, "ssh prod-db-2", ""));

    [Fact]
    public void Pick_NothingMatches_IsNull()
        => Assert.Null(GroupRules.Pick(Groups, "Notepad", "notepad"));

    [Fact]
    public void Pick_GroupsWithoutRules_AreNeverPicked()
        => Assert.Null(GroupRules.Pick(new[] { new CommandGroup("Plain", new string[0]) }, "Plain", "Plain"));

    [Fact]
    public void Pick_TurkishI_CountsAsTheSameLetter()
        => Assert.Equal("İzmir", GroupRules.Pick(new[] { new CommandGroup("İzmir", new[] { "izmir" }) }, "İZMİR sunucusu", ""));
}

public class HotkeyTableTests
{
    static readonly KeyCombo Search = new(KeyMods.Alt | KeyMods.Shift, 0x20);
    static readonly KeyCombo D = new(KeyMods.Ctrl | KeyMods.Alt, 0x44);
    static readonly KeyCombo L = new(KeyMods.Ctrl | KeyMods.Alt, 0x4C);

    [Fact]
    public void Build_SearchFirst_ThenTheCommandsThatHaveAShortcut()
    {
        var commands = new[] { new CommandEntry("A", "a"), new CommandEntry("B", "b", "", D), new CommandEntry("C", "c", "", L) };
        var table = HotkeyTable.Build(Search, commands, out var conflicts);

        Assert.Equal(new[] { Search, D, L }, table.Select(b => b.Combo));
        Assert.Equal(new[] { null, "B", "C" }, table.Select(b => b.Entry?.Name));
        Assert.Empty(conflicts);
    }

    [Fact]
    public void Build_NoSearchShortcut()
    {
        var table = HotkeyTable.Build(null, new[] { new CommandEntry("B", "b", "", D) }, out _);
        Assert.Equal("B", Assert.Single(table).Entry?.Name);
    }

    [Fact]
    public void Build_SameShortcutTwice_TheFirstWins_AndTheOtherIsReported()
    {
        var commands = new[] { new CommandEntry("B", "b", "", D), new CommandEntry("C", "c", "", D), new CommandEntry("S", "s", "", Search) };
        var table = HotkeyTable.Build(Search, commands, out var conflicts);

        Assert.Equal(new[] { null, "B" }, table.Select(b => b.Entry?.Name));
        Assert.Equal(new[] { "Ctrl+Alt+D", "Alt+Shift+Space" }, conflicts);
    }
}

public class CommandEditingTests
{
    static readonly KeyCombo D = new(KeyMods.Ctrl | KeyMods.Alt, 0x44);
    static readonly CommandEntry[] None = new CommandEntry[0];

    static string? Check(string name, string text, string group = "", KeyCombo? hotkey = null,
        CommandEntry[]? others = null, KeyCombo? search = null)
        => CommandEditing.Validate(name, text, group, hotkey, others ?? None, search);

    [Fact]
    public void Validate_AnOrdinaryCommand_IsFine()
        => Assert.Null(Check("Follow logs", "docker logs -f --tail 100 ", "Docker", D));

    [Theory]
    [InlineData("", "df -h")]
    [InlineData("   ", "df -h")]
    [InlineData("a = b", "df -h")]        // the file splits at the first =
    [InlineData("# note", "df -h")]       // would be read back as a comment
    [InlineData("[x]", "df -h")]          // could be read back as a group
    [InlineData("Logs | Ctrl+Alt+L", "x")] // would be read back as a name with a shortcut
    [InlineData("Disk", "")]
    [InlineData("Disk", "   ")]
    public void Validate_RejectsWhatTheFileWouldReadBackDifferently(string name, string text)
        => Assert.NotNull(Check(name, text));

    [Fact]
    public void Validate_BarInTheName_IsFineWhenNoShortcutFollows()
        => Assert.Null(Check("ps | grep", "ps aux | grep x"));

    [Theory]
    [InlineData("a]b")]
    [InlineData("[a")]
    [InlineData("a=b")]
    [InlineData("a @ b")]
    [InlineData("#a")]
    public void Validate_RejectsGroupNamesThatBreakTheHeader(string group)
        => Assert.NotNull(Check("Disk", "df -h", group));

    [Fact]
    public void Validate_ShortcutNeedsCtrlAltOrWin()
        => Assert.NotNull(Check("Disk", "df -h", hotkey: new KeyCombo(KeyMods.Shift, 0x44)));

    [Fact]
    public void Validate_ShortcutAlreadyUsed_NamesTheOtherCommand()
    {
        var error = Check("Disk", "df -h", hotkey: D, others: new[] { new CommandEntry("Memory", "free -h", "", D) });
        Assert.Contains("Memory", error);
    }

    [Fact]
    public void Validate_ShortcutOfTheSearchBox_IsTaken()
        => Assert.NotNull(Check("Disk", "df -h", hotkey: D, search: D));

    [Fact]
    public void CleanText_OneLine_NoLeadingSpaces_TrailingSpaceKept()
        => Assert.Equal("docker logs -f  --tail 100 ", CommandEditing.CleanText("  docker logs -f \r\n--tail 100 "));
}
