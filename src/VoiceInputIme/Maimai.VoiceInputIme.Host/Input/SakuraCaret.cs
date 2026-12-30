using System.Runtime.InteropServices;
using System.Text;

namespace Maimai.VoiceInputIme;

/// <summary>サクラエディタの独自ビュー。キャレットの座標と表示範囲を組み合わせて編集位置を照合する。</summary>
internal sealed record SakuraCaret(nint Status, string Caption, int ScrollX, int ScrollY,
    int Width, int Height, int PositionLabelLength, int NextCharLabelLength)
{
    public override string ToString() => "Sakura"; // タイトルはログに残さない。

    // 32/64 ビットとも親とビューの末尾に同じ共有データ版が付く。検索欄や設定画面は除く。
    internal static bool IsBody(string window, string edit)
    {
        const string view = "SakuraView";
        if (!edit.StartsWith(view, StringComparison.Ordinal)) return false;
        var version = edit[view.Length..];
        return version.Length > 0 && version.All(char.IsAsciiDigit) &&
            (window == "TextEditorWindowWP" + version || window == "TextEditorWindowM64WP" + version);
    }

    internal static EditorTarget? Read(Focus focus, nint ime, Native.Gui gui)
    {
        if (!IsInsertionPoint(focus.Edit, gui)) return null;
        nint status = GetDlgItem(focus.Window, 123); // IDW_STATUSBAR
        if (status == 0 || Native.Class(status) != "msctls_statusbar32" || !Native.IsWindowVisible(status) ||
            Native.GetWindowThreadProcessId(status, out int pid) != focus.Thread || pid != focus.Pid ||
            Native.Query(status, 0x0406) != 8 || !NoSelection(status)) return null; // SB_GETPARTS
        var title = new StringBuilder(1025);
        if (GetWindowTextW(focus.Window, title, title.Capacity) is <= 0 or >= 1024) return null;
        string caption = title.ToString();
        if (!Editable(caption) || ScrollPosition(focus.Edit) is not { } scroll ||
            LabelLength(status, 1) is not int position || position == 0 ||
            LabelLength(status, 3) is not int next || !NoSelection(status)) return null;
        return new(focus, ime, 0, 0, gui.Left, gui.Top)
        {
            Sakura = new(status, caption, scroll.X, scroll.Y, gui.Right - gui.Left, gui.Bottom - gui.Top, position, next)
        };
    }

    internal static bool Editable(string caption) => !caption.Contains("ビューモード") &&
        !caption.Contains("上書き禁止") && !caption.Contains("キーマクロの記録中");

    // 標準の挿入カーソルは縦棒。文字幅のブロック（上書き）やドラッグ途中では書かない。
    internal static bool IsInsertionPoint(nint edit, Native.Gui g) =>
        g.Caret == edit && g.Capture == 0 && g.Bottom > g.Top && g.Right - g.Left is 1 or 2;

    // 別の Windows アカウントからも、文字列本体を取得せず SB_GETTEXTLENGTHW の下位ワードを読める。
    // 先頭区画は通常空で、選択・矩形選択・選択ロック中は文字数などが表示される。
    internal static int? StatusLength(nint? result) =>
        result is { } value ? (int)(value & 0xffff) : null;

    private static int? LabelLength(nint status, nuint index) =>
        StatusLength(Native.Query(status, 0x040C, index));
    internal static bool NoSelection(nint status) => LabelLength(status, 0) == 0;

    private static (int X, int Y)? ScrollPosition(nint view)
    {
        int x = -1, y = -1;
        nint bar = 0;
        for (int i = 0; i < 5; i++)
        {
            bar = FindWindowExW(view, bar, "ScrollBar", null);
            if (bar == 0) return y < 0 ? null : (x, y);
            var style = Native.GetWindowLongPtrW(bar, -16);
            if ((style & 0x18) != 0) continue; // サイズ変更用グリップ
            if (style == 0 || Native.Query(bar, 0x00E1) is not { } pos || pos < 0) return null; // SBM_GETPOS
            if ((style & 1) != 0) y = (int)pos;
            else x = (int)pos; // 水平スクロールバーは設定により省略される。
        }
        return null;
    }

    // SakuraView は挿入文字列を読み戻せない。折り返しやスクロールを含めてカーソルの前進を確認する。
    // 保存前の文書に「更新」が付くので、挿入後に限りタイトルの一致は求めない。
    internal static bool HasAdvanced(EditorTarget original, EditorTarget? result)
    {
        if (original.Sakura is not { } before || result?.Sakura is not { } after ||
            original.Focus != result.Focus || original.Ime != result.Ime ||
            before.Status != after.Status || before.NextCharLabelLength != after.NextCharLabelLength ||
            before.Height != after.Height || before.Width != after.Width) return false;
        if (after.ScrollY != before.ScrollY) return after.ScrollY > before.ScrollY;
        if (result.Y != original.Y) return result.Y > original.Y;
        if (after.ScrollX != before.ScrollX) return after.ScrollX > before.ScrollX;
        return result.X > original.X;
    }

    [DllImport("user32")] private static extern nint GetDlgItem(nint parent, int id);
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowExW(nint parent, nint after, string name, string? title);
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetWindowTextW(nint window, StringBuilder text, int size);
}
