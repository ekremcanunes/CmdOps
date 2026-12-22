using System.Linq;
using Xunit;

namespace CmdOps.Tests;

public class TypedTextTests
{
    [Fact]
    public void Parse_NeverSendsEnter()
        => Assert.Equal("a b c", TypedText.Parse("a\r\nb\nc").Text);

    [Fact]
    public void Parse_KeepsSymbolsAndUnicode()
        => Assert.Equal("{{.X}} | $Y 'ş' ≡ ", TypedText.Parse("{{.X}} | $Y 'ş' ≡ ").Text);

    [Fact]
    public void Parse_CursorMarker_IsTakenOut_AndCounted()
    {
        var t = TypedText.Parse("docker exec -it {cursor} bash");
        Assert.Equal("docker exec -it  bash", t.Text);
        Assert.Equal(5, t.CursorBack); // " bash"
    }

    [Fact]
    public void Parse_CursorMarkerAtTheEnd_NeedsNoMove()
        => Assert.Equal(0, TypedText.Parse("docker logs -f {cursor}").CursorBack);

    [Fact]
    public void Parse_NoMarker_NoMove()
        => Assert.Equal(0, TypedText.Parse("df -h").CursorBack);

    [Fact]
    public void Parse_CursorMarker_CountsAnEmojiAsOneStep()
        => Assert.Equal(2, TypedText.Parse("a{cursor}😀b").CursorBack);

    [Fact]
    public void Parse_OnlyTheFirstMarkerCounts()
    {
        var t = TypedText.Parse("{cursor}a{cursor}");
        Assert.Equal("a{cursor}", t.Text);
        Assert.Equal(9, t.CursorBack);
    }

    [Fact]
    public void Parse_WithoutMarkers_KeepsTheTextAsItIs()
    {
        var t = TypedText.Parse("x{cursor}y", markers: false);
        Assert.Equal("x{cursor}y", t.Text);
        Assert.Equal(0, t.CursorBack);
    }
}

public class TypingPlanTests
{
    sealed class OneKeyLayout : IKeyLayout
    {
        readonly char c;
        readonly KeyChord chord;
        public OneKeyLayout(char c, KeyChord chord) { this.c = c; this.chord = chord; }
        public bool TryMap(char ch, out KeyChord result) { result = chord; return ch == c; }
    }

    static KeyStroke Sc(ushort scan, bool up, bool extended = false) => KeyStroke.ScanCode(scan, extended, up);

    [Fact]
    public void Unicode_OneStepPerCharacter_DownThenUp()
    {
        var plan = TypingPlan.Unicode(TypedText.Parse("aş"));
        Assert.Equal(2, plan.Steps.Count);
        Assert.Equal(new[] { KeyStroke.Character('a', false), KeyStroke.Character('a', true) }, plan.Steps[0].Strokes);
        Assert.Equal(new[] { KeyStroke.Character('ş', false), KeyStroke.Character('ş', true) }, plan.Steps[1].Strokes);
    }

    [Fact]
    public void Unicode_BothHalvesOfAnEmoji_GoOutTogether()
    {
        var plan = TypingPlan.Unicode(TypedText.Parse("😀"));
        Assert.Equal(4, Assert.Single(plan.Steps).Strokes.Length);
    }

    [Fact]
    public void Unicode_CursorMarker_PressesLeftAfterwards()
    {
        var plan = TypingPlan.Unicode(TypedText.Parse("ab{cursor}cd"));
        Assert.Equal(6, plan.Steps.Count); // a b c d, then Left twice
        var left = plan.Steps[5].Strokes;
        Assert.Equal(new[] { KeyStroke.Named(0x25, 0x4B, true, false), KeyStroke.Named(0x25, 0x4B, true, true) }, left);
    }

    [Fact]
    public void Keys_ShiftedCharacter_HoldsShiftAroundTheKey()
    {
        var plan = TypingPlan.Keys(TypedText.Parse("{"), UsKeyLayout.Instance, out var error);
        Assert.Null(error);
        Assert.Equal(new[] { Sc(0x2A, false), Sc(0x1A, false), Sc(0x1A, true), Sc(0x2A, true) }, Assert.Single(plan!.Steps).Strokes);
    }

    [Fact]
    public void Keys_CharacterTheKeyboardDoesNotHave_TypesNothing()
    {
        var plan = TypingPlan.Keys(TypedText.Parse("ls ş"), UsKeyLayout.Instance, out var error);
        Assert.Null(plan);
        Assert.Equal(Messages.CannotType('ş'), error);
    }

    [Fact]
    public void Keys_AltGrCharacter_HoldsRightAlt()
    {
        var layout = new OneKeyLayout('{', new KeyChord(0x08, altGr: true));
        var plan = TypingPlan.Keys(TypedText.Parse("{"), layout, out _);
        Assert.Equal(new[] { Sc(0x38, false, true), Sc(0x08, false), Sc(0x08, true), Sc(0x38, true, true) }, plan!.Steps[0].Strokes);
    }

    [Fact]
    public void Keys_DeadKey_IsFollowedBySpace()
    {
        var layout = new OneKeyLayout('^', new KeyChord(0x04, shift: true, dead: true));
        var strokes = TypingPlan.Keys(TypedText.Parse("^"), layout, out _)!.Steps[0].Strokes;
        Assert.Equal(new[] { Sc(0x39, false), Sc(0x39, true) }, strokes.Skip(strokes.Length - 2));
    }

    [Fact]
    public void Keys_CursorMarker_PressesLeftAsAKeyPosition()
    {
        var plan = TypingPlan.Keys(TypedText.Parse("a{cursor}b"), UsKeyLayout.Instance, out _);
        Assert.Equal(new[] { Sc(0x4B, false, true), Sc(0x4B, true, true) }, plan!.Steps[2].Strokes);
    }

    [Fact]
    public void Paste_CtrlV()
    {
        var plan = TypingPlan.Paste(new KeyCombo(KeyMods.Ctrl, 0x56), 0, _ => 0x2F);
        Assert.Equal(new[]
        {
            KeyStroke.Named(0x11, 0x1D, false, false), KeyStroke.Named(0x56, 0x2F, false, false),
            KeyStroke.Named(0x56, 0x2F, false, true), KeyStroke.Named(0x11, 0x1D, false, true),
        }, Assert.Single(plan.Steps).Strokes);
        Assert.Equal(0, plan.Steps[0].PauseAfterMs);
    }

    [Fact]
    public void Paste_ShiftInsert_MarksInsertAsExtended()
    {
        Assert.True(KeyCombo.TryParse("Shift+Insert", out var combo));
        var strokes = TypingPlan.Paste(combo, 0, _ => 0x52).Steps[0].Strokes;
        Assert.Equal(new[]
        {
            KeyStroke.Named(0x10, 0x2A, false, false), KeyStroke.Named(0x2D, 0x52, true, false),
            KeyStroke.Named(0x2D, 0x52, true, true), KeyStroke.Named(0x10, 0x2A, false, true),
        }, strokes);
    }

    [Fact]
    public void Paste_CtrlShiftV_ReleasesInReverseOrder()
    {
        Assert.True(KeyCombo.TryParse("Ctrl+Shift+V", out var combo));
        var keys = TypingPlan.Paste(combo, 0, _ => 0x2F).Steps[0].Strokes.Select(s => (s.Key, s.IsUp));
        Assert.Equal(new[] { ((ushort)0x11, false), ((ushort)0x10, false), ((ushort)0x56, false), ((ushort)0x56, true), ((ushort)0x10, true), ((ushort)0x11, true) }, keys);
    }

    [Fact]
    public void Paste_WithCursorMarker_WaitsForThePasteThenMovesLeft()
    {
        var plan = TypingPlan.Paste(Settings.DefaultPasteKey, 3, _ => 0x2F);
        Assert.Equal(4, plan.Steps.Count);
        Assert.Equal(TypingPlan.PasteSettleMs, plan.Steps[0].PauseAfterMs);
    }
}
