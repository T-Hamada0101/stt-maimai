using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace Maimai.VoiceInputIme;

// 端末の本文・コマンド履歴は読み取らない。タブやペインが変わったら送信しない。
internal sealed record TerminalInput(string RuntimeId)
{
    internal const string ModernClass = "CASCADIA_HOSTING_WINDOW_CLASS";
    internal const string ConsoleClass = "ConsoleWindowClass";

    internal static bool Printable(string text) => text.Length is > 0 and <= EditorTarget.MaxInput &&
        !string.IsNullOrWhiteSpace(text) && !text.Any(c => char.IsControl(c) || char.IsSurrogate(c) ||
        c is '\u2028' or '\u2029' or '\uFFFE' or '\uFFFF' ||
        char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);

    internal static TerminalInput? Read(Focus focus)
    {
        var a = AutomationElement.FocusedElement;
        if (a == null || a.Current.IsPassword || !a.Current.IsEnabled || a.Current.IsOffscreen) return null;
        var id = a.GetRuntimeId();
        if (id == null || id.Length < 2 || id[0] != 42 /* HWND ベースの UIA ID */) return null;
        switch (Native.Class(focus.Window))
        {
            case ModernClass when a.Current.ProcessId == focus.Pid && id[1] == unchecked((int)focus.Edit) &&
                a.Current.ClassName == "TermControl" && a.Current.ControlType == ControlType.Text:
                break;
            case ConsoleClass when a.Current.ControlType == ControlType.Document &&
                id[1] == unchecked((int)focus.Window):
                break;
            default: return null;
        }
        if (!a.TryGetCurrentPattern(TextPattern.Pattern, out var pattern) ||
            ((TextPattern)pattern).GetSelection().Any(range => range.CompareEndpoints(
                TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End) != 0)) return null;
        return new(string.Join('.', id));
    }

    internal WriteResult Insert(Focus focus, string text, CancellationToken cancel)
    {
        if (!Printable(text) || cancel.IsCancellationRequested || Read(focus) != this) return new(Delivery.Held);
        int sent = 0;
        foreach (char c in text)
        {
            if (cancel.IsCancellationRequested || Native.Modified || Focus.Read(out var g) != focus ||
                Native.Candidate(g) || Native.Composing(focus.Edit) || !Native.PostMessageW(focus.Edit, 0x0102, c, 1))
                return new(sent == 0 ? Delivery.Held : Delivery.Unknown);
            sent++;
        }
        return new(Delivery.Inserted);
    }
}
