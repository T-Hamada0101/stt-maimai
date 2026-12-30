using Maimai.Desktop.VoiceInput.Recognition;

namespace Maimai.VoiceInputIme.Tests;

public sealed class GeminiPromptTests
{
    private static readonly Focus Chrome = new(42, 51, 100, 5, 1041, Field.Chromium);
    private static readonly ChatPrompt Prompt = new(ChatApp.Gemini, "1.3", "1.2", "Gemini Chrome :: 新しい会話",
        "https://gemini.google.com/glic");

    [Theory]
    [InlineData("https://gemini.google.com/glic", true)]
    [InlineData("https://gemini.google.com/glic/?hl=ja", true)]
    [InlineData("https://gemini.google.com/glic/thread", true)]
    [InlineData("https://gemini.google.com/app", false)]
    [InlineData("https://gemini.google.com/glic2", false)]
    [InlineData("http://gemini.google.com/glic", false)]
    [InlineData("https://gemini.google.com.example.org/glic", false)]
    [InlineData("https://gemini.google.com:8080/glic", false)]
    [InlineData("https://example.org@gemini.google.com/glic", false)]
    [InlineData("about:blank", false)]
    [InlineData("/glic", false)]
    public void RequiresTheSidePanelDocument(string location, bool expected)
    {
        Assert.Equal(expected, ChatPrompt.IsSidePanel(Prompt.Title, location));
        Assert.False(ChatPrompt.IsSidePanel("Gemini", location));
    }

    [Theory]
    [InlineData("タブを追加するには「@」を入力します")]
    [InlineData("コネクタを指定するには「@」を入力します")]
    public void OnlyTheEmptyHintIsIgnored(string hint)
    {
        var empty = Prompt.At(Chrome, 1, "", "");
        Assert.Equal(empty, Prompt.At(Chrome, 1, "", hint));
        Assert.Equal(empty, Prompt.At(Chrome, 1, hint, ""));
        Assert.NotEqual(empty, Prompt.At(Chrome, 1, " ", hint));
    }

    [Fact]
    public void ConfirmsOnlyTheFinalTranscriptOnceAtTheSameCaret()
    {
        var speech = new Transcript();
        speech.Accept(new(EventKind.Started, "1"));
        speech.Accept(new(EventKind.Preview, "1", "プレビュー"));
        speech.Accept(new(EventKind.Completed, "1", "音声"));
        speech.Accept(new(EventKind.Started, "2"));
        speech.Accept(new(EventKind.Completed, "2", "認識結果"));
        string final = speech.Close();
        var original = Prompt.At(Chrome, 1, "左 ", " 右");
        var inserted = Prompt.At(Chrome, 1, "左 音声認識結果", " 右");
        Assert.True(original.Allows(final));
        Assert.True(original.MatchesWrittenText(inserted, final));
        Assert.False(original.MatchesWrittenText(null, final));
        Assert.False(original.MatchesWrittenText(inserted, "プレビュー"));
        Assert.False(original.MatchesWrittenText(Prompt.At(Chrome, 1, "左 " + final + final, " 右"), final));
        Assert.False(original.MatchesWrittenText(Prompt.At(Chrome, 1, "左 " + final, "右"), final));
        Assert.False(original.MatchesWrittenText(inserted with { Offset = 0 }, final));
        Assert.False(original.MatchesWrittenText(inserted with { Ime = 0 }, final));
        Assert.False(original.MatchesWrittenText(inserted with { Focus = Chrome with { Edit = 99 } }, final));
        Assert.False(original.MatchesWrittenText(inserted with { Prompt = Prompt with { DocumentId = "別文書" } }, final));
        Assert.False(original.MatchesWrittenText(inserted with { Prompt = Prompt with { ElementId = "別の欄" } }, final));
        Assert.False(original.MatchesWrittenText(inserted with { Prompt = Prompt with { Title = "Gemini Chrome :: 別の会話" } }, final));
        Assert.False(original.MatchesWrittenText(inserted with { Prompt = Prompt with { Location = Prompt.Location + "/2" } }, final));
        Assert.DoesNotContain(final, inserted.ToString());
        Assert.DoesNotContain(Prompt.Title, Prompt.ToString());
    }

    [Fact]
    public void NoCommandsOrUnverifiedChromeFields()
    {
        var empty = Prompt.At(Chrome, 0, "", "");
        Assert.False((empty with { Prompt = null }).Allows("本文"));
        foreach (string invalid in new[] { "", " ", "送信\r", "\n", "改行\r\n次", "①\t②", "\u001b", "\u2028", "\u2029" })
        {
            Assert.False(empty.Allows(invalid));
            Assert.Equal(new WriteResult(Delivery.Held), ChatPrompt.Insert(empty, invalid, default));
        }
        Assert.True(empty.Allows("送信という言葉。"));
        Assert.True(empty.Allows("+1"));
        Assert.True(empty.Allows(new string('日', 1024)));
        Assert.False(empty.Allows(new string('日', 1025)));
        var full = Prompt.At(Chrome, 1, new string('左', 4094), "右");
        Assert.True(full.Allows("中"));
        Assert.False(full.Allows("真中"));
    }

    [Fact]
    public async Task ChangedPromptNeverReachesTheWriteStep()
    {
        var initial = Prompt.At(Chrome, 1, "前", "後");
        var moved = Prompt.At(Chrome, 1, "", "前後");
        Assert.Equal(new WriteResult(Delivery.Held), await TargetCheck.FinishAsync(initial, "文", () => initial != moved,
            () => Assert.Fail("入力先が変わった状態での書き込み"), default));
    }
}
