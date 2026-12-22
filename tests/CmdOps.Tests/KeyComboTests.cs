using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Xunit;

namespace CmdOps.Tests;

public class KeyComboTests
{
    [Theory]
    [InlineData("Ctrl+Alt+D", KeyMods.Ctrl | KeyMods.Alt, 0x44)]
    [InlineData("ctrl + alt + d", KeyMods.Ctrl | KeyMods.Alt, 0x44)]
    [InlineData("Control+Shift+V", KeyMods.Ctrl | KeyMods.Shift, 0x56)]
    [InlineData("Shift+Insert", KeyMods.Shift, 0x2D)]
    [InlineData("shift+ins", KeyMods.Shift, 0x2D)]
    [InlineData("Alt+Shift+Space", KeyMods.Alt | KeyMods.Shift, 0x20)]
    [InlineData("Win+F12", KeyMods.Win, 0x7B)]
    [InlineData("Ctrl+PgDn", KeyMods.Ctrl, 0x22)]
    [InlineData("F5", KeyMods.None, 0x74)]
    public void TryParse_ReadsModifiersAndKey(string text, KeyMods mods, int key)
    {
        Assert.True(KeyCombo.TryParse(text, out var combo));
        Assert.Equal(mods, combo.Mods);
        Assert.Equal(key, combo.Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl++")]
    [InlineData("Ctrl+Foo")]
    [InlineData("Hyper+A")]
    [InlineData("grep")]
    public void TryParse_RejectsWhatIsNotAKeyCombination(string text)
        => Assert.False(KeyCombo.TryParse(text, out _));

    // CapsLock on a Turkish keyboard writes SHİFT and İNSERT with a dotted İ.
    [Fact]
    public void TryParse_TurkishLetters_AreTheSameKeys()
    {
        Assert.True(KeyCombo.TryParse("SHİFT+İNSERT", out var upper));
        Assert.True(KeyCombo.TryParse("shıft+ınsert", out var lower));
        Assert.Equal(new KeyCombo(KeyMods.Shift, 0x2D), upper);
        Assert.Equal(upper, lower);
    }

    [Fact]
    public void TryParse_TurkishCulture_StillReadsI()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            Assert.True(KeyCombo.TryParse("shift+insert", out var combo));
            Assert.Equal("Shift+Insert", combo.ToString());
            Assert.True(KeyCombo.TryParse("Ctrl+Alt+I", out var i));
            Assert.Equal(0x49, i.Key);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Theory]
    [InlineData("ctrl+alt+d", "Ctrl+Alt+D")]
    [InlineData("shift+CTRL+v", "Ctrl+Shift+V")]
    [InlineData("alt+shift+space", "Alt+Shift+Space")]
    [InlineData("win+shift+alt+ctrl+pgup", "Ctrl+Alt+Shift+Win+PageUp")]
    [InlineData("escape", "Esc")]
    public void ToString_IsTheTidySpelling_AndReadsBack(string text, string tidy)
    {
        Assert.True(KeyCombo.TryParse(text, out var combo));
        Assert.Equal(tidy, combo.ToString());
        Assert.True(KeyCombo.TryParse(tidy, out var again));
        Assert.Equal(combo, again);
    }

    [Theory]
    [InlineData("Ctrl+D", true)]
    [InlineData("Alt+D", true)]
    [InlineData("Win+D", true)]
    [InlineData("Shift+D", false)] // would swallow a capital D everywhere
    [InlineData("D", false)]
    [InlineData("F5", false)]
    public void IsGlobal_NeedsCtrlAltOrWin(string text, bool global)
    {
        Assert.True(KeyCombo.TryParse(text, out var combo));
        Assert.Equal(global, combo.IsGlobal);
    }

    [Fact]
    public void TryFromKeys_ReadsAKeyPress()
    {
        Assert.True(KeyCombo.TryFromKeys(Keys.Control | Keys.Alt | Keys.L, out var combo));
        Assert.Equal("Ctrl+Alt+L", combo.ToString());
    }

    [Fact]
    public void TryFromKeys_AModifierAlone_IsNotACombination()
    {
        Assert.False(KeyCombo.TryFromKeys(Keys.Control | Keys.ControlKey, out _));
        Assert.False(KeyCombo.TryFromKeys(Keys.Shift | Keys.ShiftKey, out _));
    }
}

public class KeyLayoutTests
{
    [Fact]
    public void Us_HasEveryPrintableAsciiCharacter()
    {
        var missing = Enumerable.Range(0x20, 0x7F - 0x20).Select(i => (char)i)
            .Where(c => !UsKeyLayout.Instance.TryMap(c, out _)).ToArray();
        Assert.Empty(missing);
    }

    [Theory]
    [InlineData('a', 0x1E, false)]
    [InlineData('A', 0x1E, true)]
    [InlineData('1', 0x02, false)]
    [InlineData('!', 0x02, true)]
    [InlineData('0', 0x0B, false)]
    [InlineData('-', 0x0C, false)]
    [InlineData('_', 0x0C, true)]
    [InlineData('p', 0x19, false)]
    [InlineData('{', 0x1A, true)]
    [InlineData(']', 0x1B, false)]
    [InlineData('\'', 0x28, false)]
    [InlineData('"', 0x28, true)]
    [InlineData('`', 0x29, false)]
    [InlineData('~', 0x29, true)]
    [InlineData('\\', 0x2B, false)]
    [InlineData('|', 0x2B, true)]
    [InlineData('m', 0x32, false)]
    [InlineData('/', 0x35, false)]
    [InlineData('?', 0x35, true)]
    [InlineData(' ', 0x39, false)]
    public void Us_KnownKeys(char c, int scan, bool shift)
    {
        Assert.True(UsKeyLayout.Instance.TryMap(c, out var chord));
        Assert.Equal(scan, chord.Scan);
        Assert.Equal(shift, chord.Shift);
        Assert.False(chord.AltGr);
        Assert.False(chord.Dead);
    }

    [Theory]
    [InlineData('ş')]
    [InlineData('İ')]
    [InlineData('€')]
    [InlineData('\n')]
    public void Us_HasNoKeyForOtherCharacters(char c)
        => Assert.False(UsKeyLayout.Instance.TryMap(c, out _));

    // The built-in table against Windows' own US layout, on machines that have it installed.
    [InstalledLayoutFact(0x0409)]
    public void Us_AgreesWithTheWindowsUsLayout()
    {
        var windows = new LocalKeyLayout(InstalledLayoutFactAttribute.Find(0x0409));
        foreach (var c in Enumerable.Range(0x20, 0x7F - 0x20).Select(i => (char)i))
        {
            Assert.True(UsKeyLayout.Instance.TryMap(c, out var ours));
            Assert.True(windows.TryMap(c, out var theirs), "Windows has no key for " + c);
            Assert.True(ours.Scan == theirs.Scan && ours.Shift == theirs.Shift && !theirs.AltGr && !theirs.Dead,
                $"'{c}': table says scan {ours.Scan:X2} shift {ours.Shift}, Windows says scan {theirs.Scan:X2} shift {theirs.Shift}");
        }
    }

    [Fact]
    public void Local_SpaceIsTheSpaceBar_OnAnyLayout()
    {
        var layout = new LocalKeyLayout(NativeMethods.GetKeyboardLayout(0));
        Assert.True(layout.TryMap(' ', out var chord));
        Assert.Equal(0x39, chord.Scan);
        Assert.False(chord.Shift || chord.AltGr || chord.Dead);
    }

    // Turkish Q: { is AltGr+7, and ^ (Shift+3) is an accent key that needs a Space after it.
    [InstalledLayoutFact(0x041F)]
    public void Local_TurkishQ_AltGrAndDeadKeys()
    {
        var layout = new LocalKeyLayout(InstalledLayoutFactAttribute.Find(0x041F));

        Assert.True(layout.TryMap('{', out var brace));
        Assert.Equal(0x08, brace.Scan); // the 7 key
        Assert.True(brace.AltGr);
        Assert.False(brace.Dead);

        Assert.True(layout.TryMap('^', out var caret));
        Assert.Equal(0x04, caret.Scan); // the 3 key
        Assert.True(caret.Shift);
        Assert.True(caret.Dead);

        Assert.True(layout.TryMap('ş', out var s));
        Assert.False(s.Shift || s.AltGr || s.Dead);
    }
}
