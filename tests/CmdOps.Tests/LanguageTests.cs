using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace CmdOps.Tests;

/// <summary>The language is one setting for the whole app, so tests that change it can't run next to others.</summary>
[CollectionDefinition("language", DisableParallelization = true)]
public class LanguageCollection { }

[Collection("language")]
public class LanguageTests : IDisposable
{
    public LanguageTests() => Lang.Set(Language.English);
    public void Dispose() => Lang.Set(Language.English);

    static IEnumerable<PropertyInfo> AllTexts() => typeof(Texts).GetProperties().Where(p => p.PropertyType == typeof(string));
    static string Get(PropertyInfo p, Language l) => (string)p.GetValue(Texts.For(l))!;

    // Examples that are the same in both languages on purpose.
    static readonly string[] SameInBoth = { nameof(Texts.GroupHint), nameof(Texts.MatchHint) };

    [Fact]
    public void EveryText_IsTranslated()
    {
        Assert.True(AllTexts().Count() > 80);
        var missing = AllTexts().Where(p => !SameInBoth.Contains(p.Name) && Get(p, Language.English) == Get(p, Language.Turkish));
        Assert.Empty(missing.Select(p => p.Name));
        Assert.All(AllTexts(), p => Assert.NotEqual("", Get(p, Language.Turkish)));
    }

    [Fact]
    public void EveryText_HasTheSamePlaceholdersInBothLanguages()
    {
        static string Marks(string s) => string.Join(",", Regex.Matches(s, @"\{(\d|cursor)\}").Cast<Match>().Select(m => m.Value).Distinct().OrderBy(v => v));
        foreach (var p in AllTexts())
            Assert.True(Marks(Get(p, Language.English)) == Marks(Get(p, Language.Turkish)), p.Name + " has different placeholders");
    }

    [Theory]
    [InlineData("tr", Language.Turkish)]
    [InlineData("TURKISH", Language.Turkish)]
    [InlineData("Türkçe", Language.Turkish)]
    [InlineData("en", Language.English)]
    [InlineData("English", Language.English)]
    public void TryParse_KnownNames(string text, Language expected)
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            Assert.True(Lang.TryParse(text, out var language));
            Assert.Equal(expected, language);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void State_RemembersTheLanguage_AndNoneMeansFollowWindows()
    {
        Assert.Equal(Language.Turkish, PanelState.Parse(new PanelState { Language = Language.Turkish }.Format()).Language);
        Assert.Null(PanelState.Parse(new PanelState().Format()).Language);
        Assert.Null(PanelState.Parse("Language = Klingon").Language);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void Panel_EveryWarningFits_InTurkish(float scale)
    {
        Lang.Set(Language.Turkish);
        using var dir = new TempDir();
        using var form = new PanelForm(dir.Path, new Settings(SendMode.Type, 5, 240), scale);
        foreach (var message in Messages.All)
        {
            form.ShowStatus(message);
            Assert.True(form.StatusFits, $"\"{message}\" is cut off");
        }
    }

    [Fact]
    public void Panel_SwitchesLanguageInPlace()
    {
        using var dir = new TempDir();
        dir.Write(CommandFile.UserFileName, "[Docker]\r\nPs = docker ps\r\n");
        using var form = new PanelForm(dir.Path, Settings.Default, 1f);
        Assert.Equal("Type", form.ModeText);

        form.SetLanguage(Language.Turkish);
        Assert.Equal("Yaz", form.ModeText);
        Assert.Equal(new[] { "Tümü", "Docker", "Pano" }, form.GroupChips);
        Assert.Contains("sağ tıklayın", form.VisibleTips.Single());

        form.SetLanguage(Language.English);
        Assert.Equal(new[] { "All", "Docker", "Clipboard" }, form.GroupChips);
    }

    [Fact]
    public void Editor_SwitchesLanguage_AndKeepsWhatIsTyped()
    {
        using var dir = new TempDir();
        using var editor = new CommandEditorForm(dir.Path, null, () => { }, 1f);
        editor.SetFields("Disk", "df -h", group: "Sys");

        Lang.Set(Language.Turkish);
        editor.ApplyTexts();

        Assert.Equal("Yeni komut", editor.Heading);
        Assert.Equal("Disk", editor.NameText);
        Assert.Equal("df -h", editor.CommandText);
        Assert.False(dir.Has(CommandFile.UserFileName), "half-typed text was saved by switching the language");
    }

    public static IEnumerable<object[]> Windows()
        => from language in new[] { Language.English, Language.Turkish }
           from scale in new[] { 1f, 1.25f, 1.5f, 2f }
           from secret in new[] { false, true }
           select new object[] { language, scale, secret };

    [Theory]
    [MemberData(nameof(Windows))]
    public void Editor_NothingOverlaps_AndNothingIsCutOff(Language language, float scale, bool secret)
    {
        Lang.Set(language);
        using var dir = new TempDir();
        dir.Write(CommandFile.UserFileName, "[Docker]\r\nPs = docker ps\r\n[Kubernetes] @ k8s\r\nPods = kubectl get pods\r\n");
        using var editor = new CommandEditorForm(dir.Path, null, () => { }, scale);
        editor.SetFields("x", "y", secret: secret);
        var client = new Rectangle(Point.Empty, editor.ClientSize);
        var places = editor.Places().ToList();

        foreach (var place in places) Assert.True(client.Contains(place.Value), $"{place.Key} {place.Value} is outside {client}");
        for (var i = 0; i < places.Count; i++)
            for (var j = i + 1; j < places.Count; j++)
                Assert.False(places[i].Value.IntersectsWith(places[j].Value),
                    $"{places[i].Key} {places[i].Value} overlaps {places[j].Key} {places[j].Value}");
        Assert.Empty(editor.CutOffButtons);
    }

    [Fact]
    public void Tooltips_WrapLongExplanations()
    {
        using var ui = new Ui(1f);
        foreach (var language in new[] { Language.English, Language.Turkish })
            foreach (var p in AllTexts().Where(p => p.Name.EndsWith("Info") || p.Name.EndsWith("Tip")))
                Assert.True(DarkToolTip.Measure(Get(p, language), ui).Width <= 340, p.Name + " is too wide");
    }
}
