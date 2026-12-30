using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace Maimai.VoiceInputIme;

internal enum Delivery { Inserted, Editing, Held, Unknown }
// 次の発話は、直前の書き込みで照合した位置だけに追記する。あとから前面の欄を取り直さない。
// 途中で止めた場合の VerifiedPrefix は履歴から除く文字数。追記を再開する根拠にはしない。
internal readonly record struct WriteResult(Delivery Status, EditorTarget? Next = null, int VerifiedPrefix = 0);

/// <summary>変換途中や選択中に既存文字を置き換えない。認識前と確定直前で同じ欄・位置を要求する。</summary>
internal sealed record EditorTarget(Focus Focus, nint Ime, int Offset, int Length, int X, int Y,
    string? Before = null, string? After = null)
{
    internal const int MaxInput = 1024;
    internal TerminalInput? Terminal { get; init; }
    internal string? Sheet { get; init; }
    internal ChatPrompt? Prompt { get; init; }
    internal SakuraCaret? Sakura { get; init; }

    public override string ToString() => Focus.Field.ToString(); // 下書き・セルの内容は出力しない。

    internal static EditorTarget? Read(Focus expected, CancellationToken cancel = default) =>
        expected.Field == Field.Chromium ? ReadPrompt(expected, null, cancel) : Read(expected, null, out _);

    internal EditorTarget? Recheck(CancellationToken cancel)
    {
        if (Prompt == null) return Read(Focus, cancel);
        return ReadPrompt(Focus, this, cancel);
    }

    private static EditorTarget? ReadPrompt(Focus focus, EditorTarget? previous, CancellationToken cancel)
    {
        return ChatPrompt.ReadAvailable(() =>
        {
            var actual = Read(focus, previous, out bool unavailable);
            return (actual, unavailable);
        }, cancel);
    }

    private static EditorTarget? Read(Focus expected, EditorTarget? previous, out bool unavailable)
    {
        unavailable = false;
        if (Focus.Read(out var g) is not { } f || f != expected || !f.IsSupportedApp(out var app) ||
            Native.Composing(f.Edit) || Native.Candidate(g)) return null;
        if (f.Field == Field.Terminal)
        {
            var pane = TerminalInput.Read(f);
            return pane == null ? null : new EditorTarget(f, Native.Mode(f.Edit) ?? -1, 0, 0, 0, 0) { Terminal = pane };
        }
        var ime = Native.Mode(f.Edit);
        // 高負荷時に WM_IME_CONTROL の照会だけが一度タイムアウトすることがある。
        // 同じ欄・同じキャレットで変換中でも選択操作中でもない場合に限り、状態の照会だけをやり直す。
        if (ime == null)
        {
            if (Focus.Read(out var now) != f || now.Capture != 0 || now.Caret != g.Caret ||
                now.Left != g.Left || now.Top != g.Top || now.Right != g.Right || now.Bottom != g.Bottom ||
                Native.Composing(f.Edit) || Native.Candidate(now)) return null;
            ime = Native.Mode(f.Edit);
        }
        if (ime is not (0 or 1) || previous != null && ime != previous.Ime) return null;
        switch (f.Field)
        {
            case Field.Chromium:
                return app is { } chat ? ChatPrompt.Read(f, ime.Value, chat, previous?.Prompt, out unavailable) : null;
            case Field.Sakura:
                return SakuraCaret.Read(f, ime.Value, g);
            case Field.Notepad:
                var style = Native.GetWindowLongPtrW(f.Edit, -16);
                if (style == 0 || (style & 0x820) != 0 || NotePosition(f.Edit) is not { } pos) return null;
                return new(f, ime.Value, pos.Position, pos.Length, 0, 0);
            case Field.CellEditor:
                // EXCEL6 の EM_GETSEL は常時0。数式バーの選択と本文を組み合わせて編集位置を得る。
                if (g.Caret != f.Edit || g.Bottom <= g.Top) return null;
                var bar = AutomationElement.FromHandle(f.Window)?.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "FormulaBar"));
                if (bar == null || bar.Current.ProcessId != f.Pid || bar.Current.IsPassword ||
                    bar.Current.ClassName != "XLFormulaBarEditor" || ReadCaret(bar, 1024) is not { } caret) return null;
                var (before, after) = caret;
                if (UnsafeExcel(before + after)) return null;
                return new(f, ime.Value, before.Length, before.Length + after.Length,
                    g.Left, g.Top, before, after);
            case Field.Grid:
                return ExcelGrid.Capture(f, ime.Value);
            default: return null;
        }
    }

    internal static (string Before, string After)? ReadCaret(AutomationElement edit, int limit) =>
        ReadCaret(edit, limit, out _);

    internal static (string Before, string After)? ReadCaret(AutomationElement edit, int limit, out bool unavailable,
        bool requireWritableText = false)
    {
        unavailable = true;
        if (!edit.TryGetCurrentPattern(TextPattern.Pattern, out var pattern)) return null;
        var text = (TextPattern)pattern;
        var spans = text.GetSelection();
        // 読み取れない場合と、選択中で置換してはいけない場合を区別する。
        unavailable = spans.Length == 0;
        if (spans.Length != 1 || spans[0].CompareEndpoints(TextPatternRangeEndpoint.Start,
            spans[0], TextPatternRangeEndpoint.End) != 0) return null;
        var left = text.DocumentRange;
        if (requireWritableText && left.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is not false) return null;
        var right = left.Clone();
        left.MoveEndpointByRange(TextPatternRangeEndpoint.End, spans[0], TextPatternRangeEndpoint.Start);
        right.MoveEndpointByRange(TextPatternRangeEndpoint.Start, spans[0], TextPatternRangeEndpoint.End);
        string before = left.GetText(limit + 1), after = right.GetText(limit + 1);
        return before.Length + after.Length <= limit ? (before, after) : null;
    }

    internal static (int Position, int Length)? NotePosition(nint edit)
    {
        var raw = Native.Query(edit, 0x00B0); // EM_GETSEL の下位・上位16ビット。範囲外なら -1。
        var count = Native.Query(edit, 0x000E);
        if (raw == null || count == null || count < 0 || count > int.MaxValue) return null;
        var pos = (uint)(long)raw.Value;
        return Selection(pos, (int)count.Value);
    }

    internal static (int Position, int Length)? Selection(uint pair, int length)
    {
        var start = (int)(pair & 0xffff);
        return pair != uint.MaxValue && start == pair >> 16 && start <= length ? (start, length) : null;
    }

    // 数式開始文字は、前後の既存文字と結合した場合も拒否する。
    internal static bool UnsafeExcel(string text) => text.TrimStart() is
        ['=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠' or '{' or '\'', ..];

    internal bool Allows(string text) =>
        text.Length is > 0 and <= MaxInput && !string.IsNullOrWhiteSpace(text) &&
        !text.Any(c => char.IsControl(c) || char.IsSurrogate(c) || c is '\u2028' or '\u2029' or '\uFFFE' or '\uFFFF') &&
        (Focus.Field switch
        {
            Field.Terminal => Terminal != null && TerminalInput.Printable(text),
            Field.Notepad => true,
            Field.Sakura => Sakura != null,
            Field.Chromium => Prompt != null && Length + text.Length <= ChatPrompt.MaxDraft,
            Field.Grid or Field.CellEditor => Length + text.Length <= 1024 && !UnsafeExcel((Before ?? "") + text + (After ?? "")),
            _ => false
        });

    internal bool StillHere() => Focus.Read(out var g) == Focus && !Native.Candidate(g) &&
        (Focus.Field is not (Field.CellEditor or Field.Sakura) || (g.Caret == Focus.Edit && g.Left == X && g.Top == Y)) &&
        (Focus.Field != Field.Sakura || SakuraCaret.IsInsertionPoint(Focus.Edit, g));

    internal bool MatchesWrittenText(EditorTarget? result, string text)
    {
        if (Focus.Field == Field.Chromium)
            return Prompt != null && result == this with
            {
                Before = Before + text, Offset = Offset + text.Length, Length = Length + text.Length
            };
        return result is { Focus.Field: Field.CellEditor } && Focus.Field is Field.Grid or Field.CellEditor &&
            result.Focus.Window == Focus.Window && result.Focus.Pid == Focus.Pid && result.Focus.Layout == Focus.Layout &&
            (Focus.Field == Field.Grid || result.Focus == Focus) && result.Ime == Ime &&
            result.Before == (Before ?? "") + text && result.After == (After ?? "");
    }

    private Focus? WaitForEditor(char first, CancellationToken cancel)
    {
        var until = Environment.TickCount64 + 950;
        while (!cancel.IsCancellationRequested && Environment.TickCount64 < until && Native.GetForegroundWindow() == Focus.Window)
        {
            if (Focus.Read(out _) is { Field: Field.CellEditor } next &&
                next.Pid == Focus.Pid && next.Window == Focus.Window && next.Layout == Focus.Layout &&
                Read(next) is { After: "", Before: { } head } started && started.Focus == next &&
                started.Ime == Ime && head == first.ToString()) return next;
            Thread.Sleep(15);
        }
        return null;
    }

    // ExcelでSendInputのUnicodeを使うと、IMEオン時にカタカナが再変換された。
    // 同期送信も反映されなかったため、同一編集欄のメッセージキューにWM_CHARだけを渡す。
    // 成否は呼び出し側が数式バーと照合する。投函後の不明な結果は再送しない。
    internal WriteResult Deliver(string text, CancellationToken cancel = default)
    {
        // 停止キーが直前確認中に押された場合、ChatGPT は Insert 内で離すのを待って位置を再照合する。
        if (cancel.IsCancellationRequested || !Allows(text) || !StillHere() || (Native.Mode(Focus.Edit) ?? -1) != Ime ||
            Native.Composing(Focus.Edit) || Native.Modified && Prompt is not { IsOpenAI: true }) return new(Delivery.Held);
        if (Focus.Field == Field.Terminal) return Terminal!.Insert(Focus, text, cancel);
        if (Focus.Field == Field.Chromium) return ChatPrompt.Insert(this, text, cancel);
        if (Focus.Field is Field.Grid or Field.CellEditor)
        {
            var current = Focus;
            foreach (var ch in text)
            {
                if (cancel.IsCancellationRequested || Focus.Read(out var g) != current || Native.Modified || Native.Candidate(g))
                    return new(Delivery.Unknown);
                if (cancel.IsCancellationRequested || !Native.PostMessageW(current.Edit, 0x0102, ch, 1)) return new(Delivery.Unknown);
                if (current.Field == Field.Grid)
                {
                    var next = WaitForEditor(ch, cancel);
                    if (next == null) return new(Delivery.Unknown);
                    current = next.Value;
                }
            }
            return new(Delivery.Editing);
        }
        // サクラエディタの SakuraView も EM_REPLACESEL に対応する。選択状態を確認して一度だけ渡す。
        if (Focus.Field == Field.Sakura)
        {
            if (Sakura == null || Read(Focus) != this || !SakuraCaret.NoSelection(Sakura.Status) ||
                Native.Mode(Focus.Edit) != Ime || Native.Composing(Focus.Edit) || Native.Modified) return new(Delivery.Held);
        }
        else if (Focus.Field != Field.Notepad || NotePosition(Focus.Edit) != (Offset, Length)) return new(Delivery.Held);
        if (!StillHere() || cancel.IsCancellationRequested) return new(Delivery.Held);
        var data = Marshal.StringToHGlobalUni(text);
        try
        {
            if (!Native.ReplaceSelection(Focus.Edit, data)) return new(Delivery.Unknown);
            var after = Read(Focus);
            if (Focus.Field == Field.Sakura)
                return SakuraCaret.HasAdvanced(this, after) ? new(Delivery.Inserted, after) : new(Delivery.Unknown);
            return after == this with { Offset = Offset + text.Length, Length = Length + text.Length }
                ? new(Delivery.Inserted, after) : new(Delivery.Unknown);
        }
        finally { Marshal.FreeHGlobal(data); }
    }
}

internal static partial class Native
{
    private static readonly int[] ModifierKeys = [16, 17, 18, 91, 92];
    internal static bool Modified => ModifierKeys.Any(key => GetAsyncKeyState(key) < 0);

    internal static bool Composing(nint edit)
    {
        var context = ImmGetContext(edit);
        if (context == 0) return false;
        try { return ImmGetCompositionStringW(context, 8, 0, 0) > 0; }
        finally { ImmReleaseContext(edit, context); }
    }

    // Microsoft IMEの候補窓がキャレット近傍に重なる場合も変換中とみなす。
    internal static bool Candidate(Gui g)
    {
        if (g.Caret == 0 || g.Bottom <= g.Top) return false;
        foreach (int y in new[] { g.Bottom + 20, g.Bottom + 42, g.Top - 20, g.Top - 42 })
        {
            Point pt = new(g.Left, y);
            if (ClientToScreen(g.Caret, ref pt) &&
                Class(WindowFromPoint(pt)) is "Windows.UI.Core.CoreWindow" or "Microsoft.IME.UIManager.CandidateWindow.Host")
                return true;
        }
        return false;
    }

    [DllImport("user32")] internal static extern bool PostMessageW(nint h, uint msg, nuint w, nint l);
    [DllImport("user32")] static extern nint WindowFromPoint(Point pt);
    [DllImport("user32")] static extern bool ClientToScreen(nint h, ref Point pt);
    [DllImport("user32")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] internal static extern nint GetWindowLongPtrW(nint h, int key);
    [DllImport("imm32")] static extern nint ImmGetContext(nint h);
    [DllImport("imm32")] static extern bool ImmReleaseContext(nint h, nint c);
    [DllImport("imm32")] static extern int ImmGetCompositionStringW(nint c, uint id, nint data, uint bytes);
}
