using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace CmdOps.Tests;

public class CommandSearchTests
{
    static CommandEntry E(string name, string text) => new(name, text);

    static readonly IReadOnlyList<CommandEntry> Sample = new[]
    {
        E("Disk usage", "df -h"),
        E("Containers", "docker ps"),
        E("Follow logs", "docker logs -f"),
    };

    static string[] Names(IEnumerable<CommandEntry> list) => list.Select(e => e.Name).ToArray();

    [Fact]
    public void Filter_EmptyQuery_ReturnsAllInFileOrder()
    {
        Assert.Equal(Names(Sample), Names(CommandSearch.Filter(Sample, "")));
        Assert.Equal(Names(Sample), Names(CommandSearch.Filter(Sample, null)));
    }

    [Fact]
    public void Filter_WhitespaceQuery_ReturnsAll()
        => Assert.Equal(Names(Sample), Names(CommandSearch.Filter(Sample, "   ")));

    [Fact]
    public void Filter_MatchesNameOrCommand()
    {
        Assert.Equal(new[] { "Containers" }, Names(CommandSearch.Filter(Sample, "ps")));      // in the command
        Assert.Equal(new[] { "Disk usage" }, Names(CommandSearch.Filter(Sample, "usage")));   // in the name
    }

    [Fact]
    public void Filter_AllWordsMustMatch()
        => Assert.Equal(new[] { "Follow logs" }, Names(CommandSearch.Filter(Sample, "docker log")));

    [Fact]
    public void Filter_ExtraSpaces_SplitIntoWords()
        => Assert.Equal(new[] { "Follow logs" }, Names(CommandSearch.Filter(Sample, " docker   log ")));

    [Fact]
    public void Filter_NameMatchesFirst_ThenFileOrder()
    {
        var list = new[] { E("Disk", "df -h | grep log"), E("Logs", "docker logs"), E("Old logs", "journalctl") };
        Assert.Equal(new[] { "Logs", "Old logs", "Disk" }, Names(CommandSearch.Filter(list, "log")));
    }

    [Fact]
    public void Filter_TurkishCulture_MatchesIgnoringCase()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            // A culture-sensitive ToLower would turn "LIST" into "lıst" and find nothing.
            Assert.Equal(new[] { "list files" }, Names(CommandSearch.Filter(new[] { E("list files", "ls") }, "LIST")));
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    // Turkish dotted/dotless i: OrdinalIgnoreCase alone only folds ASCII, so these used to find nothing.
    [Theory]
    [InlineData("tr-TR", "LİST", "list files")]     // CapsLock on a Turkish keyboard
    [InlineData("tr-TR", "izin", "İzinler")]        // Turkish button name with İ
    [InlineData("tr-TR", "KULLANIM", "Kullanım")]   // Turkish button name with ı
    [InlineData("tr-TR", "kullanim", "Kullanım")]
    [InlineData("", "LİST", "list files")]          // invariant culture
    [InlineData("", "izin", "İzinler")]
    public void Filter_TurkishDottedAndDotlessI_Match(string culture, string query, string name)
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            Assert.Equal(new[] { name }, Names(CommandSearch.Filter(new[] { E(name, "echo"), E("other", "x") }, query)));
        }
        finally { CultureInfo.CurrentCulture = old; }
    }
}
