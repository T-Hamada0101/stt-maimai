using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Maimai.VoiceInputIme;

/// <summary>同じ Chromium ウィンドウ内でも、会話・文書・欄が切り替わったら追記しない。</summary>
internal sealed record ChatPrompt(ChatApp App, string ElementId, string DocumentId, string Title, string Location)
{
    internal const int MaxDraft = 4096;
    internal const int BatchSize = 64;
    // ChatGPT のリッチテキスト欄は ValuePattern がない場合もある。短い単位で全文と位置を照合する。
    private const int RichTextBatchSize = 12;
    internal bool IsWebField => App is ChatApp.Chrome or ChatApp.Edge;
    internal bool IsOpenAI => App is ChatApp.ChatGPT or ChatApp.OpenAI or ChatApp.Codex;
    internal bool VerifyEachCharacter => IsWebField || App == ChatApp.Copilot;
    public override string ToString() => App.ToString(); // 会話名や URL を診断に含めない。

    internal static bool IsGeminiPath(Uri uri) =>
        uri.Host == "gemini.google.com" &&
        (uri.AbsolutePath == "/glic" || uri.AbsolutePath.StartsWith("/glic/", StringComparison.Ordinal));

    internal static bool IsSidePanel(string title, string url) =>
        title.StartsWith("Gemini Chrome ::", StringComparison.Ordinal) &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0 && IsGeminiPath(uri);

    // 再描画中に UIA が一時的に欠けることがある。既知の欄の読み取りだけを再試行する。
    // 明確な不一致、選択中、変換中なら即終了。WM_CHAR の再送は行わない。
    internal static EditorTarget? ReadAvailable(Func<(EditorTarget? Target, bool Unavailable)> read, CancellationToken cancel)
    {
        for (int i = 0; i < 3 && !cancel.IsCancellationRequested; i++)
        {
            if (i > 0 && cancel.WaitHandle.WaitOne(60)) break;
            try
            {
                var result = read();
                if (!result.Unavailable) return result.Target;
            }
            catch (Exception error) when (error is ElementNotAvailableException or COMException or TimeoutException) { }
        }
        return null;
    }

    internal static EditorTarget? Read(Focus focus, nint ime, ChatApp app, ChatPrompt? previous, out bool unavailable)
    {
        unavailable = false;
        if ((focus.Layout & 0xffff) != 0x0411) return null;
        var edit = AutomationElement.FocusedElement;
        if (edit == null) { unavailable = true; return null; }
        var c = edit.Current;
        if (c.ProcessId != focus.Pid || !c.HasKeyboardFocus || !c.IsEnabled || c.IsOffscreen || c.IsPassword)
            return null;
        var elementId = edit.GetRuntimeId();
        if (elementId is not { Length: > 0 }) { unavailable = true; return null; }
        string id = string.Join(".", elementId);
        if (previous != null && previous.ElementId != id) return null;
        var doc = ParentDocument(edit, focus.Pid);
        if (doc == null || !doc.TryGetCurrentPattern(ValuePattern.Pattern, out var location))
        {
            unavailable = true;
            return null;
        }
        string title = doc.Current.Name, url = ((ValuePattern)location).Current.Value;
        // role のない contenteditable は Group になり、ValuePattern が公開されないことがある。
        bool hasValue = edit.TryGetCurrentPattern(ValuePattern.Pattern, out var value);
        if (hasValue && ((ValuePattern)value).Current.IsReadOnly) return null;
        if (app is ChatApp.Chrome or ChatApp.Edge)
        {
            if (!hasValue || BrowserTextBox.Identify(app, c.ControlType, c.Name, title, url, c.ClassName) is not { } target)
                return null;
            app = target;
        }
        else
        {
            if (DesktopComposer.Resolve(app, url, hasValue && c.ControlType == ControlType.Edit &&
                DesktopComposer.IsProseMirror(c.ClassName)) is not { } target ||
                !DesktopComposer.IsEditor(target, c.ControlType, c.AutomationId, c.ClassName, c.Name)) return null;
            app = target;
        }
        var documentId = doc.GetRuntimeId();
        if (documentId is not { Length: > 0 }) { unavailable = true; return null; }
        var prompt = new ChatPrompt(app, id, string.Join(".", documentId), title, url);
        if (previous != null && previous != prompt) return null;
        if (prompt.VerifyEachCharacter && !hasValue) return null;
        int limit = prompt.VerifyEachCharacter ? BrowserTextBox.MaxRange : MaxDraft;
        if (EditorTarget.ReadCaret(edit, limit, out unavailable, requireWritableText: !hasValue) is not { } caret) return null;
        if (prompt.VerifyEachCharacter)
        {
            if (BrowserTextBox.Position(((ValuePattern)value).Current.Value, caret.Before, caret.After) is not { } position)
                return null;
            caret = position;
        }
        else if (app != ChatApp.Gemini && hasValue && caret.Before.Length == 0 && c.Name.Length > 0 &&
            caret.After.Length > 0 && c.Name.StartsWith(caret.After, StringComparison.Ordinal) &&
            ((ValuePattern)value).Current.Value.Length == 0) caret = ("", "");
        return edit.Current.HasKeyboardFocus ? prompt.At(focus, ime, caret.Before, caret.After) : null;
    }

    internal EditorTarget At(Focus focus, nint ime, string before, string after)
    {
        // 空欄で Chrome が TextPattern に返す案内だけを除く。入力済みの文はトリムしない。
        if (App == ChatApp.Gemini && (before + after) is "タブを追加するには「@」を入力します" or "コネクタを指定するには「@」を入力します")
            before = after = "";
        // 空のリッチテキスト欄の <p><br></p> は挿入と同時に消える改行として見える。
        if ((IsOpenAI || App is ChatApp.Claude or ChatApp.Copilot) &&
            before.Length == 0 && after is "\n" or "\r\n") after = "";
        return new(focus, ime, before.Length, before.Length + after.Length, 0, 0, before, after) { Prompt = this };
    }

    private static AutomationElement? ParentDocument(AutomationElement element, int pid)
    {
        // Copilot の入力欄はホーム画面だけで文書から 19 階層下にある。
        // 親を取得するときにプロセスと種別も要求し、階層ごとの UIA 往復を減らす。
        var fields = new CacheRequest { TreeScope = TreeScope.Element };
        fields.Add(AutomationElement.ProcessIdProperty);
        fields.Add(AutomationElement.ControlTypeProperty);
        for (int i = 0; i < 32; i++)
        {
            element = TreeWalker.RawViewWalker.GetParent(element, fields);
            if (element == null || element.Cached.ProcessId != pid) return null;
            if (element.Cached.ControlType == ControlType.Document) return element;
        }
        return null;
    }

    // WM_CHAR は非同期。長文では途中の反映も確認し、別の欄や変更済みの下書きに続きを流さない。
    // 制御文字は Allows で拒否する。Enter や送信ボタンの操作、再送はしない。
    internal static WriteResult Insert(EditorTarget original, string text, CancellationToken cancel)
    {
        if (cancel.IsCancellationRequested || original.Focus.Field != Field.Chromium || !original.Allows(text) ||
            original.Recheck(cancel) != original) return new(Delivery.Held);
        // Web フォームと Copilot では同じ欄に 1 文字反映されるたびに入力位置を確認する。
        bool verifyEach = original.Prompt is { VerifyEachCharacter: true };
        bool openAI = original.Prompt is { IsOpenAI: true };
        var web = verifyEach ? BrowserTextBox.Watch.Bind(original) : null;
        if (verifyEach && web == null) return new(Delivery.Held);
        int posted = 0, verified = 0;
        while (posted < text.Length)
        {
            verified = posted;
            int end = Math.Min(posted + (openAI ? RichTextBatchSize : BatchSize), text.Length);
            while (posted < end)
            {
                var edit = original.Focus.Edit;
                if ((web != null || openAI) && Native.Modified &&
                    !WaitForRelease(original, text[..posted], verified, web, cancel))
                    return new(posted == 0 ? Delivery.Held : Delivery.Unknown, VerifiedPrefix: verified);
                if (cancel.IsCancellationRequested || Native.Mode(edit) != original.Ime || Native.Composing(edit) ||
                    Native.Modified || !original.StillHere() || cancel.IsCancellationRequested ||
                    !Native.PostMessageW(edit, 0x0102, text[posted], 1))
                    return new(posted == 0 ? Delivery.Held : Delivery.Unknown, VerifiedPrefix: verified);
                posted++;
                if (web != null && posted < end && !web.Advanced(original.Before + text[..posted], original.After ?? "", cancel))
                    return new(Delivery.Unknown);
            }
            if (!WaitForBatch(original, text[..posted], verified, cancel, out int inDraft))
                return new(Delivery.Unknown, VerifiedPrefix: inDraft);
        }
        // 最後のバッチも全文・キャレットの一致を確認済み。以後の再描画で見失っても二重に残さない。
        verified = posted;
        // チャットの再描画をまたいで前後の文字と位置を再照合する。任意の Web フォームは
        // 入力後に値を書き換えることがあるので従来の確認時間を保つ。次の追記直前にも照合する。
        int settle = original.Prompt is { IsWebField: false } ? 80 : 400;
        var after = cancel.WaitHandle.WaitOne(settle) ? null : original.Recheck(cancel);
        return original.MatchesWrittenText(after, text)
            ? new(Delivery.Inserted, after) : new(Delivery.Unknown, VerifiedPrefix: verified);
    }

    // Codex の編集欄は、本文が反映された後もキャレットだけが遅れることがある。
    // ここでは読み取りだけを行い、前後の本文と位置が完全に一致するまで次の文字を渡さない。
    private static bool WaitForBatch(EditorTarget original, string posted, int verified, CancellationToken cancel,
        out int inDraft)
    {
        inDraft = verified;
        bool openAI = original.Prompt is { IsOpenAI: true };
        bool verifyEach = original.Prompt is { VerifyEachCharacter: true };
        int retries = openAI ? 12 : verifyEach ? 5 : 6;
        long until = Environment.TickCount64 + 750;
        int lastLength = original.Length + verified, lastOffset = original.Offset + verified;
        for (int i = 0; ; i++)
        {
            if (cancel.WaitHandle.WaitOne(i == 0 && !verifyEach ? 10 : 55) || !original.StillHere()) return false;
            var actual = original.Recheck(cancel);
            if (original.MatchesWrittenText(actual, posted))
            {
                inDraft = posted.Length;
                return true;
            }
            if (actual == null || actual.Prompt != original.Prompt || actual.Ime != original.Ime)
                return false;
            if (!openAI)
            {
                if (i >= retries) return false;
                continue;
            }
            if (actual.Length < lastLength || actual.Offset < lastOffset || !IsPending(original, actual, posted, verified))
                return false;
            if (i >= retries || Environment.TickCount64 >= until)
            {
                // 同じ欄の全文が連続して一致し、位置だけが戻らない。追記は保留し、
                // 既に入った文字はコピーに含めない。投函した数だけでは入力済みとみなさない。
                if (actual.Length == lastLength && actual.Length == original.Length + posted.Length)
                    inDraft = posted.Length;
                return false;
            }
            lastLength = actual.Length;
            lastOffset = actual.Offset;
        }
    }

    internal static bool IsPending(EditorTarget original, EditorTarget actual, string posted, int verified)
    {
        int count = actual.Length - original.Length;
        int caret = actual.Offset - original.Offset;
        if (verified < 0 || caret < verified || caret > count || count > posted.Length || caret == posted.Length)
            return false;
        if (caret == count) return original.MatchesWrittenText(actual, posted[..count]);
        // カーソル右側の増分も、今回渡した文字列の一部と完全一致すること。元の後続文は不変。
        return original.Prompt is { IsOpenAI: true } && actual == original with
        {
            Before = original.Before + posted[..caret], After = posted[caret..count] + original.After,
            Offset = original.Offset + caret, Length = original.Length + count
        };
    }

    // 追記中に停止キーが押された場合は、キーを離して元の欄・位置を確認できるまで書かない。
    private static bool WaitForRelease(EditorTarget original, string prefix, int verified, BrowserTextBox.Watch? web,
        CancellationToken cancel)
    {
        for (int i = 0; Native.Modified && i < 60; i++)
            if (cancel.WaitHandle.WaitOne(20) || !original.StillHere() || web is { Focused: false }) return false;
        if (Native.Modified || cancel.IsCancellationRequested) return false;
        return web == null && prefix.Length > verified
            ? WaitForBatch(original, prefix, verified, cancel, out _)
            : original.MatchesWrittenText(original.Recheck(cancel), prefix);
    }
}
