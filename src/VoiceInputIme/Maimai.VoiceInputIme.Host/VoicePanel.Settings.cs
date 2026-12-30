namespace Maimai.VoiceInputIme;

internal sealed partial class VoicePanel
{
    private readonly KeyBindings bindings;
    private readonly KeySettingsStore keyStore = KeySettingsStore.ForUser();
    private VoiceSettingsDialog? settings;
    private bool settingsOpen;

    private void InitializeKeys()
    {
        var initial = demo ? KeySettings.Demo : keyStore.Load();
        if (bindings.Initialize(initial) is { } error)
        {
            Notice("キーを登録できません", error + " 右クリックで設定を開けます。");
            return;
        }
        ShowIdle();
    }

    private IDisposable? ListenForKeys(HookKeys choice)
    {
        var listener = new SingleKey(choice, () =>
        {
            if (!closing && !settingsOpen && IsHandleCreated && bindings.Current.Hook == choice)
                BeginInvoke(() => { if (bindings.Current.Hook == choice) Toggle(fromKeyboard: true); });
        });
        if (listener.Registered) return listener;
        listener.Dispose();
        return null;
    }

    private void OpenSettings()
    {
        if (settings is { IsDisposed: false }) { settings.Activate(); return; }
        if (!ready || closing || settingsOpen || locating || round != null) return;
        settingsOpen = true;
        // メニューの Invoke を先に返す。クリックの中で開くと、
        // メニューが元の画面へ前面を戻すときに設定画面が前面を失う。
        BeginInvoke(ShowKeyDialog);
    }

    /// <summary>
    /// モーダルにすると、開いている間カプセルが動かせず、重なったときに逃がせない。
    /// 代わりに開いている間は録音の開始だけを止める（設定中のキー操作でマイクを動かさないため）。
    /// </summary>
    private void ShowKeyDialog()
    {
        if (closing || IsDisposed || round != null) { settingsOpen = false; return; }
        var current = demo ? (bindings.Current.ShortcutId == 0 ? KeySettings.Demo : bindings.Current) : keyStore.Load();
        var dialog = new VoiceSettingsDialog(current, demo, value => bindings.Apply(value, demo ? null : keyStore.Save));
        dialog.FormClosed += (_, _) =>
        {
            settings = null;
            settingsOpen = false;
            // 保留中の文とコピーボタンは設定を変更しても残す。
            if (dialog.Saved && !closing && !state.Copy) ShowIdle();
        };
        settings = dialog;
        dialog.Show(this);
        dialog.Activate();
    }
}
