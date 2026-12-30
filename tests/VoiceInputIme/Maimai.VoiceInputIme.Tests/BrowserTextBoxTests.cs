using System.Windows.Automation;

namespace Maimai.VoiceInputIme.Tests;

public sealed class BrowserTextBoxTests
{
    private static readonly ChatApp[] Browsers = [ChatApp.Chrome, ChatApp.Edge];
    private static readonly Focus Window = new(41, 42, 123, 9, 1041, Field.Chromium);

    [Fact]
    public void RecognizesTheBrowsersAndKeepsGeminiScopedToItsOwnPrompt()
    {
        Assert.Equal(ChatApp.Chrome, ChatProcess.Identify(@"C:\browser\CHROME.exe", ""));
        Assert.Equal(ChatApp.Edge, ChatProcess.Identify(@"C:\browser\msedge.exe", ""));
        Assert.Null(ChatProcess.Identify(@"C:\browser\msedgewebview2.exe", ""));
        Assert.Null(ChatProcess.Identify(@"C:\browser\electron.exe", ""));
        const string url = "https://gemini.google.com/glic/thread";
        const string title = "Gemini Chrome :: 会話";
        const string name = "Gemini へのプロンプトを入力";
        Assert.Equal(ChatApp.Gemini, BrowserTextBox.Identify(ChatApp.Chrome, ControlType.ComboBox, name, title, url));
        Assert.Null(BrowserTextBox.Identify(ChatApp.Chrome, ControlType.Edit, name, title, url));
        Assert.Null(BrowserTextBox.Identify(ChatApp.Chrome, ControlType.ComboBox, "別の欄", title, url));
        Assert.Null(BrowserTextBox.Identify(ChatApp.Chrome, ControlType.ComboBox, name, "", url));
        Assert.Null(BrowserTextBox.Identify(ChatApp.Chrome, ControlType.ComboBox, name, title, "https://example.org"));
        Assert.Null(BrowserTextBox.Identify(ChatApp.Edge, ControlType.ComboBox, name, title, url));
        Assert.Null(BrowserTextBox.Identify(ChatApp.Codex, ControlType.Edit, "", "", "https://example.org"));
        foreach (var app in Browsers)
            Assert.Null(BrowserTextBox.Identify(app, ControlType.Edit, "", "", "https://example.org", "helper xterm-helper-textarea"));
    }

    [Theory]
    [InlineData("https://example.org/form", true)]
    [InlineData("http://127.0.0.1:8000/?q=1", true)]
    [InlineData("file:///C:/test/form.html", true)]
    [InlineData("file://server/share/form.html", false)]
    [InlineData("http://user@example.org", false)]
    [InlineData("edge://settings", false)]
    [InlineData("chrome://newtab/", false)]
    [InlineData("chrome-extension://example/popup.html", false)]
    [InlineData("about:blank", false)]
    [InlineData("data:text/html,form", false)]
    [InlineData("app://-/index.html", false)]
    [InlineData("", false)]
    public void OnlyAcceptsWebDocumentsAndEditableControlTypes(string url, bool allowed)
    {
        foreach (var app in Browsers)
        {
            foreach (var type in new[] { ControlType.Edit, ControlType.ComboBox })
                Assert.Equal(allowed ? app : (ChatApp?)null, BrowserTextBox.Identify(app, type, "", "ページ", url));
            foreach (var type in new[] { ControlType.Button, ControlType.Document, ControlType.MenuItem, ControlType.Text })
                Assert.Null(BrowserTextBox.Identify(app, type, "入力", "ページ", url));
        }
    }

    [Fact]
    public void RespectsValuesWhitespaceAndExistingLineBreaks()
    {
        Assert.Equal(("", ""), BrowserTextBox.Position("", "", "名前"));
        Assert.Equal(("名", "前"), BrowserTextBox.Position("名前", "名", "前"));
        Assert.Equal(("前\n左 ", " 右\n後"), BrowserTextBox.Position("前\n左  右\n後", "前\r\n左 ", " 右\r\n後"));
        Assert.Equal(("", "\n"), BrowserTextBox.Position("\r\n", "", "\n"));
        Assert.Equal(("", "\n"), BrowserTextBox.Position("\n", "", "\n\n"));
        Assert.Equal(("前\n", ""), BrowserTextBox.Position("前\n", "前\n", "\n"));
        Assert.Equal(("前\n", ""), BrowserTextBox.Position("前\n", "前\n\n", ""));
        Assert.Null(BrowserTextBox.Position("前", "前", "\n"));
        Assert.Null(BrowserTextBox.Position("前\n", "前\n", "\n\n"));
        Assert.Null(BrowserTextBox.Position("元の値", "別", "の値"));
        Assert.Null(BrowserTextBox.Position("前 後", "前", "後"));
    }

    [Fact]
    public async Task LongWebInputResumesAtVerifiedBoundariesAndStopsOnChanges()
    {
        foreach (var app in Browsers)
        {
            var prompt = new ChatPrompt(app, "field", "doc", "ページ", "https://example.org/form");
            var initial = prompt.At(Window, 1, "左", "右");
            string text = new string('あ', ChatPrompt.BatchSize) + new string('い', ChatPrompt.BatchSize) + "末尾";
            var complete = new DictationOutput(initial);
            var deltas = new List<string>();
            Task<WriteResult> Write(EditorTarget at, string delta)
            {
                Assert.Equal("左" + string.Concat(deltas), at.Before);
                Assert.Equal("右", at.After);
                Assert.InRange(delta.Length, 1, ChatPrompt.BatchSize);
                deltas.Add(delta);
                return Task.FromResult(new WriteResult(Delivery.Inserted, prompt.At(Window, 1, at.Before + delta, "右")));
            }
            await complete.AppendAsync(text, Write);
            await complete.AppendAsync(text, Write);
            Assert.Equal(text, string.Concat(deltas));
            Assert.Empty(complete.Remaining(text));

            var interrupted = new DictationOutput(initial);
            deltas.Clear();
            await interrupted.AppendAsync(text, (at, delta) => at == initial ? Write(at, delta)
                : Task.FromResult(new WriteResult(Delivery.Held)));
            Assert.True(interrupted.Blocked);
            Assert.Equal(text[ChatPrompt.BatchSize..], interrupted.Remaining(text));
            await interrupted.AppendAsync(text + "続き", Write);
            Assert.Single(deltas);

            var command = new DictationOutput(initial);
            await command.AppendAsync(text + "\r", Write);
            Assert.True(command.Blocked);
            Assert.Single(deltas);
        }
    }

    [Fact]
    public async Task DictatesOnlyTheDeltaAtTheSameCaretAndNeverIssuesCommands()
    {
        foreach (var app in Browsers)
        foreach (var ime in new[] { 0, 1 })
        {
            var prompt = new ChatPrompt(app, "field", "doc", "ページ", "https://example.org/form");
            Assert.True(prompt.IsWebField);
            var initial = prompt.At(Window, ime, "", "\n");
            Assert.Equal("\n", initial.After);
            Assert.DoesNotContain(prompt.Location, initial.ToString());
            Assert.DoesNotContain(prompt.Title, prompt.ToString());
            foreach (string invalid in new[] { "\r", "送信\n", "\r\n", "\t", "\u001b", "\u2028", "\u2029" })
                Assert.Equal(new WriteResult(Delivery.Held), ChatPrompt.Insert(initial, invalid, default));

            var output = new DictationOutput(initial);
            var sent = new List<string>();
            Task<WriteResult> Write(EditorTarget at, string delta)
            {
                sent.Add(delta);
                var next = prompt.At(Window, ime, at.Before + delta, "\n");
                Assert.True(at.MatchesWrittenText(next, delta));
                Assert.False(at.MatchesWrittenText(next with { Prompt = prompt with { DocumentId = "別タブ" } }, delta));
                Assert.False(at.MatchesWrittenText(next with { Prompt = prompt with { ElementId = "別の欄" } }, delta));
                Assert.False(at.MatchesWrittenText(next with { Prompt = prompt with { Location = prompt.Location + "#2" } }, delta));
                Assert.False(at.MatchesWrittenText(next with { After = "" }, delta));
                Assert.False(at.MatchesWrittenText(next with { Offset = 0 }, delta));
                return Task.FromResult(new WriteResult(Delivery.Inserted, next));
            }
            await output.AppendAsync("最初。", Write);
            await output.AppendAsync("最初。", Write);
            await output.AppendAsync("最初。次。", Write);
            await output.AppendAsync("最初。次。末尾", Write);
            Assert.Equal(new[] { "最初。", "次。", "末尾" }, sent);
            Assert.Equal(prompt.At(Window, ime, "最初。次。末尾", "\n"), output.Target);
            Assert.Empty(output.Remaining("最初。次。末尾"));
            Assert.False(prompt.At(Window, ime, new string('字', 4096), "").Allows("追加"));
        }
    }
}
