using System.Windows.Automation;

namespace Maimai.VoiceInputIme.Tests;

public sealed class DesktopComposerTests
{
    private const string Codex = "OpenAI.Codex_2p2nqsd0c76g0";
    private const string Claude = "Claude_pzs8sxrjxfjjc";
    private static readonly Focus Window = new(42, 51, 100, 5, 1041, Field.Chromium);

    [Fact]
    public void MatchesTheInstalledDesktopPackagesEvenWhenStartedDirectly()
    {
        string store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
        string codex = Path.Combine(store, @"OpenAI.Codex_26.1218.6710.0_x64__2p2nqsd0c76g0\app\ChatGPT.exe");
        string claude = Path.Combine(store, @"Claude_19.56994.1.0_x64__pzs8sxrjxfjjc\app\claude.exe");
        Assert.Equal(ChatApp.OpenAI, ChatProcess.Identify(codex, Codex));
        Assert.Equal(ChatApp.OpenAI, ChatProcess.Identify(codex, ""));
        Assert.Equal(ChatApp.Codex, ChatProcess.Identify(codex.Replace("ChatGPT.exe", "Codex.exe"), Codex));
        Assert.Equal(ChatApp.Claude, ChatProcess.Identify(claude, Claude));
        Assert.Equal(ChatApp.Claude, ChatProcess.Identify(claude, ""));
        Assert.Equal(ChatApp.Chrome, ChatProcess.Identify(@"C:\Chrome\chrome.exe", ""));
        const string chatFamily = "OpenAI.ChatGPT_2p2nqsd0c76g0";
        string chat = codex.Replace("OpenAI.Codex_", "OpenAI.ChatGPT_");
        Assert.Equal(ChatApp.ChatGPT, ChatProcess.Identify(chat, chatFamily));
        Assert.Equal(ChatApp.ChatGPT, ChatProcess.Identify(chat, ""));
        Assert.Null(ChatProcess.Identify(chat, "OpenAI.ChatGPT_other"));
        Assert.Null(ChatProcess.Identify(chat.Replace("ChatGPT.exe", "codex.exe"), chatFamily));
        Assert.Null(ChatProcess.Identify(chat.Replace("ChatGPT.exe", @"resources\ChatGPT.exe"), chatFamily));
        Assert.Null(ChatProcess.Identify(codex.Replace(store, @"C:\Temp\WindowsApps"), ""));
        Assert.Null(ChatProcess.Identify(claude.Replace("pzs8sxrjxfjjc", "2p2nqsd0c76g0"), ""));
        Assert.Null(ChatProcess.Identify(codex.Replace("ChatGPT.exe", @"resources\codex.exe"), Codex));
        Assert.Null(ChatProcess.Identify(@"C:\node_modules\claude-code-win32-x64\claude.exe", ""));
        Assert.Null(ChatProcess.Identify(@"C:\app\electron.exe", Codex));
        Assert.Null(ChatProcess.Identify(@"C:\app\ChatGPT.exe", ""));
        Assert.Null(ChatProcess.Identify(@"C:\app\claude.exe", Codex));
    }

    [Fact]
    public void CopilotRequiresTheInstalledMicrosoftApplication()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
        {
            var directory = Path.Combine(Environment.GetFolderPath(folder), @"Microsoft\Copilot\Application");
            Assert.Equal(ChatApp.Copilot, ChatProcess.Identify(Path.Combine(directory, "COPILOTAPP.exe"), ""));
            foreach (var other in new[] { "copilotapp_proxy.exe", @"undocked_copilot\copilotapphost.exe", "copilot.exe" })
                Assert.Null(ChatProcess.Identify(Path.Combine(directory, other), ""));
        }
        Assert.Null(ChatProcess.Identify(@"C:\Temp\Microsoft\Copilot\Application\copilotapp.exe", ""));
        Assert.Null(ChatProcess.Identify(@"C:\app\copilotapp.exe", Codex));
        Assert.Null(ChatProcess.Identify(@"C:\Tools\github-copilot\copilot.exe", ""));
    }

    private const string CopilotHome = "https://cr.m365copilotapp.svc.cloud.microsoft/hwav2/home";
    private const string CopilotInput = "fai-EditorInput__input";

    [Fact]
    public void CopilotOnlyAcceptsTheMessageEditorInsideTheAppDocument()
    {
        const ChatApp app = ChatApp.Copilot;
        Assert.True(DesktopComposer.IsDocument(app, CopilotHome + "?lang=ja"));
        Assert.True(DesktopComposer.IsDocument(app, CopilotHome.Replace("/home", "/chat/example")));
        foreach (var url in new[] { "edge://olympia.top-chrome/", "https://claude.ai/chat/abc", "app://-/index.html",
            CopilotHome.Replace("https:", "http:"), CopilotHome.Replace("://", "://user@"),
            CopilotHome.Replace(".microsoft/", ".microsoft.example.org/"), CopilotHome.Replace("/hwav2/", ":444/hwav2/"),
            CopilotHome.Replace("/home", ""), CopilotHome + "page", CopilotHome.Replace("/home", "/settings"),
            CopilotHome + "/login", CopilotHome + "/%73earch", CopilotHome.Replace("/hwav2/", "/other/") })
            Assert.False(DesktopComposer.IsDocument(app, url, true));

        Assert.True(DesktopComposer.IsEditor(app, ControlType.Edit, "", "focus " + CopilotInput + " extra", ""));
        Assert.True(DesktopComposer.IsEditor(app, ControlType.Edit, "", CopilotInput, "Copilot にメッセージを送信"));
        foreach (var type in new[] { ControlType.Button, ControlType.Group, ControlType.ComboBox, ControlType.Document })
            Assert.False(DesktopComposer.IsEditor(app, type, "", CopilotInput, ""));
        foreach (var classes in new[] { "", "ProseMirror", "not-" + CopilotInput, CopilotInput + "-disabled",
            CopilotInput + " xterm-helper-textarea" })
            Assert.False(DesktopComposer.IsEditor(app, ControlType.Edit, "composer-input", classes, "Message Copilot"));
        Assert.False(DesktopComposer.IsEditor(app, ControlType.Edit, "", CopilotInput, "会話を検索"));
        Assert.False(DesktopComposer.IsEditor(app, ControlType.Edit, "search", CopilotInput, ""));
        Assert.False(DesktopComposer.IsEditor(ChatApp.Claude, ControlType.Edit, "", CopilotInput, ""));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task CopilotKeepsTheDraftAndNeverSubmitsOrFollowsAnotherChat(int ime)
    {
        var prompt = new ChatPrompt(ChatApp.Copilot, "edit", "doc", "Copilot", CopilotHome + "?thread=1");
        Assert.True(prompt.VerifyEachCharacter);
        Assert.False(prompt.IsWebField);
        Assert.Equal(prompt.At(Window, ime, "", ""), prompt.At(Window, ime, "", "\n"));
        Assert.Equal(prompt.At(Window, ime, "", ""), prompt.At(Window, ime, "", "\r\n"));
        Assert.Equal("\n", prompt.At(Window, ime, "前", "\n").After);
        var start = prompt.At(Window, ime, "前", "後");
        foreach (var command in new[] { "\r", "\n", "送信\r\n", "次\t", "\u2028", "\u2029", "\u001b" })
            Assert.Equal(new WriteResult(Delivery.Held), ChatPrompt.Insert(start, command, default));

        var output = new DictationOutput(start);
        var calls = new List<string>();
        Task<WriteResult> Append(EditorTarget at, string text)
        {
            Assert.Equal("前" + string.Concat(calls), at.Before);
            var after = prompt.At(Window, ime, at.Before + text, "後");
            Assert.True(at.MatchesWrittenText(after, text));
            Assert.False(at.MatchesWrittenText(after with { Prompt = prompt with { ElementId = "search" } }, text));
            Assert.False(at.MatchesWrittenText(after with { Prompt = prompt with { Location = CopilotHome + "?thread=2" } }, text));
            Assert.False(at.MatchesWrittenText(after with { After = "修正" }, text));
            calls.Add(text);
            return Task.FromResult(new WriteResult(Delivery.Inserted, after));
        }
        await output.AppendAsync("一。", Append);
        await output.AppendAsync("一。二。", Append);
        await output.AppendAsync("一。二。末尾", Append);
        await output.AppendAsync("一。二。末尾", Append);
        Assert.Equal(new[] { "一。", "二。", "末尾" }, calls);
        Assert.Equal(prompt.At(Window, ime, "前一。二。末尾", "後"), output.Target);
        Assert.Empty(output.Remaining("一。二。末尾"));
        Assert.DoesNotContain("thread=1", prompt.ToString());
    }

    [Theory]
    [InlineData("app://-/index.html", true, true)]
    [InlineData("app://codex/index.html#/thread/1", true, false)]
    [InlineData("https://chatgpt.com/codex/tasks/1", true, false)]
    [InlineData("https://chatgpt.com/", false, false)]
    [InlineData("https://claude.ai/new", false, true)]
    [InlineData("https://claude.ai/chat/123", false, true)]
    [InlineData("https://claude.ai/settings", false, false)]
    [InlineData("https://claude.ai/login", false, false)]
    [InlineData("https://claude.ai/chatty", false, false)]
    [InlineData("https://claude.ai.example.org/chat/123", false, false)]
    [InlineData("http://claude.ai/new", false, false)]
    [InlineData("https://claude.ai:8443/new", false, false)]
    [InlineData("app://attacker/index.html", false, false)]
    [InlineData("https://account@claude.ai/new", false, false)]
    [InlineData("https://gemini.google.com/glic", false, false)]
    [InlineData("about:blank", false, false)]
    public void IsolatesAppDocuments(string url, bool codex, bool claude)
    {
        Assert.Equal(codex, DesktopComposer.IsDocument(ChatApp.Codex, url));
        Assert.Equal(claude, DesktopComposer.IsDocument(ChatApp.Claude, url));
        Assert.False(DesktopComposer.IsDocument(ChatApp.Gemini, url));
    }

    [Fact]
    public void ClaudeDesktopAcceptsAnEditableProseMirrorOnOtherConversationRoutes()
    {
        const string url = "https://claude.ai/another-conversation-view/one";
        const string classes = "tiptap ProseMirror focus";
        Assert.True(DesktopComposer.IsEditor(ChatApp.Claude, ControlType.Edit, "", classes, ""));
        Assert.True(DesktopComposer.IsProseMirror(classes));
        Assert.False(DesktopComposer.IsProseMirror("other-ProseMirror"));
        Assert.True(DesktopComposer.IsDocument(ChatApp.Claude, url, true));
        Assert.False(DesktopComposer.IsDocument(ChatApp.Claude, url, false));
        Assert.False(DesktopComposer.IsDocument(ChatApp.Codex, url, true));
        foreach (var blocked in new[] { "https://claude.ai/settings", "https://claude.ai/ja/%73ettings/test",
            "https://claude.ai/login", "https://claude.ai/search", "https://claude.ai/share/id",
            "https://claude.ai.example.org/new", "https://example.org@claude.ai/new",
            "http://claude.ai/chat", "https://claude.ai:4443/chat" })
            Assert.False(DesktopComposer.IsDocument(ChatApp.Claude, blocked, true));
        var prompt = new ChatPrompt(ChatApp.Claude, "1", "2", "会話", url);
        var initial = prompt.At(Window, 0, "", "");
        var other = (prompt with { Location = url + "/other" }).At(Window, 0, "下書き", "");
        Assert.False(initial.MatchesWrittenText(other, "下書き"));
    }

    [Fact]
    public void OnlyRecognizesTheComposer()
    {
        foreach (var app in new[] { ChatApp.Codex, ChatApp.Claude, ChatApp.ChatGPT, ChatApp.OpenAI })
        {
            Assert.True(DesktopComposer.IsEditor(app, ControlType.Edit, "", "ProseMirror", ""));
            Assert.True(DesktopComposer.IsEditor(app, ControlType.Group, "", "tiptap ProseMirror draft", ""));
            Assert.False(DesktopComposer.IsEditor(app, ControlType.Button, "", "ProseMirror", ""));
            Assert.False(DesktopComposer.IsEditor(app, ControlType.Edit, "", "ProseMirror-other", ""));
            Assert.False(DesktopComposer.IsEditor(app, ControlType.Edit, "", "", ""));
            Assert.False(DesktopComposer.IsEditor(app, ControlType.Edit, "", "ProseMirror", "チャットを検索"));
            Assert.False(DesktopComposer.IsEditor(app, ControlType.Edit, "search", "ProseMirror", ""));
            Assert.False(DesktopComposer.IsEditor(app, ControlType.Edit, "terminal-input", "ProseMirror", ""));
            Assert.False(DesktopComposer.IsEditor(app, ControlType.Edit, "", "xterm-helper-textarea", ""));
            Assert.False(DesktopComposer.IsEditor(app, ControlType.Edit, "", "cm-content", ""));
        }
        Assert.True(DesktopComposer.IsEditor(ChatApp.Claude, ControlType.Edit, "chat-input", "", ""));
        Assert.True(DesktopComposer.IsEditor(ChatApp.Codex, ControlType.Edit, "prompt-textarea", "", ""));
        Assert.False(DesktopComposer.IsEditor(ChatApp.Gemini, ControlType.Group, "chat-input", "ProseMirror", ""));
        Assert.False(DesktopComposer.IsEditor(ChatApp.Codex, ControlType.Edit, "chat-input", "", "Message Claude"));
    }

    [Fact]
    public async Task ConfirmedPhrasesAndStopTailAreInsertedOnceAtTheSameCaret()
    {
        foreach (var app in new[] { ChatApp.Codex, ChatApp.Claude, ChatApp.ChatGPT, ChatApp.OpenAI })
        foreach (var ime in new[] { 0, 1 })
        {
            var prompt = new ChatPrompt(app, "1", "2", "会話名", "app://-/index.html");
            var empty = prompt.At(Window, ime, "", "");
            Assert.Equal(empty, prompt.At(Window, ime, "", "\n"));
            Assert.Equal(empty, prompt.At(Window, ime, "", "\r\n"));
            Assert.NotEqual(empty, prompt.At(Window, ime, " ", "\n"));
            Assert.NotEqual(empty, prompt.At(Window, ime, "", "コネクタを指定するには「@」を入力します"));
            Assert.DoesNotContain(prompt.Title, prompt.ToString());
            Assert.False(empty.Allows("送信\r"));
            Assert.False(empty.Allows("次\n"));
            Assert.False(empty.Allows("次\t"));
            Assert.False((empty with { Prompt = null }).Allows("文"));
            Assert.False(prompt.At(Window, ime, new string('文', 4096), "").Allows("文"));

            var output = new DictationOutput(prompt.At(Window, ime, "前", "後"));
            var writes = new List<string>();
            Task<WriteResult> Write(EditorTarget at, string delta)
            {
                var next = prompt.At(Window, ime, at.Before + delta, "後");
                Assert.True(at.MatchesWrittenText(next, delta));
                Assert.False(at.MatchesWrittenText(next with { Prompt = prompt with { DocumentId = "3" } }, delta));
                Assert.False(at.MatchesWrittenText(next with { Prompt = prompt with { App = ChatApp.Gemini } }, delta));
                Assert.False(at.MatchesWrittenText(next with { Ime = 1 - ime }, delta));
                Assert.False(at.MatchesWrittenText(next with { After = "編集済み" }, delta));
                writes.Add(delta);
                return Task.FromResult(new WriteResult(Delivery.Inserted, next));
            }
            await output.AppendAsync("一。", Write);
            await output.AppendAsync("一。二。", Write);
            await output.AppendAsync("一。二。", Write);
            await output.AppendAsync("一。二。最後", Write);
            Assert.Equal(new[] { "一。", "二。", "最後" }, writes);
            Assert.Equal(prompt.At(Window, ime, "前一。二。最後", "後"), output.Target);
            Assert.Empty(output.Remaining("一。二。最後"));
        }
    }
}
