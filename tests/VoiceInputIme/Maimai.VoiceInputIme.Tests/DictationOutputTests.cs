namespace Maimai.VoiceInputIme.Tests;

public sealed class DictationOutputTests
{
    private static readonly Focus Chrome = new(42, 51, 100, 5, 1041, Field.Chromium);
    private static readonly ChatPrompt Prompt = new(ChatApp.Gemini, "1.3", "1.2", "Gemini Chrome :: 新しい会話",
        "https://gemini.google.com/glic");
    private static readonly EditorTarget Draft = Prompt.At(Chrome, 1, "左", "右");

    [Fact]
    public void StreamingRequiresAnEnabledKeyboardSessionInASupportedEditor()
    {
        foreach (var field in new[] { Field.Chromium, Field.Sakura, Field.Notepad })
        {
            Assert.True(DictationOutput.CanStream(field, true, true));
            Assert.False(DictationOutput.CanStream(field, false, true));
            Assert.False(DictationOutput.CanStream(field, true, false));
        }
        Assert.False(DictationOutput.CanStream(null, true, true));
        Assert.False(DictationOutput.CanStream(Field.Terminal, true, true));
        Assert.False(DictationOutput.CanStream(Field.Grid, true, true));
        Assert.False(DictationOutput.CanStream(Field.CellEditor, true, true));
    }

    [Fact]
    public async Task ConsecutiveIdenticalPhrasesAreInsertedOnceEachAtTheVerifiedPosition()
    {
        var output = new DictationOutput(Draft);
        var writes = new List<string>();
        var current = Draft;
        Task<WriteResult> Write(EditorTarget at, string text)
        {
            Assert.True(output.Busy);
            Assert.Equal(current, at);
            writes.Add(text);
            current = Prompt.At(Chrome, 1, current.Before + text, "右");
            Assert.True(at.MatchesWrittenText(current, text));
            return Task.FromResult(new WriteResult(Delivery.Inserted, current));
        }
        await output.AppendAsync("はい。", Write);
        Assert.Equal("続きの候補", output.Remaining("はい。続きの候補"));
        await output.AppendAsync("はい。", Write);
        await output.AppendAsync("はい。はい。", Write);
        await output.AppendAsync("はい。はい。次。終わり。", Write);
        await output.AppendAsync("はい。はい。次。終わり。", Write);
        Assert.Equal(new[] { "はい。", "はい。", "次。終わり。" }, writes);
        Assert.Equal(Prompt.At(Chrome, 1, "左はい。はい。次。終わり。", "右"), output.Target);
        Assert.False(output.Busy);
    }

    [Fact]
    public async Task StopDuringAWriteUsesTheConfirmedCaretAndDoesNotRepeatTheFirstPhrase()
    {
        var output = new DictationOutput(Draft);
        var gate = new TaskCompletionSource<WriteResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = output.AppendAsync("先頭。", (_, _) => gate.Task);
        Assert.True(output.Busy);
        Assert.False(output.HasWritten);
        Assert.Equal(Draft, output.Target);
        Assert.Equal("先頭。次。", output.Remaining("先頭。次。"));
        var verified = Prompt.At(Chrome, 1, "左先頭。", "右");
        gate.SetResult(new(Delivery.Inserted, verified));
        await first;
        Assert.False(output.Busy);
        await output.AppendAsync("先頭。次。", (at, delta) =>
        {
            Assert.Equal(verified, at);
            Assert.Equal("次。", delta);
            return Task.FromResult(new WriteResult(Delivery.Inserted, Prompt.At(Chrome, 1, "左先頭。次。", "右")));
        });
        Assert.Empty(output.Remaining("先頭。次。"));
    }

    [Fact]
    public async Task AFailedWriteStopsTheRoundEvenIfTheUserReturnsToTheSameField()
    {
        foreach (var failure in new[] { Delivery.Held, Delivery.Unknown })
        {
            var output = new DictationOutput(Draft);
            var after = Prompt.At(Chrome, 1, "左先頭。", "右");
            await output.AppendAsync("先頭。", (_, _) => Task.FromResult(new WriteResult(Delivery.Inserted, after)));
            int attempts = 0;
            Task<WriteResult> Write(EditorTarget target, string text)
            {
                Assert.Equal(after, target);
                attempts++;
                return Task.FromResult(new WriteResult(failure));
            }
            await output.AppendAsync("先頭。保留。", Write);
            await output.AppendAsync("先頭。保留。続き。", Write);
            Assert.Equal(1, attempts);
            Assert.True(output.Blocked);
            Assert.Equal(failure, output.Last);
            Assert.Equal("保留。続き。", output.Remaining("先頭。保留。続き。"));
        }
    }

    [Fact]
    public async Task NoTargetOrCommandsCannotReachTheEditor()
    {
        foreach (var text in new[] { "改行\n", "タブ\t", "送信\r", new string('声', 1025) })
        {
            var output = new DictationOutput(Draft);
            await output.AppendAsync(text, (_, _) => throw new InvalidOperationException());
            Assert.True(output.Blocked);
            Assert.Equal(text, output.Remaining(text));
        }
        var history = new DictationOutput(null);
        await history.AppendAsync("記録", (_, _) => throw new InvalidOperationException());
        Assert.Equal("記録", history.Remaining("記録"));
    }

    [Fact]
    public async Task LimitsStillApplyAcrossMultipleAppends()
    {
        foreach (var original in new[] { Draft, Prompt.At(Chrome, 1, new string('左', 4094), "右") })
        {
            var output = new DictationOutput(original);
            string first = original == Draft ? new string('声', 1024) : "声";
            await output.AppendAsync(first, (at, text) =>
                Task.FromResult(new WriteResult(Delivery.Inserted, Prompt.At(Chrome, 1, at.Before + text, "右"))));
            Assert.True(output.HasWritten);
            await output.AppendAsync(first + "外", (_, _) => throw new InvalidOperationException());
            Assert.True(output.Blocked);
            Assert.Equal("外", output.Remaining(first + "外"));
        }
    }

    [Fact]
    public async Task LostInputKeepsOnlyTheUnverifiedTailAndNextRoundStartsEmpty()
    {
        var history = new VoiceHistory();
        var old = new DictationOutput(Draft);
        var at = Draft;
        string confirmed = "";
        foreach (var words in new[] { "一文目。", "二文目。", "三文目。" })
        {
            confirmed += words;
            await old.AppendAsync(confirmed, (target, part) =>
            {
                Assert.Equal(words, part);
                at = Prompt.At(Chrome, 1, target.Before + part, "右");
                return Task.FromResult(new WriteResult(Delivery.Inserted, at));
            });
        }
        confirmed += "反映済み。未入力。";
        await old.AppendAsync(confirmed, (_, _) =>
            Task.FromResult(new WriteResult(Delivery.Unknown, VerifiedPrefix: "反映済み。".Length)));
        history.Add(old.Remaining(confirmed));
        Assert.Equal("未入力。", history.Text);

        var other = (Prompt with { ElementId = "different" }).At(Chrome, 1, "", "");
        Assert.Null(TargetCheck.Accept(other, at));
        Assert.Null(TargetCheck.Accept(null, other));
        var fresh = new DictationOutput(TargetCheck.Accept(other, other));
        await fresh.AppendAsync("新しい文。", (target, part) =>
        {
            Assert.Equal(other, target);
            Assert.Equal("新しい文。", part);
            return Task.FromResult(new WriteResult(Delivery.Inserted));
        });
        Assert.True(fresh.HasWritten);
        Assert.Equal("未入力。", history.Text);
    }
}
