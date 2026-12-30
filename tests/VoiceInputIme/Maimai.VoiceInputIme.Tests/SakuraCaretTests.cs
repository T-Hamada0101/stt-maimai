namespace Maimai.VoiceInputIme.Tests;

public sealed class SakuraCaretTests
{
    private static readonly Focus View = new(51, 52, 11, 12, 1041, Field.Sakura);
    private static readonly SakuraCaret Point = new(53, "無題", 0, 0, 2, 30, 7, 6);
    private static readonly EditorTarget Target = new(View, 1, 0, 0, 18, 30) { Sakura = Point };

    [Theory]
    [InlineData("TextEditorWindowWP177", "SakuraView177", true)]
    [InlineData("TextEditorWindowM64WP182", "SakuraView182", true)]
    [InlineData("TextEditorWindowWP177", "Edit", false)]
    [InlineData("#32770", "SakuraView177", false)]
    [InlineData("TextEditorWindowWP177", "SakuraView178", false)]
    [InlineData("TextEditorWindowWP", "SakuraView", false)]
    [InlineData("TextEditorWindowWPA", "SakuraViewA", false)]
    public void OnlyTheMatchingMainWindowAndBodyAreCandidates(string window, string edit, bool valid) =>
        Assert.Equal(valid, SakuraCaret.IsBody(window, edit));

    [Fact]
    public void AcceptsAnInsertionPointInTheMiddleOfJapaneseText()
    {
        Assert.True(Target.Allows("今日は晴れです。"));
        Assert.True(Target.Allows("=記号"));
        Assert.False((Target with { Sakura = null }).Allows("音声"));
        Assert.NotEqual(Target, Target with { X = 20 });
        Assert.NotEqual(Target, Target with { Sakura = Point with { ScrollY = 20 } });
        Assert.NotEqual(Target, Target with { Sakura = Point with { ScrollX = 5 } });
        Assert.NotEqual(Target, Target with { Sakura = Point with { Caption = "別の文書" } });
        Assert.DoesNotContain(Point.Caption, Point.ToString());
        Assert.DoesNotContain(Point.Caption, Target.ToString());
    }

    [Theory]
    [InlineData("例.txt (ビューモード)", false)]
    [InlineData("例.txt (上書き禁止)", false)]
    [InlineData("例.txt 【キーマクロの記録中】", false)]
    [InlineData("例.txt(更新) - サクラエディタ", true)]
    public void GuardsViewOnlyDocumentsAndMacroRecording(string caption, bool expected) =>
        Assert.Equal(expected, SakuraCaret.Editable(caption));

    [Theory]
    [InlineData(52, 2, 30, 0, true)]
    [InlineData(52, 12, 30, 0, false)]
    [InlineData(52, 0, 30, 0, false)]
    [InlineData(52, 2, 0, 0, false)]
    [InlineData(52, 2, 30, 52, false)]
    [InlineData(44, 2, 30, 0, false)]
    public void RejectsBlockCaretsMissingCaretsAndMouseSelection(int window, int width,
        int height, int capture, bool expected)
    {
        Native.Gui gui = new() { Caret = window, Right = width, Bottom = height, Capture = capture };
        Assert.Equal(expected, SakuraCaret.IsInsertionPoint(View.Edit, gui));
    }

    [Fact]
    public void DistinguishesAnEmptyStatusFromSelectionAndReadFailure()
    {
        Assert.Equal(0, SakuraCaret.StatusLength(0x01000000));
        Assert.Equal(27, SakuraCaret.StatusLength(0x0100001b));
        Assert.Equal(6, SakuraCaret.StatusLength(6));
        Assert.Null(SakuraCaret.StatusLength(null));
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("一行\n二行")]
    [InlineData("文字\t列")]
    [InlineData("\u2028")]
    [InlineData("　")]
    public void NeverPassesControlTextToTheEditor(string text) => Assert.False(Target.Allows(text));

    [Fact]
    public void RequiresCaretAdvanceInTheSameViewAndHandlesWrappingAndScrolling()
    {
        var after = Target with { Sakura = Point with { Caption = "無題(更新)" }, X = 64 };
        Assert.True(SakuraCaret.HasAdvanced(Target, after));
        Assert.True(SakuraCaret.HasAdvanced(Target, Target with { X = 0, Y = 60 }));
        Assert.True(SakuraCaret.HasAdvanced(Target, Target with { Sakura = Point with { ScrollY = 1 } }));
        Assert.True(SakuraCaret.HasAdvanced(Target, Target with { Sakura = Point with { ScrollX = 4 } }));
        Assert.False(SakuraCaret.HasAdvanced(Target, Target));
        Assert.False(SakuraCaret.HasAdvanced(Target, null));
        Assert.False(SakuraCaret.HasAdvanced(Target, after with { Focus = View with { Edit = 42 } }));
        Assert.False(SakuraCaret.HasAdvanced(Target, after with { Ime = 0 }));
        Assert.False(SakuraCaret.HasAdvanced(Target, after with { Sakura = Point with { NextCharLabelLength = 0 } }));
        Assert.False(SakuraCaret.HasAdvanced(Target, after with { X = 12 }));
    }
}
