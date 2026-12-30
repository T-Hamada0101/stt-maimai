using System.Runtime.InteropServices;

namespace Maimai.VoiceInputIme;

/// <summary>認識履歴の小窓。閉じても破棄せず隠すだけで、文は完全終了まで残る。</summary>
internal sealed class VoiceHistoryWindow : CapsuleWindow
{
    private readonly VoiceHistory history;
    private readonly TextBox box;
    private readonly Label hint;
    private readonly Button copy, clear;

    /// <summary>消去の確認中に録音を始めると、確認後に届いた文まで消えるため、開始を止める目印にする。</summary>
    internal bool Confirming { get; private set; }

    internal VoiceHistoryWindow(VoiceHistory history, Icon? icon) : base("音声入力IME の認識履歴", "認識履歴", "履歴を閉じる")
    {
        this.history = history;
        Icon = icon;
        // カプセルの子にすると常に最前面になり、貼り付け先を隠してしまう。
        ShowInTaskbar = true;
        // TextBox自体には余白がないため、同じ色のパネルで囲む。
        var frame = new Panel { Bounds = new(24, 86, 408, 190), BackColor = Raised, Padding = new(12, 10, 4, 10) };
        box = new TextBox
        {
            AccessibleName = "認識した文", Multiline = true, ReadOnly = true, HideSelection = false, WordWrap = true,
            MaxLength = 0, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill,
            BackColor = Raised, ForeColor = Color.White, Font = new Font(Font.FontFamily, 11f)
        };
        box.HandleCreated += (_, _) => SetWindowTheme(box.Handle, "DarkMode_Explorer", null);
        frame.Controls.Add(box);
        Controls.Add(frame);
        hint = Caption("", 26, 282, 404, 32, 9.5f, false);
        clear = Command("すべて消去", 14, 337, 110, 40, false);
        clear.Click += (_, _) => Clear();
        copy = Command("すべてコピー", 300, 337, 132, 40, true);
        copy.Click += (_, _) => Copy();
        box.MouseUp += (_, _) => Relabel();
        box.KeyUp += (_, _) => Relabel();
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        history.Changed += Reload;
        Reload();
    }

    internal void Open(Rectangle anchor)
    {
        if (!Visible)
        {
            Location = Beside(anchor, Size, Screen.FromRectangle(anchor).WorkingArea);
            Show();
        }
        // Windowsが前面への切り替えを断ると裏に開いたままになるため、重なり順だけは必ず上げる。
        TopMost = true;
        TopMost = false;
        Activate();
        box.Focus();
        ToEnd();
    }

    private void Reload()
    {
        int start = box.SelectionStart, count = box.SelectionLength;
        box.Text = history.Text;
        // 追記は末尾だけなので、コピーしようと選んでいた範囲はそのまま戻せる。
        if (count > 0 && start + count <= box.TextLength) box.Select(start, count);
        else ToEnd();
        bool any = history.Text.Length > 0;
        copy.Enabled = clear.Enabled = any;
        Tell(any ? "入力できなかった文です。完全終了すると消えます。" : "まだありません。入力先がないときに話した文が、ここに残ります。");
        Relabel();
    }

    private void ToEnd()
    {
        box.Select(box.TextLength, 0);
        box.ScrollToCaret();
    }

    private void Relabel() => copy.Text = box.SelectionLength > 0 ? "選択をコピー" : "すべてコピー";

    private void Tell(string text, bool warning = false)
    {
        hint.ForeColor = warning ? Amber : Soft;
        hint.Text = text;
    }

    private void Copy()
    {
        if (history.Text.Length == 0) return;
        try
        {
            Clipboard.SetText(history.ToCopy(box.SelectedText));
            Tell("コピーしました。貼り付け先で Ctrl + V を押します。");
        }
        catch (ExternalException) { Tell("コピーできませんでした。少し待ってから、もう一度お試しください。", true); }
    }

    private void Clear()
    {
        Confirming = true;
        try
        {
            if (MessageBox.Show(this, "認識履歴をすべて消去しますか？", Text, MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK) history.Clear();
        }
        finally { Confirming = false; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) history.Changed -= Reload;
        base.Dispose(disposing);
    }

    [DllImport("uxtheme", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(nint window, string? app, string? ids);
}
