using Xunit;

namespace CmdOps.Tests;

public class KeyboardTests
{
    [Fact]
    public void ToTypedText_NeverSendsEnter()
        => Assert.Equal("a b c", Keyboard.ToTypedText("a\r\nb\nc"));

    [Fact]
    public void ToTypedText_KeepsSymbolsAndUnicode()
        => Assert.Equal("{{.X}} | $Y 'ş' ≡ ", Keyboard.ToTypedText("{{.X}} | $Y 'ş' ≡ "));
}
