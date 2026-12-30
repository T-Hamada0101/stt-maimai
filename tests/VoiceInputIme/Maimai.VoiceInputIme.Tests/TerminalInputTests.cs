namespace Maimai.VoiceInputIme.Tests;

public sealed class TerminalInputTests
{
    private static readonly EditorTarget Target = new(new(1, 2, 3, 4, 1041, Field.Terminal), 0, 0, 0, 0, 0)
        { Terminal = new("42.2.4.3") };

    [Fact]
    public void RequiresMatchingPaneAndPrintableSingleLine()
    {
        Assert.NotEqual(Target, Target with { Terminal = new("42.2.4.4") });
        Assert.False((Target with { Terminal = null }).Allows("音声入力"));
        Assert.True(Target.Allows("テストです。ABC 123"));
        Assert.False(Target.Allows(new string('あ', EditorTarget.MaxInput + 1)));
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\t")]
    [InlineData("\x1b")]
    [InlineData("\x03")]
    [InlineData("\u0085")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    [InlineData("\u202e")]
    public async Task NeverSendsAnUnsafePrefix(string control)
    {
        var output = new DictationOutput(Target);
        string line = "入力" + control + "末尾";
        await output.AppendAsync(line, (_, _) => throw new Exception("sent"));
        Assert.Equal(Delivery.Held, output.Last);
        Assert.Equal(line, output.Remaining(line));
    }

    [Fact]
    public async Task StopDeliversOneUnmodifiedStringAndDoesNotRetry()
    {
        const string phrase = "今日の予定を教えてください。";
        var output = new DictationOutput(Target);
        var calls = new List<string>();
        Task<WriteResult> Send(EditorTarget _, string s)
        {
            calls.Add(s);
            return Task.FromResult(new WriteResult(Delivery.Inserted));
        }
        await output.AppendAsync(phrase, Send);
        await output.AppendAsync(phrase, Send);
        Assert.Equal(phrase, Assert.Single(calls));
        Assert.Empty(output.Remaining(phrase));
    }
}
