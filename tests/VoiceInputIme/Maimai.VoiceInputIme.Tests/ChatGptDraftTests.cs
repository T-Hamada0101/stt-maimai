using System.Windows.Automation;

namespace Maimai.VoiceInputIme.Tests;

public sealed class ChatGptDraftTests
{
    private static readonly Focus Window = new(42, 51, 100, 5, 1041, Field.Chromium);
    private static readonly ChatPrompt Prompt = new(ChatApp.ChatGPT, "edit", "doc", "会話", "https://chatgpt.com/c/1");

    [Theory]
    [InlineData("app://-/index.html#/thread/123", "OpenAI")]
    [InlineData("app://localhost/index.html", "OpenAI")]
    [InlineData("app://chatgpt/index.html", "ChatGPT")]
    [InlineData("app://codex/index.html", "Codex")]
    [InlineData("https://chatgpt.com/?model=test", "ChatGPT")]
    [InlineData("https://chatgpt.com/c/123", "ChatGPT")]
    [InlineData("https://chatgpt.com/g/g-example/c/123", "ChatGPT")]
    [InlineData("https://chatgpt.com/g/g-example/project", "ChatGPT")]
    [InlineData("https://chatgpt.com/codex/tasks/123", "Codex")]
    [InlineData("https://chatgpt.com/codex/settings", null)]
    [InlineData("https://chatgpt.com/settings", null)]
    [InlineData("https://chatgpt.com/share/123", null)]
    [InlineData("https://chatgpt.com/g/%73earch", null)]
    [InlineData("https://chatgpt.com/login", null)]
    [InlineData("https://chatgpt.com/#settings", null)]
    [InlineData("https://chatgpt.com.example.org/c/1", null)]
    [InlineData("https://example.org@chatgpt.com/c/1", null)]
    [InlineData("https://chatgpt.com:8443/c/1", null)]
    [InlineData("http://chatgpt.com/c/1", null)]
    [InlineData("app://-/index.html#/settings/account", null)]
    [InlineData("app://other/index.html", null)]
    public void ASharedExecutableStillRequiresAnAllowedDocument(string url, string? expected)
    {
        Assert.Equal(expected, DesktopComposer.Resolve(ChatApp.OpenAI, url, true)?.ToString());
        Assert.Equal(expected is "OpenAI" or "ChatGPT", DesktopComposer.IsDocument(ChatApp.ChatGPT, url, true));
    }

    [Fact]
    public void OnlyChatInputCanReceiveTextAndCommandsAreHeldBeforeAnyRead()
    {
        Assert.True(DesktopComposer.IsEditor(ChatApp.ChatGPT, ControlType.Group, "prompt-textarea", "", ""));
        Assert.True(DesktopComposer.IsEditor(ChatApp.OpenAI, ControlType.Edit, "", "", "Message ChatGPT"));
        Assert.False(DesktopComposer.IsEditor(ChatApp.ChatGPT, ControlType.Edit, "", "", "Message Codex"));
        Assert.False(DesktopComposer.IsEditor(ChatApp.ChatGPT, ControlType.Edit, "search", "ProseMirror", ""));
        Assert.False(DesktopComposer.IsEditor(ChatApp.ChatGPT, ControlType.Edit, "prompt-textarea", "inputarea", ""));
        var target = Prompt.At(Window, 1, "", "");
        foreach (var command in new[] { "\r", "\n", "送信\r\n", "次\t", "\u2028", "\u2029", "\u001b" })
            Assert.Equal(new WriteResult(Delivery.Held), ChatPrompt.Insert(target, command, default));
    }

    [Fact]
    public void OnlyUnavailableReadsCanRecoverWithinTheRetryBudget()
    {
        var same = Prompt.At(Window, 0, "既存", "");
        int calls = 0;
        Assert.Equal(same, ChatPrompt.ReadAvailable(() => ++calls switch
        {
            1 => throw new ElementNotAvailableException(),
            2 => (null, true),
            _ => (same, false)
        }, default));
        Assert.Equal(3, calls);

        calls = 0;
        Assert.Null(ChatPrompt.ReadAvailable(() => ++calls == 1 ? (null, false) : (same, false), default));
        Assert.Equal(1, calls);
        calls = 0;
        Assert.Null(ChatPrompt.ReadAvailable(() => { calls++; return (null, true); }, default));
        Assert.Equal(3, calls);
        using var cancel = new CancellationTokenSource();
        calls = 0;
        Assert.Null(ChatPrompt.ReadAvailable(() => { calls++; cancel.Cancel(); return (null, true); }, cancel.Token));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void OnlyAStillArrivingPrefixIsPending()
    {
        var start = Prompt.At(Window, 0, "前", "後");
        var partial = Prompt.At(Window, 0, "前あい", "後");
        Assert.True(ChatPrompt.IsPending(start, partial, "あいう", 1));
        Assert.False(ChatPrompt.IsPending(start, start, "あいう", 1));
        Assert.False(ChatPrompt.IsPending(start, partial, "あい", 0));
        Assert.False(ChatPrompt.IsPending(start, partial, "あえう", 0));
        Assert.False(ChatPrompt.IsPending(start, partial with { After = "後！" }, "あいう", 0));
        Assert.False(ChatPrompt.IsPending(start, partial with { Offset = 1 }, "あいう", 0));
        Assert.False(ChatPrompt.IsPending(start, partial with { Ime = 1 }, "あいう", 0));
        Assert.False(ChatPrompt.IsPending(start, partial with { Prompt = Prompt with { ElementId = "2" } }, "あいう", 0));
        Assert.False(ChatPrompt.IsPending(start, partial with { Prompt = Prompt with { Location = "https://chatgpt.com/c/2" } }, "あいう", 0));
    }

    [Fact]
    public void LateCaretIsPendingOnlyWithinThePostedRunAndWithTheExactDraft()
    {
        foreach (var app in new[] { ChatApp.Codex, ChatApp.OpenAI, ChatApp.ChatGPT })
        {
            var prompt = Prompt with { App = app };
            var start = prompt.At(Window, 1, "前文", "後文");
            const string posted = "一二三四五六七八九十甲乙";
            var late = prompt.At(Window, 1, "前文一二三四五六七", "八九十甲乙後文");
            Assert.True(ChatPrompt.IsPending(start, late, posted, 0));
            Assert.False(start.MatchesWrittenText(late, posted));
            Assert.True(ChatPrompt.IsPending(start, prompt.At(Window, 1, "前文", posted + "後文"), posted, 0));
            Assert.True(ChatPrompt.IsPending(start, prompt.At(Window, 1, "前文一二", "三四後文"), posted, 0));
            Assert.False(ChatPrompt.IsPending(start, late, posted, 8));
            Assert.False(ChatPrompt.IsPending(start, late with { Ime = 0 }, posted, 0));
            Assert.False(ChatPrompt.IsPending(start, late with { Focus = Window with { Edit = 52 } }, posted, 0));
            Assert.False(ChatPrompt.IsPending(start, late with { Prompt = prompt with { DocumentId = "別" } }, posted, 0));
            Assert.False(ChatPrompt.IsPending(start, late with { After = "八九十甲乙変更" }, posted, 0));
            Assert.False(ChatPrompt.IsPending(start, late with { Before = "前文一二三四五六別" }, posted, 0));
            Assert.False(ChatPrompt.IsPending(start, prompt.At(Window, 1, "前", "文" + posted + "後文"), posted, 0));
            Assert.False(ChatPrompt.IsPending(start, prompt.At(Window, 1, "前文" + posted + "後", "文"), posted, 0));
            var done = prompt.At(Window, 1, "前文" + posted, "後文");
            Assert.False(ChatPrompt.IsPending(start, done, posted, 0));
            Assert.True(start.MatchesWrittenText(done, posted));
        }
    }

    [Fact]
    public async Task HistoryKeepsOnlyTheUnverifiedTailWhenASecondBatchStops()
    {
        var prompt = Prompt with { App = ChatApp.Codex };
        var output = new DictationOutput(prompt.At(Window, 1, "既存", "後続"));
        const string checkpoint = "一二三四五六七八九十甲乙";
        string first = new('声', ChatPrompt.BatchSize);
        string text = first + checkpoint + "反映不明";
        int calls = 0;
        Task<WriteResult> Write(EditorTarget at, string delta) => Task.FromResult(++calls == 1
            ? new WriteResult(Delivery.Inserted, prompt.At(Window, 1, at.Before + delta, "後続"))
            : new WriteResult(Delivery.Unknown, VerifiedPrefix: checkpoint.Length));
        await output.AppendAsync(text, Write);
        await output.AppendAsync(text + "停止分", Write);
        Assert.Equal(2, calls);
        Assert.True(output.Blocked);
        Assert.True(output.HasWritten);
        Assert.Equal(Delivery.Unknown, output.Last);
        Assert.Equal("反映不明停止分", output.Remaining(text + "停止分"));
    }

    [Fact]
    public async Task AConfirmedDraftWithAnUncertainCaretCannotStartAnotherWrite()
    {
        var output = new DictationOutput(Prompt.At(Window, 0, "", ""));
        const string full = "入力できた文章";
        await output.AppendAsync(full, (_, delta) =>
            Task.FromResult(new WriteResult(Delivery.Unknown, VerifiedPrefix: delta.Length)));
        Assert.Empty(output.Remaining(full));
        Assert.True(output.Blocked);
        Assert.Equal(Delivery.Unknown, output.Last);
        await output.AppendAsync(full + "未入力", (_, _) => throw new InvalidOperationException());
        Assert.Equal("未入力", output.Remaining(full + "未入力"));
    }

    [Fact]
    public async Task RepeatedPhrasesCoalescedUpdatesAndStopTailAreInsertedOnlyOnce()
    {
        var output = new DictationOutput(Prompt.At(Window, 0, "前", "後"));
        var writes = new List<string>();
        Task<WriteResult> Write(EditorTarget target, string delta)
        {
            Assert.InRange(delta.Length, 1, ChatPrompt.BatchSize);
            Assert.Equal("前" + string.Concat(writes), target.Before);
            writes.Add(delta);
            return Task.FromResult(new WriteResult(Delivery.Inserted, Prompt.At(Window, 0, target.Before + delta, "後")));
        }
        string text = "";
        for (int i = 0; i < 18; i++)
        {
            text += "一文。";
            if (i == 7) text += new string('続', 160);
            await output.AppendAsync(text, Write);
            await output.AppendAsync(text, Write);
        }
        text += "停止分";
        await output.AppendAsync(text, Write);
        Assert.Equal(text, string.Concat(writes));
        Assert.Equal(Prompt.At(Window, 0, "前" + text, "後"), output.Target);
        Assert.Empty(output.Remaining(text));
    }

    [Fact]
    public async Task UnconfirmedWriteCannotBeReplayedEvenAtStop()
    {
        var start = Prompt.At(Window, 0, "", "");
        var output = new DictationOutput(start);
        int calls = 0;
        Task<WriteResult> Write(EditorTarget at, string delta) => Task.FromResult(++calls == 1
            ? new WriteResult(Delivery.Inserted, Prompt.At(Window, 0, at.Before + delta, ""))
            : new WriteResult(Delivery.Unknown));
        string text = new string('文', ChatPrompt.BatchSize) + "不明";
        await output.AppendAsync(text, Write);
        await output.AppendAsync(text + "末尾", Write);
        Assert.True(output.Blocked);
        Assert.Equal(2, calls);
        Assert.Equal("不明末尾", output.Remaining(text + "末尾"));
    }
}
