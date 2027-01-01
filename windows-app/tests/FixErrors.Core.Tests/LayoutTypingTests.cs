using FixErrors.Core;
using Xunit;

namespace FixErrors.Core.Tests;

public class LayoutTypingTests
{
    private const string En = "qwertyuiop[]asdfghjkl;'zxcvbnm,./`QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>?&";
    private const string Ua = "йцукенгшщзхїфівапролджєячсмитьбю.'ЙЦУКЕНГШЩЗХЇФІВАПРОЛДЖЄЯЧСМИТЬБЮ,?";

    private static void Type(LayoutTyping typing, string text, bool ukrainianLayout = false)
    {
        var (from, to) = ukrainianLayout ? (Ua, En) : (En, Ua);
        foreach (var ch in text)
        {
            var at = from.IndexOf(ch);
            typing.Type(ch, at < 0 ? ch : to[at], !ukrainianLayout);
        }
    }

    private static string? Fixed(string text, bool ukrainianLayout = false)
    {
        var typing = new LayoutTyping();
        Type(typing, text, ukrainianLayout);
        return typing.Find()?.Text;
    }

    [Theory]
    [InlineData("ghbdsn ", "привіт ")]
    [InlineData("Ghbdsn zr cghfdb& ", "Привіт як справи? ")]
    [InlineData("ghbdsn? zr ", "привіт, як ")]
    [InlineData("k.,k. [ks, ", "люблю хліб ")]
    [InlineData("z yt pyf. ", "я не знаю ")]
    [InlineData("I love ghbdsn zr ", "привіт як ")]
    [InlineData("d 2026 hjws ", "в 2026 році ")]
    public void FixesUkrainianTypedInEnglish(string typed, string expected) => Assert.Equal(expected, Fixed(typed));

    [Theory]
    [InlineData("руддщ ", "hello ")]
    [InlineData("Руддщ рщц фку нщг? ", "Hello how are you& ")]
    [InlineData("привіт руддщ ", "hello ")]
    [InlineData("вяшіш вщикн ", "dzisi dobry ")]
    public void FixesLatinTypedInUkrainian(string typed, string expected) => Assert.Equal(expected, Fixed(typed, true));

    [Theory]
    [InlineData("hello ")]
    [InlineData("This is fine. ")]
    [InlineData("git push npm install ")]
    [InlineData("const css html http api ")]
    [InlineData("Dzien dobry, jak sie masz? ")]
    [InlineData("z ")]
    [InlineData("ghbdsn hello ")]
    [InlineData("12:30 ")]
    [InlineData("- ")]
    [InlineData("ghbdsn")]
    [InlineData("ghbdsn  ")]
    [InlineData(" ")]
    [InlineData("")]
    public void LeavesLatinTextAlone(string typed) => Assert.Null(Fixed(typed));

    [Theory]
    [InlineData("привіт ")]
    [InlineData("Все добре, дякую. ")]
    [InlineData("пул реквест на стейджингу ")]
    [InlineData("я ")]
    [InlineData("руддщ світ ")]
    public void LeavesUkrainianTextAlone(string typed) => Assert.Null(Fixed(typed, true));

    [Fact]
    public void OnlyTheWordsInTheSameLayoutAreFixed()
    {
        var typing = new LayoutTyping();
        Type(typing, "Привіт, ось ", ukrainianLayout: true);
        Type(typing, "ghbdsn ");
        Assert.Equal(new LayoutFix("ghbdsn ", "привіт ", true), typing.Find());
    }

    [Fact]
    public void FollowsBackspace()
    {
        var typing = new LayoutTyping();
        Type(typing, "ghbdsnn");
        typing.Backspace();
        Type(typing, " ");
        Assert.Equal("привіт ", typing.Find()?.Text);
    }

    [Fact]
    public void AWordWithAnUnseenStartIsLeftAlone()
    {
        var typing = new LayoutTyping();
        typing.Backspace();
        Type(typing, "ghbdsn ");
        Assert.Null(typing.Find());
        Type(typing, "zr ");
        Assert.Equal("як ", typing.Find()?.Text);
        typing.Clear(partOfWord: true);
        Type(typing, "ghbdsn ");
        Assert.Null(typing.Find());
    }

    [Fact]
    public void AKeyWithoutACounterpartStopsTheFix()
    {
        var typing = new LayoutTyping();
        typing.Type('g', '\0', true);
        Type(typing, "hbdsn ");
        Assert.Null(typing.Find());
    }

    [Fact]
    public void TypingGoesOnAfterAFix()
    {
        var typing = new LayoutTyping();
        Type(typing, "ghbdsn ");
        var fix = typing.Find()!;
        typing.Applied(fix);
        Assert.Null(typing.Find());
        Type(typing, "як ", ukrainianLayout: true);
        Assert.Null(typing.Find());
    }

    [Fact]
    public void AFixCanBeTakenBackOnceUntilSomethingIsTyped()
    {
        LayoutTyping Fresh()
        {
            var typing = new LayoutTyping();
            Type(typing, "ghbdsn ");
            typing.Applied(typing.Find()!);
            return typing;
        }

        var once = Fresh();
        once.Shortcut(1000);
        Assert.Equal(new LayoutFix("привіт ", "ghbdsn  ", false), once.TakeApplied(1100)?.Undo());
        Assert.Null(once.TakeApplied(1100));

        var typed = Fresh();
        Type(typed, "я", ukrainianLayout: true);
        typed.Shortcut(1000);
        Assert.Null(typed.TakeApplied(1100));

        // Another shortcut first, like a paste: the text is not known any more.
        var pasted = Fresh();
        pasted.Shortcut(1000);
        pasted.Shortcut(1100);
        Assert.Null(pasted.TakeApplied(1200));

        var late = Fresh();
        late.Shortcut(1000);
        Assert.Null(late.TakeApplied(5000));

        var clicked = Fresh();
        clicked.Clear();
        Assert.Null(clicked.TakeApplied(1000));
    }

    [Fact]
    public void LongTypingKeepsOnlyTheEnd()
    {
        var typing = new LayoutTyping();
        for (var i = 0; i < 200; i++) Type(typing, "ghbdsn ");
        var fix = typing.Find()!;
        Assert.InRange(fix.Original.Length, 7, 300);
        Assert.StartsWith("привіт", fix.Text.Trim().Split(' ')[^1]);
    }

    [Theory]
    [InlineData("WindowsTerminal", true)]
    [InlineData("KeePassXC.exe", true)]
    [InlineData("chrome", false)]
    [InlineData("", false)]
    public void StaysOutOfTerminalsAndPasswordManagers(string program, bool expected) =>
        Assert.Equal(expected, Catalog.KeepsTypingPrivate(program));

    [Theory]
    [InlineData("chrome", true, true)]
    [InlineData("Firefox.exe", true, true)]
    [InlineData("slack", true, false)]
    [InlineData("slack", false, true)]
    [InlineData("WindowsTerminal", false, false)]
    [InlineData("", true, false)]
    public void WorksInBrowsersWhereTheShortcutsStayOff(string program, bool disabled, bool expected) =>
        Assert.Equal(expected, Catalog.FixesLayoutIn(program, disabled));

    [Fact]
    public void AnUntouchedFixIsGivenOutOnceAndNotAfterAShortcut()
    {
        var typing = new LayoutTyping();
        Type(typing, "ghbdsn ");
        Assert.Null(typing.TakeUntouched());
        typing.Applied(typing.Find()!);
        Assert.Equal("ghbdsn  ", typing.TakeUntouched()?.Undo().Text);
        Assert.Null(typing.TakeUntouched());

        Type(typing, "ghbdsn ");
        typing.Applied(typing.Find()!);
        typing.Shortcut(1000);
        Assert.Null(typing.TakeUntouched());
    }
}
