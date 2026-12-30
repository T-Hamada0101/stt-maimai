namespace Maimai.VoiceInputIme;

/// <summary>トレイ常駐と、カプセル・トレイの両方から開く操作。</summary>
internal sealed partial class VoicePanel
{
    private readonly NotifyIcon tray = new();
    private readonly CapsuleIcons icons = new();
    private readonly CapsuleMenu trayMenu = new();
    private AboutWindow? about;
    private readonly VoiceHistory history = new();
    private VoiceHistoryWindow? historyWindow;

    private void SetupTray()
    {
        trayMenu.Opening += (_, e) =>
        {
            trayMenu.Items.Clear();
            // 消去の確認を開いたまま終了すると、親のいない確認画面が残る。
            if (closing || historyWindow is { Confirming: true }) { e.Cancel = true; return; }
            trayMenu.Items.Add(Visible ? "トレイにしまう" : "カプセルを表示", null, (_, _) => { if (Visible) HidePanel(); else ShowPanel(); });
            AddCommon(trayMenu);
            e.Cancel = false; // 項目が空の状態から開くと、既定では取り消される。
        };
        tray.Text = Text;
        tray.ContextMenuStrip = trayMenu;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowPanel(); };
        tray.Visible = true;
    }

    private void AddCommon(ContextMenuStrip items)
    {
        items.Items.Add(new ToolStripMenuItem("認識履歴", null, (_, _) => OpenHistory()));
        items.Items.Add(new ToolStripMenuItem("設定…", null, (_, _) => { ShowPanel(); OpenSettings(); }) { Enabled = ready && round == null });
        items.Items.Add("About…", null, (_, _) => BeginInvoke(() =>
        {
            if (closing) return;
            if (about is null || about.IsDisposed)
            {
                about = new AboutWindow { Icon = Icon };
                about.Show();
            }
            if (about.WindowState == FormWindowState.Minimized) about.WindowState = FormWindowState.Normal;
            about.Activate();
        }));
        items.Items.Add(new ToolStripSeparator());
        items.Items.Add(new ToolStripMenuItem("完全終了", null, (_, _) => Quit()));
    }

    private void OpenHistory()
    {
        if (closing) return;
        historyWindow ??= new(history, Icon);
        // メニューが元の画面へ前面を戻した後に開く。先に開くと、履歴が裏に回る。
        BeginInvoke(() => { if (!closing) historyWindow.Open(VisibleCapsule); });
    }

    private void ShowPanel()
    {
        if (closing) return;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        if (!Visible) Show();
        // しまっている間に画面構成が変わっても、見える位置へ戻す。
        KeepOnScreen();
        Render();
    }

    /// <summary>窓は作り直さず、キー登録を維持する。見えないまま録音は続けない。</summary>
    private void HidePanel()
    {
        Abort();
        settings?.Close(); // 保存前の選択は反映しない。
        Hide();
    }

    private void Quit()
    {
        closing = true;
        Close();
    }
}
