using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using Xunit;

namespace CmdOps.Tests;

public class PanelFormTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "CmdOpsTests-" + Guid.NewGuid().ToString("N"));

    public PanelFormTests() => Directory.CreateDirectory(dir);
    public void Dispose() => Directory.Delete(dir, recursive: true);

    void WriteCommands(params string[] lines)
        => File.WriteAllLines(Path.Combine(dir, CommandFile.UserFileName), lines);

    static string[] Numbered(int count, string text = "echo")
        => Enumerable.Range(1, count).Select(i => $"C{i} = {text} {i}").ToArray();

    static readonly string[] Grouped =
    {
        "Disk = df -h",
        "[Docker]", "Containers = docker ps", "Follow logs | Ctrl+Alt+L = docker logs -f ",
        "[Kubernetes] @ k8s", "Pods = kubectl get pods",
    };

    // Scale 1 unless the test is about scaling: the result must not depend on the monitor the tests run on.
    PanelForm Form(int width = 280, float scale = 1f) => new(dir, new Settings(SendMode.Type, 5, width), scale);

    // Every warning the panel can show must be readable even at the narrowest allowed width.
    [Theory]
    [InlineData(240, 1f)]
    [InlineData(280, 1f)]
    [InlineData(240, 1.5f)]
    public void ShowStatus_EveryMessage_IsFullyVisible(int width, float scale)
    {
        using var form = Form(width, scale);
        foreach (var message in Messages.All)
        {
            form.ShowStatus(message);
            Assert.True(form.StatusFits, $"\"{message}\" is cut off at Width = {width}, scale {scale}");
        }
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(2f)]
    public void Header_TitleFitsAtMinimumWidth(float scale)
    {
        using var form = Form(240, scale);
        Assert.True(form.TitleFits);
    }

    [Fact]
    public void Panel_SizeDoesNotDependOnCommandCount()
    {
        WriteCommands(Numbered(3));
        using var few = Form();
        WriteCommands(Numbered(30));
        using var many = Form();
        Assert.Equal(few.PanelPreferredSize, many.PanelPreferredSize);
    }

    [Fact]
    public void Pages_ShowTenPerPage()
    {
        WriteCommands(Numbered(25));
        using var form = Form();
        Assert.Equal("1 / 3", form.PageLabelText);
        Assert.Equal(Enumerable.Range(1, 10).Select(i => "C" + i), form.VisibleCommandNames);
    }

    [Fact]
    public void Search_FiltersAndResetsPage()
    {
        WriteCommands(Numbered(25).Concat(new[] { "Follow logs = docker logs -f" }).ToArray());
        using var form = Form();
        form.SetSearchText("docker log");
        Assert.Equal("1 / 1", form.PageLabelText);
        Assert.Equal(new[] { "Follow logs" }, form.VisibleCommandNames);
    }

    [Fact]
    public void Reload_KeepsSearch()
    {
        WriteCommands(Numbered(2, "docker logs"));
        using var form = Form();
        form.SetSearchText("docker log");
        Assert.Equal("1 / 1", form.PageLabelText);

        WriteCommands(Numbered(12, "docker logs"));
        form.Reload();
        Assert.Equal("1 / 2", form.PageLabelText);
    }

    // ----- Groups -----

    [Fact]
    public void Groups_NoHeadersInTheFile_OnlyAllAndClipboard()
    {
        WriteCommands(Numbered(3));
        using var form = Form();
        Assert.Equal(new[] { "All", "Clipboard" }, form.GroupChips);
    }

    [Fact]
    public void Groups_OneChipPerGroup_AfterAll()
    {
        WriteCommands(Grouped);
        using var form = Form();
        Assert.Equal(new[] { "All", "Docker", "Kubernetes", "Clipboard" }, form.GroupChips);
        Assert.Equal(new[] { "Disk", "Containers", "Follow logs", "Pods" }, form.VisibleCommandNames);
    }

    [Fact]
    public void Groups_PickingOne_ShowsOnlyItsCommands()
    {
        WriteCommands(Grouped);
        using var form = Form();

        form.SelectGroup("docker");
        Assert.Equal("Docker", form.SelectedGroup);
        Assert.Equal(new[] { "Containers", "Follow logs" }, form.VisibleCommandNames);

        form.SelectGroup("");
        Assert.Equal(4, form.VisibleCommandNames.Length);
    }

    [Fact]
    public void Groups_SearchLooksInEveryGroup()
    {
        WriteCommands(Grouped);
        using var form = Form();
        form.SelectGroup("Docker");

        form.SetSearchText("kubectl");
        Assert.Equal(new[] { "Pods" }, form.VisibleCommandNames);

        form.SetSearchText("");
        Assert.Equal(new[] { "Containers", "Follow logs" }, form.VisibleCommandNames); // back to the chosen group
    }

    [Fact]
    public void Groups_ReloadWithoutTheChosenGroup_GoesBackToAll()
    {
        WriteCommands(Grouped);
        using var form = Form();
        form.SelectGroup("Kubernetes");

        WriteCommands("Disk = df -h", "[Docker]", "Containers = docker ps");
        form.Reload();

        Assert.Equal("", form.SelectedGroup);
        Assert.Equal(new[] { "All", "Docker", "Clipboard" }, form.GroupChips);
    }

    [Fact]
    public void Groups_DoNotChangeTheSizeOfThePanel()
    {
        WriteCommands(Numbered(3));
        using var plain = Form();
        WriteCommands(Grouped);
        using var grouped = Form();
        Assert.Equal(plain.PanelPreferredSize, grouped.PanelPreferredSize);
    }

    // ----- Layout: nothing overlaps, nothing sticks out, at any scale -----

    public static IEnumerable<object[]> Scales()
        => from width in new[] { 240, 280, 420 }
           from scale in new[] { 1f, 1.25f, 1.5f, 2f }
           select new object[] { width, scale };

    [Theory]
    [MemberData(nameof(Scales))]
    public void Layout_EverythingIsInsideThePanel_AndNothingOverlaps(int width, float scale)
    {
        WriteCommands(Grouped.Concat(Numbered(12)).ToArray());
        using var form = Form(width, scale);
        var client = new Rectangle(Point.Empty, form.PanelPreferredSize);
        var places = form.Places().ToList();

        foreach (var place in places)
            Assert.True(client.Contains(place.Value), $"{place.Key} {place.Value} is outside the panel {client}");

        for (var i = 0; i < places.Count; i++)
            for (var j = i + 1; j < places.Count; j++)
                Assert.False(places[i].Value.IntersectsWith(places[j].Value),
                    $"{places[i].Key} {places[i].Value} overlaps {places[j].Key} {places[j].Value}");

        var search = places.Single(p => p.Key == "search").Value;
        Assert.True(search.Width >= 150 * scale, $"the search box is only {search.Width}px wide");
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void Layout_ScalesWithTheMonitor(float scale)
    {
        using var normal = Form(280, 1f);
        using var scaled = Form(280, scale);
        Assert.Equal(normal.PanelPreferredSize.Width * scale, scaled.PanelPreferredSize.Width, 2f);
        Assert.Equal(normal.PanelPreferredSize.Height * scale, scaled.PanelPreferredSize.Height, 2f);
    }

    [Fact]
    public void Layout_MoreGroupsThanFit_KeepsTheChosenOneInView()
    {
        var lines = Enumerable.Range(1, 14).SelectMany(i => new[] { $"[Environment {i}]", $"C{i} = echo {i}" }).ToArray();
        WriteCommands(lines);
        using var form = Form(240);
        var client = new Rectangle(Point.Empty, form.PanelPreferredSize);

        foreach (var group in new[] { "Environment 14", "Environment 7", "Environment 1", "" })
        {
            form.SelectGroup(group);
            var places = form.Places().ToList();
            Assert.Contains(places, p => p.Key == "chip " + (group.Length > 0 ? group : "All"));
            Assert.All(places, p => Assert.True(client.Contains(p.Value), $"{p.Key} is outside the panel"));
            var chips = places.Where(p => p.Key.StartsWith("chip")).ToList();
            for (var i = 0; i < chips.Count; i++)
                for (var j = i + 1; j < chips.Count; j++)
                    Assert.False(chips[i].Value.IntersectsWith(chips[j].Value), $"{chips[i].Key} overlaps {chips[j].Key}");
        }
    }
}

public class PanelStateTests
{
    static readonly Rectangle[] OneScreen = { new(0, 0, 1920, 1040) };
    static readonly Size Panel = new(582, 284);

    [Fact]
    public void Format_ThenParse_GivesTheSameState()
    {
        var state = PanelState.Parse(new PanelState { Location = new Point(-1200, 340), Group = "Docker" }.Format());
        Assert.Equal(new Point(-1200, 340), state.Location);
        Assert.Equal("Docker", state.Group);
    }

    [Theory]
    [InlineData("")]
    [InlineData("X = 10")]            // half a position is no position
    [InlineData("X = ten\nY = 20")]
    public void Parse_WithoutAFullPosition_HasNone(string content)
        => Assert.Null(PanelState.Parse(content).Location);

    [Fact]
    public void SaveAndLoad()
    {
        using var dir = new TempDir();
        Assert.True(new PanelState { Location = new Point(5, 6), Group = "Git" }.TrySave(dir.Path));

        var state = PanelState.Load(dir.Path);
        Assert.Equal(new Point(5, 6), state.Location);
        Assert.Equal("Git", state.Group);
    }

    [Fact]
    public void Load_NoFile_IsEmpty()
    {
        using var dir = new TempDir();
        var state = PanelState.Load(dir.Path);
        Assert.Null(state.Location);
        Assert.Equal("", state.Group);
    }

    [Fact]
    public void TrySave_FolderThatDoesNotExist_ReportsFalse()
        => Assert.False(new PanelState { Location = Point.Empty }.TrySave(Path.Combine(Path.GetTempPath(), "CmdOpsTests-missing-" + Guid.NewGuid().ToString("N"))));

    [Theory]
    [InlineData(1300, 700, true)]
    [InlineData(0, 0, true)]
    [InlineData(1800, 1000, true)]     // most of it hangs off the corner, but the handle can be grabbed
    [InlineData(1900, 700, false)]     // the handle is cut by the right edge
    [InlineData(-50, 700, false)]
    [InlineData(1300, 1030, false)]    // under the taskbar
    [InlineData(2500, 300, false)]     // on a monitor that is no longer there
    public void IsOnScreen_TheHandleHasToBeReachable(int x, int y, bool expected)
        => Assert.Equal(expected, PanelState.IsOnScreen(new Point(x, y), Panel, OneScreen));

    [Fact]
    public void IsOnScreen_SecondMonitorToTheLeft()
    {
        var screens = new[] { new Rectangle(0, 0, 1920, 1040), new Rectangle(-1920, 0, 1920, 1080) };
        Assert.True(PanelState.IsOnScreen(new Point(-1200, 340), Panel, screens));
    }
}

public class CommandEditorFormTests
{
    static readonly KeyCombo Search = new(KeyMods.Alt | KeyMods.Shift, 0x20);
    static readonly KeyCombo CtrlAltL = new(KeyMods.Ctrl | KeyMods.Alt, 0x4C);

    const string Start = "# my commands\r\nDisk = df -h\r\n\r\n[Docker]\r\nContainers = docker ps\r\nFollow logs | Ctrl+Alt+L = docker logs -f \r\n";

    sealed class Rig : IDisposable
    {
        public readonly TempDir Dir = new();
        public readonly CommandEditorForm Editor;
        public int Saves;

        public Rig(string? content = Start)
        {
            if (content != null) Dir.Write(CommandFile.UserFileName, content);
            Editor = new CommandEditorForm(Dir.Path, Search, () => Saves++, 1f);
        }

        public string File => Dir.Read(CommandFile.UserFileName);
        public CommandEntry Entry(string name) => CommandFile.Load(Dir.Path).Single(e => e.Name == name);

        public void Dispose()
        {
            Editor.Dispose();
            Dir.Dispose();
        }
    }

    [Fact]
    public void Opens_ListingEveryCommandUnderItsGroup()
    {
        using var rig = new Rig();
        Assert.Equal(new[] { "Disk", "Containers", "Follow logs" }, rig.Editor.ListedNames);
        Assert.Equal(new[] { "Docker" }, rig.Editor.ListedGroups);
    }

    [Fact]
    public void Add_WritesTheCommand_TellsThePanel_AndClearsForTheNextOne()
    {
        using var rig = new Rig();
        rig.Editor.SetFields("Tail syslog", "tail -f /var/log/syslog ");

        Assert.True(rig.Editor.Save());

        Assert.Equal("# my commands\r\nDisk = df -h\r\nTail syslog = tail -f /var/log/syslog \r\n\r\n[Docker]\r\nContainers = docker ps\r\nFollow logs | Ctrl+Alt+L = docker logs -f \r\n", rig.File);
        Assert.Equal(1, rig.Saves);
        Assert.Contains("Tail syslog", rig.Editor.ListedNames);
        Assert.Equal("", rig.Editor.NameText);
        Assert.Equal("", rig.Editor.CommandText);
    }

    [Fact]
    public void Add_ToANewGroupWithARule_WritesTheHeader()
    {
        using var rig = new Rig();
        rig.Editor.SetFields("Pods", "kubectl get pods -A", group: "Kubernetes", match: "k8s; kubectl",
            hotkey: new KeyCombo(KeyMods.Ctrl | KeyMods.Alt, 0x50));

        Assert.True(rig.Editor.Save());

        Assert.EndsWith("\r\n\r\n[Kubernetes] @ k8s; kubectl\r\nPods | Ctrl+Alt+P = kubectl get pods -A\r\n", rig.File);
        Assert.Equal(new[] { "Docker", "Kubernetes" }, rig.Editor.ListedGroups);
    }

    [Fact]
    public void Add_FirstCommandEver_StartsFromTheExample()
    {
        using var rig = new Rig(content: null);
        rig.Dir.Write(CommandFile.ExampleFileName, "Example = e\r\n");
        using var editor = new CommandEditorForm(rig.Dir.Path, Search, () => { }, 1f);

        editor.SetFields("Mine", "m");
        Assert.True(editor.Save());

        Assert.Equal("Example = e\r\nMine = m\r\n", rig.File);
    }

    [Fact]
    public void Add_MultiLinePaste_BecomesOneLine()
    {
        using var rig = new Rig("");
        rig.Editor.SetFields("Two lines", "echo a\r\necho b");

        Assert.True(rig.Editor.Save());

        Assert.Equal("Two lines = echo a echo b\r\n", rig.File);
    }

    [Theory]
    [InlineData("", "df -h")]
    [InlineData("Disk", "")]
    [InlineData("a = b", "df -h")]
    public void Save_InvalidFields_WritesNothingAndSaysWhy(string name, string text)
    {
        using var rig = new Rig();
        rig.Editor.SetFields(name, text);

        Assert.False(rig.Editor.Save());

        Assert.Equal(Start, rig.File);
        Assert.Equal(0, rig.Saves);
        Assert.NotEqual("", rig.Editor.StatusText);
    }

    [Fact]
    public void Save_ShortcutOfAnotherCommand_IsRefused()
    {
        using var rig = new Rig();
        rig.Editor.SetFields("Other", "x", hotkey: CtrlAltL);

        Assert.False(rig.Editor.Save());
        Assert.Contains("Follow logs", rig.Editor.StatusText);
    }

    [Fact]
    public void Edit_ChangesThatLineOnly()
    {
        using var rig = new Rig();
        rig.Editor.SelectEntry(rig.Entry("Containers"));
        Assert.Equal("docker ps", rig.Editor.CommandText);

        rig.Editor.SetFields("All containers", "docker ps -a", group: "Docker");
        Assert.True(rig.Editor.Save());

        Assert.Equal("# my commands\r\nDisk = df -h\r\n\r\n[Docker]\r\nAll containers = docker ps -a\r\nFollow logs | Ctrl+Alt+L = docker logs -f \r\n", rig.File);
        Assert.Equal("All containers", rig.Editor.NameText); // still on the command that was edited
    }

    [Fact]
    public void Edit_KeepingItsOwnShortcut_IsNotAConflict()
    {
        using var rig = new Rig();
        rig.Editor.SelectEntry(rig.Entry("Follow logs"));

        rig.Editor.SetFields("Follow logs", "docker logs -f --tail 50 ", group: "Docker", hotkey: CtrlAltL);

        Assert.True(rig.Editor.Save());
        Assert.Contains("Follow logs | Ctrl+Alt+L = docker logs -f --tail 50 \r\n", rig.File);
    }

    [Fact]
    public void Edit_GroupWithARule_ShowsTheRule_AndSavingKeepsIt()
    {
        using var rig = new Rig("[Prod] @ prod-db; live\r\nUptime = uptime\r\n");
        rig.Editor.SelectEntry(rig.Entry("Uptime"));
        Assert.Equal("prod-db; live", rig.Editor.MatchText);

        rig.Editor.SetFields("Uptime", "uptime -p", group: "Prod", match: rig.Editor.MatchText);
        Assert.True(rig.Editor.Save());

        Assert.Equal("[Prod] @ prod-db; live\r\nUptime = uptime -p\r\n", rig.File);
    }

    [Fact]
    public void DeleteAll_AsksOnce_ThenKeepsOnlyTheComments_AndABackup()
    {
        using var rig = new Rig();
        rig.Editor.DeleteAll();
        Assert.Equal(Start, rig.File);
        Assert.Contains("3", rig.Editor.DeleteAllText);

        rig.Editor.SelectEntry(rig.Entry("Disk")); // doing something else takes the question back
        rig.Editor.DeleteAll();
        Assert.Equal(Start, rig.File);

        rig.Editor.DeleteAll();
        Assert.Equal("# my commands\r\n", rig.File);
        Assert.Empty(rig.Editor.ListedNames);
        Assert.Equal(Start, rig.Dir.Read(CommandFile.BackupFileName));
        Assert.Equal(1, rig.Saves);
    }

    [Fact]
    public void Delete_AsksOnce_ThenDeletes()
    {
        using var rig = new Rig();
        rig.Editor.SelectEntry(rig.Entry("Disk"));

        rig.Editor.Delete();
        Assert.Equal(Start, rig.File); // the first press only asks

        rig.Editor.Delete();
        Assert.Equal("# my commands\r\n\r\n[Docker]\r\nContainers = docker ps\r\nFollow logs | Ctrl+Alt+L = docker logs -f \r\n", rig.File);
        Assert.Equal(new[] { "Containers", "Follow logs" }, rig.Editor.ListedNames);
        Assert.Equal(Start, rig.Dir.Read(CommandFile.BackupFileName)); // and the previous version is kept
    }

    [Fact]
    public void ChangedInNotepadMeanwhile_TheEditGoesOnTopOfTheNewVersion()
    {
        using var rig = new Rig();
        rig.Editor.SelectEntry(rig.Entry("Disk"));

        // Someone saves the file in another editor while this window is open.
        var path = rig.Dir.File(CommandFile.UserFileName);
        File.WriteAllText(path, Start + "Added elsewhere = whoami\r\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));

        rig.Editor.SetFields("Disk usage", "df -h");
        Assert.True(rig.Editor.Save());

        Assert.Contains("Disk usage = df -h\r\n", rig.File);
        Assert.Contains("Added elsewhere = whoami\r\n", rig.File); // not overwritten by our older copy
    }
}
