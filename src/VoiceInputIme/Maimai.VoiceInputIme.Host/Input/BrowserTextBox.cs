using System.Windows.Automation;

namespace Maimai.VoiceInputIme;

/// <summary>ブラウザー本体の操作欄と、ページ内のテキスト入力欄を区別する。</summary>
internal static class BrowserTextBox
{
    // 編集できる検索候補付きの欄も ComboBox になる。書き込み可能な値とキャレットは別途必須。
    internal static ChatApp? Identify(ChatApp browser, ControlType type, string name, string title, string url, string classes = "")
    {
        if (browser is not (ChatApp.Chrome or ChatApp.Edge) ||
            (type != ControlType.Edit && type != ControlType.ComboBox) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0) return null;

        // サイドパネルは従来の条件を保ち、別の欄を通常の入力欄として拾わない。
        if (ChatPrompt.IsGeminiPath(uri))
            return browser == ChatApp.Chrome && type == ControlType.ComboBox &&
                name == "Gemini へのプロンプトを入力" && ChatPrompt.IsSidePanel(title, url) ? ChatApp.Gemini : null;
        if (title.StartsWith("Gemini Chrome ::", StringComparison.Ordinal) ||
            classes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("xterm-helper-textarea")) return null;

        if (uri.Scheme is "https" or "http" && uri.Host.Length > 0) return browser;
        return uri.IsFile && !uri.IsUnc && uri.Host.Length == 0 ? browser : null;
    }

    // 空欄でも TextPattern がラベルや placeholder の一部を返す。実際の値と照合し、
    // 複数行の改行表現だけを揃える。前後の空白・空行や案内文と同じ入力済みの文字は残す。
    internal static (string Before, string After)? Position(string value, string before, string after)
    {
        if (value.Length == 0) return ("", "");
        value = value.Replace("\r\n", "\n");
        before = before.Replace("\r\n", "\n");
        after = after.Replace("\r\n", "\n");
        if (value == before + after) return (before, after);
        // textarea の最終行が空だと、TextPattern にだけ余分な改行が 1 つ現れる。
        if (value.EndsWith('\n') && before + after == value + "\n")
            return after.Length == 0 ? (value, "") : (before, after[..^1]);
        return null;
    }

    // 1 文字ごとにページ全体をたどらず、直前に確認した入力欄だけを短時間参照する。
    // 別の欄に自動移動した場合も、そこで続きを書き始めない。
    internal sealed class Watch(AutomationElement edit, CacheRequest fields)
    {
        internal static Watch? Bind(EditorTarget target)
        {
            var edit = AutomationElement.FocusedElement;
            if (edit == null || edit.Current.ProcessId != target.Focus.Pid ||
                !edit.Current.HasKeyboardFocus || edit.Current.IsPassword ||
                string.Join(".", edit.GetRuntimeId()) != target.Prompt?.ElementId) return null;
            // 要素の属性をまとめて読み、ブラウザーとの往復を減らす。値は毎回取り直す。
            var fields = new CacheRequest { TreeScope = TreeScope.Element };
            fields.Add(AutomationElement.HasKeyboardFocusProperty);
            fields.Add(AutomationElement.IsEnabledProperty);
            fields.Add(AutomationElement.IsOffscreenProperty);
            fields.Add(AutomationElement.IsPasswordProperty);
            fields.Add(ValuePattern.IsReadOnlyProperty);
            fields.Add(ValuePattern.ValueProperty);
            return new(edit, fields);
        }

        internal bool Focused => edit.Current.HasKeyboardFocus;

        internal bool Advanced(string before, string after, CancellationToken cancel)
        {
            string expected = before + after;
            string pending = before[..^1] + after;
            long until = Environment.TickCount64 + 350;
            do
            {
                if (cancel.IsCancellationRequested) return false;
                var snapshot = edit.GetUpdatedCache(fields);
                var c = snapshot.Cached;
                if (!c.HasKeyboardFocus || c.IsPassword || !c.IsEnabled || c.IsOffscreen ||
                    snapshot.GetCachedPropertyValue(ValuePattern.IsReadOnlyProperty, true) is not false ||
                    snapshot.GetCachedPropertyValue(ValuePattern.ValueProperty, true) is not string raw) return false;
                string current = raw.Replace("\r\n", "\n");
                if (current == expected)
                    return EditorTarget.ReadCaret(edit, MaxRange) is { } caret &&
                        Position(current, caret.Before, caret.After) == (before, after) && edit.Current.HasKeyboardFocus;
                if (current != pending) return false;
            } while (Environment.TickCount64 < until && !cancel.WaitHandle.WaitOne(5));
            return false;
        }
    }

    internal const int MaxRange = ChatPrompt.MaxDraft + 1;
}
