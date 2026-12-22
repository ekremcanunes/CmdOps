using System;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace CmdOps.Tests;

public class CommandFileTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "CmdOpsTests-" + Guid.NewGuid().ToString("N"));

    public CommandFileTests() => Directory.CreateDirectory(dir);
    public void Dispose() => Directory.Delete(dir, recursive: true);

    void WriteBytes(string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(dir, name), bytes);
    void WriteUtf8(string name, string text, bool bom)
    {
        var body = Encoding.UTF8.GetBytes(text);
        WriteBytes(name, bom ? new byte[] { 0xEF, 0xBB, 0xBF }.Concat(body).ToArray() : body);
    }

    [Fact]
    public void Parse_TrimsNameAndLeadingSpaceOfCommand()
    {
        var e = CommandFile.Parse("  Disk usage  =   df -h").Single();
        Assert.Equal("Disk usage", e.Name);
        Assert.Equal("df -h", e.Text);
    }

    [Fact]
    public void Parse_SplitsAtFirstEquals()
        => Assert.Equal("export A=b", CommandFile.Parse("Env = export A=b").Single().Text);

    [Fact]
    public void Parse_SkipsCommentsBlankAndInvalidLines()
        => Assert.Equal(new[] { "A" },
            CommandFile.Parse("# c\n   # c2\n\n   \n= x\nnoequals\nA = b").Select(e => e.Name));

    [Fact]
    public void Parse_KeepsTrailingSpace_DropsCarriageReturn()
    {
        var list = CommandFile.Parse("Follow = docker logs -f \r\nB = c\r\n");
        Assert.Equal("docker logs -f ", list[0].Text);
        Assert.Equal("c", list[1].Text);
    }

    [Fact]
    public void Parse_KeepsQuotesDollarPipesBraces()
        => Assert.Equal("docker ps --format '{{.Names}}' | grep $X",
            CommandFile.Parse("C = docker ps --format '{{.Names}}' | grep $X").Single().Text);

    [Fact]
    public void Load_Utf8WithBom_NameHasNoBom()
    {
        WriteUtf8(CommandFile.UserFileName, "Ab = ş", bom: true);
        var e = CommandFile.Load(dir).Single();
        Assert.Equal("Ab", e.Name);
        Assert.Equal("ş", e.Text);
    }

    [Fact]
    public void Load_Utf8WithoutBom_ReadsNonAscii()
    {
        WriteUtf8(CommandFile.UserFileName, "ş = ğ≡", bom: false);
        Assert.Equal("ğ≡", CommandFile.Load(dir).Single().Text);
    }

    [Fact]
    public void Load_PrefersUserFile_ThenExample()
    {
        WriteUtf8(CommandFile.ExampleFileName, "Example = e", bom: false);
        Assert.Equal("Example", CommandFile.Load(dir).Single().Name);

        WriteUtf8(CommandFile.UserFileName, "Mine = m", bom: false);
        Assert.Equal("Mine", CommandFile.Load(dir).Single().Name);
    }

    [Fact]
    public void Load_NoFiles_ReturnsEmpty()
        => Assert.Empty(CommandFile.Load(dir));

    [Fact]
    public void EnsureUserFile_CopiesExampleOnce_NeverOverwrites()
    {
        WriteUtf8(CommandFile.ExampleFileName, "Example = e", bom: false);

        var path = CommandFile.EnsureUserFile(dir);
        Assert.Equal(Path.Combine(dir, CommandFile.UserFileName), path);
        Assert.Equal("Example = e", File.ReadAllText(path));

        File.WriteAllText(path, "Mine = m");
        CommandFile.EnsureUserFile(dir);
        Assert.Equal("Mine = m", File.ReadAllText(path));
    }

    string PathOf(string name) => Path.Combine(dir, name);

    [Fact]
    public void Save_WritesTheFile_AndKeepsThePreviousVersion()
    {
        WriteUtf8(CommandFile.UserFileName, "# mine\r\nA = 1\r\n", bom: false);
        var document = CommandFile.LoadDocument(dir);
        document.Add("B", "2 ", "", null);

        CommandFile.Save(dir, document);

        Assert.Equal("# mine\r\nA = 1\r\nB = 2 \r\n", File.ReadAllText(PathOf(CommandFile.UserFileName)));
        Assert.Equal("# mine\r\nA = 1\r\n", File.ReadAllText(PathOf(CommandFile.BackupFileName)));
        Assert.False(File.Exists(PathOf(CommandFile.UserFileName + ".tmp")), "the temporary file was left behind");
    }

    [Fact]
    public void Save_FirstEdit_StartsFromTheExample_AndLeavesTheExampleAlone()
    {
        WriteUtf8(CommandFile.ExampleFileName, "Example = e\r\n", bom: false);
        var document = CommandFile.LoadDocument(dir);
        document.Add("Mine", "m", "", null);

        CommandFile.Save(dir, document);

        Assert.Equal("Example = e\r\nMine = m\r\n", File.ReadAllText(PathOf(CommandFile.UserFileName)));
        Assert.Equal("Example = e\r\n", File.ReadAllText(PathOf(CommandFile.ExampleFileName)));
        Assert.False(File.Exists(PathOf(CommandFile.BackupFileName)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_KeepsTheByteOrderMarkAsItWas(bool bom)
    {
        WriteUtf8(CommandFile.UserFileName, "Ş = ğ\r\n", bom);
        var document = CommandFile.LoadDocument(dir);
        document.Add("B", "2", "", null);

        CommandFile.Save(dir, document);

        var bytes = File.ReadAllBytes(PathOf(CommandFile.UserFileName));
        Assert.Equal(bom, bytes.Length > 2 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        Assert.Equal(new[] { "Ş", "B" }, CommandFile.Load(dir).Select(e => e.Name));
    }

    [Fact]
    public void LoadDocument_WhileAnotherProgramHasTheFileOpen_StillReads()
    {
        WriteUtf8(CommandFile.UserFileName, "A = 1", bom: false);
        using (new FileStream(PathOf(CommandFile.UserFileName), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            Assert.Equal("A", CommandFile.Load(dir).Single().Name);
    }
}
