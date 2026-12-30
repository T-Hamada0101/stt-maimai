namespace Maimai.VoiceInputIme.Tests;

public sealed class HistoryTests
{
    [Fact]
    public void AddsLinesAndCopiesSelectionOrEverything()
    {
        var history = new VoiceHistory();
        int changed = 0;
        history.Changed += () => changed++;
        history.Add("先ほどの話");
        history.Add("");
        history.Add("明日の会議");
        Assert.Equal("先ほどの話\r\n明日の会議", history.Text);
        Assert.Equal("会議", history.ToCopy("会議"));
        Assert.Equal(history.Text, history.ToCopy(""));
        history.Clear();
        Assert.Equal("", history.Text);
        Assert.Equal(3, changed);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("--demo", true)]
    [InlineData("--preview", false)]
    [InlineData("--demo --preview", false)]
    [InlineData("--unknown", false)]
    public void UnknownCommandsCannotStartDirectInput(string command, bool allowed) =>
        Assert.Equal(allowed, Program.IsPanelCommand(command.Split(' ', StringSplitOptions.RemoveEmptyEntries)));
}
