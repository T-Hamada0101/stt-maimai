using System.Windows.Automation;

namespace Maimai.VoiceInputIme;

/// <summary>デスクトップ版のメッセージ作成欄。アプリ内ブラウザーや検索、ターミナルには送らない。</summary>
internal static class DesktopComposer
{
    // 共通パッケージのローカル画面では、URL も同じ場合がある。表示名や下書きの内容で推測しない。
    internal static ChatApp? Resolve(ChatApp app, string url, bool writableProseMirror)
    {
        if (app != ChatApp.OpenAI) return IsDocument(app, url, writableProseMirror) ? app : null;
        bool chat = IsDocument(ChatApp.ChatGPT, url);
        bool codex = IsDocument(ChatApp.Codex, url);
        return (chat, codex) switch
        {
            (true, true) => ChatApp.OpenAI,
            (true, false) => ChatApp.ChatGPT,
            (false, true) => ChatApp.Codex,
            _ => null
        };
    }

    internal static bool IsDocument(ChatApp app, string url, bool writableProseMirror = false)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 || !uri.IsDefaultPort)
            return false;
        // Electron のローカル画面と、デスクトップ版が表示する公式の会話画面に限定する。
        return app switch
        {
            ChatApp.ChatGPT => uri.Scheme == "app" && uri.Host is "-" or "chatgpt" or "localhost" && IsLocalChat(uri) ||
                uri.Scheme == "https" && uri.Host == "chatgpt.com" && IsChatPath(app, uri, false),
            ChatApp.Codex => uri.Scheme == "app" && uri.Host is "-" or "codex" or "localhost" && IsLocalChat(uri) ||
                uri.Scheme == "https" && uri.Host == "chatgpt.com" && IsLocalChat(uri) &&
                (uri.AbsolutePath == "/codex" || uri.AbsolutePath.StartsWith("/codex/", StringComparison.Ordinal)),
            ChatApp.Claude => uri.Scheme == "app" && uri.Host is "-" or "claude" or "localhost" ||
                uri.Scheme == "https" && uri.Host == "claude.ai" && IsChatPath(app, uri, writableProseMirror),
            // Copilot の外枠は edge://。編集欄に最も近い文書で判定する。
            ChatApp.Copilot => uri.Scheme == "https" && uri.Host == "cr.m365copilotapp.svc.cloud.microsoft" &&
                IsChatPath(app, uri, false),
            _ => false
        };
    }

    private static string[] Parts(string path) =>
        Uri.UnescapeDataString(path).ToLowerInvariant().Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static bool Excluded(string[] parts) =>
        parts.Any(p => p is "settings" or "account" or "admin" or "auth" or "login" or "oauth" or
            "signup" or "billing" or "search" or "share" or "public");

    private static bool IsLocalChat(Uri uri) =>
        !Excluded(Parts(uri.AbsolutePath)) && !ExcludedFragment(uri);

    private static bool ExcludedFragment(Uri uri) =>
        Excluded(Parts(uri.Fragment.TrimStart('#').Split('?')[0]));

    private static bool IsChatPath(ChatApp app, Uri uri, bool writableProseMirror)
    {
        var parts = Parts(uri.AbsolutePath);
        if (Excluded(parts)) return false;
        if (app == ChatApp.ChatGPT)
            return !ExcludedFragment(uri) && parts is [] or ["c", _] or ["g", _] or ["g", _, "c", _] or ["g", _, "project"];
        if (app == ChatApp.Copilot)
            return parts is ["hwav2", "home" or "chat" or "chats" or "conversation" or "conversations", ..];
        // Claude Desktop の作成欄は /chat や /new 以外でも開く。未知の経路は、実機で確認した
        // 書き込み可能な ProseMirror の Edit に限る。会話の変更は元の URL 全体で照合する。
        return writableProseMirror || parts is [] or ["new" or "chat" or "code" or "cowork" or "project", ..];
    }

    internal static bool IsProseMirror(string classes) =>
        classes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("ProseMirror");

    internal static bool IsEditor(ChatApp app, ControlType type, string id, string classes, string name)
    {
        if (app is not (ChatApp.ChatGPT or ChatApp.OpenAI or ChatApp.Codex or ChatApp.Claude or ChatApp.Copilot) ||
            (type != ControlType.Edit && type != ControlType.Group && type != ControlType.ComboBox)) return false;
        if (name.Contains("検索", StringComparison.Ordinal) || name.Contains("search", StringComparison.OrdinalIgnoreCase) ||
            id.Contains("search", StringComparison.OrdinalIgnoreCase) || id.Contains("terminal", StringComparison.OrdinalIgnoreCase))
            return false;

        // ProseMirror はアクセシビリティ名が空のことがある。スタイルの部分一致では判定しない。
        var tokens = classes.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Contains("xterm-helper-textarea") || tokens.Contains("inputarea") ||
            tokens.Contains("cm-content")) return false;
        // Copilot は AutomationId が空で、表示名は言語や入力状態によって変わる。
        if (app == ChatApp.Copilot)
            return type == ControlType.Edit && tokens.Contains("fai-EditorInput__input");
        if (tokens.Contains("ProseMirror")) return true;
        return app switch
        {
            ChatApp.ChatGPT or ChatApp.OpenAI or ChatApp.Codex => id is "prompt-textarea" or "composer-input" ||
                app != ChatApp.Codex && name is "Message ChatGPT" or "Ask ChatGPT" or "ChatGPT にメッセージを送信" ||
                app != ChatApp.ChatGPT && name is "Message Codex" or "Ask Codex" or "Codex にメッセージを送信" or "Codex に依頼する",
            ChatApp.Claude => id == "chat-input" || name is "Message Claude" or "Reply to Claude" or
                "Claude にメッセージを送信" or "Claudeにメッセージを送信",
            _ => false
        };
    }
}
