using System.IO;
using System.Linq;
using Xunit;

namespace CmdOps.Tests;

public class DescriptionTests
{
    const string Start = "# mine\r\n[Stop]\r\n#: Removes containers,\r\n  #:   keeps the data \r\nDown = docker compose down\r\nStop = docker compose stop\r\n";

    static CommandEntry Find(CommandDocument d, string name) => d.Entries.Single(e => e.Name == name);

    // ----- The file -----

    [Fact]
    public void Parse_TheLinesRightAboveACommand_AreItsDescription()
    {
        var d = CommandDocument.Parse(Start);
        Assert.Equal("Removes containers, keeps the data", Find(d, "Down").Description);
        Assert.Equal("docker compose down", Find(d, "Down").Text);
        Assert.Equal("", Find(d, "Stop").Description); // not handed on to the next one
        Assert.Equal(Start, d.ToString());
    }

    [Theory]
    [InlineData("#: lost\r\n\r\nA = 1\r\n")]        // a blank line in between
    [InlineData("#: lost\r\n# note\r\nA = 1\r\n")]  // a comment in between
    [InlineData("#: lost\r\n[G]\r\nA = 1\r\n")]     // above a group
    [InlineData("A = 1\r\n#: lost\r\n")]             // nothing under it
    [InlineData("# : not one\r\nA = 1\r\n")]
    [InlineData("#:\r\nA = 1\r\n")]                  // empty
    public void Parse_OtherwiseItIsAComment_AndTheFileStaysTheSame(string text)
    {
        var d = CommandDocument.Parse(text);
        Assert.Equal("", Find(d, "A").Description);
        Assert.Equal(text, d.ToString());
    }

    [Fact]
    public void Add_WritesItAboveTheCommand_AndReadsBack()
    {
        var d = CommandDocument.Parse("[G]\r\nA = 1\r\n");
        d.Add("B", "2", "G", null, false, "what = B # does");
        Assert.Equal("[G]\r\nA = 1\r\n#: what = B # does\r\nB = 2\r\n", d.ToString());
        Assert.Equal("what = B # does", Find(CommandDocument.Parse(d.ToString()), "B").Description);
    }

    [Fact]
    public void Update_OtherFields_LeavesTheDescriptionLinesAsWritten()
    {
        var d = CommandDocument.Parse(Start);
        var down = Find(d, "Down");
        d.Update(down, "Remove", down.Text, "Stop", null, false, down.Description);
        Assert.Equal(Start.Replace("Down =", "Remove ="), d.ToString());
    }

    [Fact]
    public void Update_ChangesAndRemovesTheDescription()
    {
        var d = CommandDocument.Parse(Start);
        var changed = d.Update(Find(d, "Down"), "Down", "docker compose down", "Stop", null, false, "New");
        Assert.Contains("[Stop]\r\n#: New\r\nDown = docker compose down\r\n", d.ToString());
        d.Update(changed, "Down", "docker compose down", "Stop", null);
        Assert.Contains("[Stop]\r\nDown = docker compose down\r\n", d.ToString());
    }

    [Fact]
    public void TheDescriptionGoesWhereItsCommandGoes()
    {
        var d = CommandDocument.Parse("[G]\r\n#: one\r\nA = 1\r\nB = 2\r\n[H]\r\nC = 3\r\n");
        Assert.True(d.Move(Find(d, "A"), 1));
        Assert.Equal("[G]\r\nB = 2\r\n#: one\r\nA = 1\r\n[H]\r\nC = 3\r\n", d.ToString());

        d.Update(Find(d, "A"), "A", "1", "H", null, false, "one");
        Assert.Equal("[G]\r\nB = 2\r\n[H]\r\nC = 3\r\n#: one\r\nA = 1\r\n", d.ToString());

        d.Remove(Find(d, "A"));
        Assert.Equal("[G]\r\nB = 2\r\n[H]\r\nC = 3\r\n", d.ToString());
    }

    [Fact]
    public void SealSecrets_KeepsTheDescription()
    {
        var d = CommandDocument.Parse("#: for prod\r\nDB | secret = hunter2\r\n");
        d.SealSecrets();
        Assert.Equal("for prod", Find(d, "DB").Description);
        Assert.StartsWith("#: for prod\r\nDB | secret = dpapi:", d.ToString());
    }

    // ----- Search and the panel -----

    [Fact]
    public void Search_LooksInTheDescription_AfterTheNames()
    {
        var all = new[]
        {
            new CommandEntry("Down", "docker compose down -v", description: "Also deletes the volumes"),
            new CommandEntry("Volumes", "docker volume ls"),
            new CommandEntry("DB", "hunter2", secret: true, description: "production login"),
        };
        Assert.Equal(new[] { "Volumes", "Down" }, CommandSearch.Filter(all, "volumes").Select(e => e.Name));
        Assert.Equal(new[] { "Down" }, CommandSearch.Filter(all, "deletes compose").Select(e => e.Name));
        Assert.Equal(new[] { "DB" }, CommandSearch.Filter(all, "production").Select(e => e.Name));
        Assert.Empty(CommandSearch.Filter(all, "production hunter2"));
    }

    [Fact]
    public void Panel_TheTooltipStartsWithTheDescription()
    {
        using var dir = new TempDir();
        dir.Write(CommandFile.UserFileName, "#: Deletes the data too\r\nDown = docker compose down -v\r\nStop = docker compose stop\r\n#: For prod\r\nDB | secret = hunter2\r\n");
        using var form = new PanelForm(dir.Path, Settings.Default, 1f);

        Assert.StartsWith("Deletes the data too\n\ndocker compose down -v\n\n", form.VisibleTips[0]);
        Assert.StartsWith("docker compose stop\n\n", form.VisibleTips[1]);
        Assert.StartsWith("For prod\n\n" + Lang.T.SecretTip, form.VisibleTips[2]);
        Assert.DoesNotContain("hunter2", form.VisibleTips[2]);
        Assert.Equal("docker compose down -v", form.VisibleDetails[0]); // the button still shows the command
    }

    // ----- The settings window -----

    [Fact]
    public void Editor_AddsChangesAndRemovesIt()
    {
        using var dir = new TempDir();
        dir.Write(CommandFile.UserFileName, "");
        using var editor = new CommandEditorForm(dir.Path, null, () => { }, 1f);
        CommandEntry Down() => CommandFile.Load(dir.Path).Single();

        editor.SetFields("Down", "docker compose down", description: "  Keeps the data ");
        Assert.True(editor.Save());
        Assert.Equal("#: Keeps the data\r\nDown = docker compose down\r\n", dir.Read(CommandFile.UserFileName));
        Assert.Equal("", editor.DescriptionText); // cleared for the next command

        editor.SelectEntry(Down());
        Assert.Equal("Keeps the data", editor.DescriptionText);
        editor.SetFields("Down", "docker compose down", description: "Changed");
        Assert.True(editor.Save());
        Assert.Equal("Changed", Down().Description);

        editor.SetFields("Down", "docker compose down");
        Assert.True(editor.Save());
        Assert.Equal("Down = docker compose down\r\n", dir.Read(CommandFile.UserFileName));
    }

    [Fact]
    public void Editor_AnUnsavedDescription_CountsAsAChange()
    {
        using var dir = new TempDir();
        dir.Write(CommandFile.UserFileName, "A = 1\r\nB = 2\r\n");
        using var editor = new CommandEditorForm(dir.Path, null, () => { }, 1f);
        var entries = CommandFile.Load(dir.Path);
        editor.SelectEntry(entries[0]);
        editor.SetFields("A", "1", description: "typed");
        editor.SelectEntry(entries[1]); // moving on saves it
        Assert.Equal("typed", CommandFile.Load(dir.Path)[0].Description);
    }
}
