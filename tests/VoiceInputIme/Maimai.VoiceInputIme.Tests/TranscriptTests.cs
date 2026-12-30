using Maimai.Desktop.VoiceInput.Recognition;

namespace Maimai.VoiceInputIme.Tests;

public sealed class TranscriptTests
{
    [Fact]
    public void LatePreviewAndRepeatedFinalNeverDuplicateTheResult()
    {
        var speech = new Transcript();
        speech.Accept(new(EventKind.Started, "1"));
        Assert.Equal("あしたの", speech.Accept(new(EventKind.Preview, "1", "あしたの")));
        Assert.Empty(speech.Confirmed);
        speech.Accept(new(EventKind.Stopped, "1"));
        Assert.Empty(speech.Confirmed);
        speech.Accept(new(EventKind.Completed, "1", "明日の会議"));
        speech.Accept(new(EventKind.Preview, "1", "読替"));
        speech.Accept(new(EventKind.Completed, "1", "重複"));
        Assert.Equal("明日の会議", speech.Confirmed);
        Assert.Equal("明日の会議", speech.Close());
    }

    [Fact]
    public void DisplayOrderIsSpeechOrderEvenWhenFinalsAreReversed()
    {
        var speech = new Transcript();
        speech.Accept(new(EventKind.Started, "9"));
        speech.Accept(new(EventKind.Started, "10"));
        speech.Accept(new(EventKind.Completed, "10", "は午後です。"));
        Assert.Empty(speech.Confirmed);
        speech.Accept(new(EventKind.Completed, "9", "明日の会議"));
        Assert.Equal("明日の会議は午後です。", speech.Confirmed);
        Assert.Equal("明日の会議は午後です。", speech.Close());
    }

    [Fact]
    public void MissingFinalDoesNotCommitPartialText()
    {
        var speech = new Transcript();
        Assert.Empty(speech.Close());
        speech.Accept(new(EventKind.Started, "1"));
        speech.Accept(new(EventKind.Completed, "1", "最初の文"));
        speech.Accept(new(EventKind.Started, "2"));
        speech.Accept(new(EventKind.Preview, "2", "途中の文"));
        Assert.Equal("最初の文", speech.Confirmed);
        Assert.Throws<InvalidDataException>(() => speech.Close());
        Assert.Throws<InvalidDataException>(() => speech.Accept(new(EventKind.Completed, "3", "順序不明")));
    }

    [Fact]
    public void EmptyTurnUnlocksTheFollowingFinalWithoutCommittingTheNextPreview()
    {
        var speech = new Transcript();
        foreach (string id in new[] { "30", "20", "10", "9" }) speech.Accept(new(EventKind.Started, id));
        speech.Accept(new(EventKind.Completed, "30", "最初。"));
        speech.Accept(new(EventKind.Completed, "10", "その次。"));
        speech.Accept(new(EventKind.Preview, "9", "まだ話している"));
        Assert.Equal("最初。", speech.Confirmed);
        speech.Accept(new(EventKind.Completed, "20", ""));
        Assert.Equal("最初。その次。", speech.Confirmed);
        speech.Accept(new(EventKind.Completed, "9", "終わり。"));
        Assert.Equal("最初。その次。終わり。", speech.Close());
    }

    [Fact]
    public void ControlCharactersAreRemovedWithoutGeneratingCommands()
    {
        var speech = new Transcript();
        speech.Accept(new(EventKind.Started, "1"));
        speech.Accept(new(EventKind.Completed, "1", "  取消\r\n句点\t読点\u2028 "));
        Assert.Equal("取消句点読点", speech.Close());
    }
}
