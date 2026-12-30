namespace Maimai.VoiceInputIme;

/// <summary>メインの単独キーと予備のショートカットをまとめて変更する。保存前は実際の登録に触れない。</summary>
internal sealed class VoiceSettingsDialog : CapsuleWindow
{
    private static readonly ExtraKey[] Options =
        [ExtraKey.RightControl, ExtraKey.RightAlt, ExtraKey.FnAsF13, ExtraKey.Copilot, ExtraKey.CapsLock, ExtraKey.None];
    private readonly RadioButton[] single, backup;
    private readonly CheckBox winC, insertOnPause;
    private readonly Label singleHint, backupHint;
    private readonly Button save;

    /// <summary>「保存」で反映してから閉じたか。</summary>
    internal bool Saved { get; private set; }

    internal VoiceSettingsDialog(KeySettings current, bool demo, Func<KeySettings, string?> apply)
        : base("音声入力IME の設定", demo ? "音声入力IME の設定（テスト）" : "音声入力IME の設定", "設定を閉じる", 456)
    {
        // 他の画面の裏に回ると、録音できない理由が見えなくなる。開いている間は手前に保つ。
        TopMost = true;
        single = Choices(84, "単独キー（メイン）", Options.Select(KeySettings.SingleName).ToArray(),
            [66, 60, 56, 80, 60, 56]);
        winC = new CheckBox
        {
            Text = "Win + C 方式", Bounds = new(312, 83, 120, 26),
            Font = new Font(Font.FontFamily, 10), Cursor = Cursors.Hand,
            ForeColor = Soft, FlatStyle = FlatStyle.Flat
        };
        Controls.Add(winC);
        singleHint = Caption("", 26, 157, 404, 26, 10, false);
        backup = Choices(187, "予備キー（ショートカット）", Shortcut.Choices.Select(k => k.Name).ToArray(),
            [116, 116, 64, 94]);
        backupHint = Caption("", 26, 262, 404, 48, 10, false);

        insertOnPause = new CheckBox
        {
            Text = "録音中も話の区切りで入力する", Bounds = new(26, 315, 404, 28),
            Font = new Font(Font.FontFamily, 11, FontStyle.Bold), Cursor = Cursors.Hand,
            ForeColor = Mint, Enabled = !demo
        };
        Controls.Add(insertOnPause);
        Caption("録音キーで開始したときに有効です。取消後も入力済みの文は残ります。", 26, 343, 406, 26, 9.5f, false)
            .ForeColor = Soft;

        var reset = Command("初期値に戻す", 14, 397, 120, 40, false);
        reset.Click += (_, _) => SelectValues(demo ? KeySettings.Demo : KeySettings.Default);
        var cancel = Command("キャンセル", 199, 397, 110, 40, false);
        cancel.Click += (_, _) => Close();
        CancelButton = cancel;
        save = Command(demo ? "適用" : "保存", 320, 397, 112, 40, true);
        AcceptButton = save;
        save.Click += (_, _) =>
        {
            if (apply(Selection) is { } problem)
            {
                backupHint.ForeColor = Amber;
                backupHint.Text = problem;
                return;
            }
            Saved = true;
            Close();
        };
        SelectValues(current);
        winC.CheckedChanged += (_, _) => Explain();
        foreach (var option in single.Concat(backup))
            option.CheckedChanged += (_, _) => { if (option.Checked) Explain(); };
    }

    private KeySettings Selection
    {
        get
        {
            var main = Options[Array.FindIndex(single, c => c.Checked)];
            if (main == ExtraKey.Copilot && winC.Checked) main = ExtraKey.CopilotWinC;
            return new(Array.FindIndex(backup, c => c.Checked) + 1, main) { InsertOnPause = insertOnPause.Checked };
        }
    }

    private void SelectValues(KeySettings value)
    {
        insertOnPause.Checked = insertOnPause.Enabled && value.InsertOnPause;
        winC.Checked = value.Extra == ExtraKey.CopilotWinC;
        single[Array.IndexOf(Options, winC.Checked ? ExtraKey.Copilot : value.Extra)].Checked = true;
        backup[Math.Clamp(value.ShortcutId - 1, 0, backup.Length - 1)].Checked = true;
        Explain();
    }

    private void Explain()
    {
        var choice = Selection;
        winC.Visible = choice.Extra is ExtraKey.Copilot or ExtraKey.CopilotWinC;
        save.Enabled = choice.Error == null;
        singleHint.ForeColor = choice.Extra is ExtraKey.RightControl or ExtraKey.None ? Soft : Amber;
        singleHint.Text = choice.Extra switch
        {
            ExtraKey.RightControl => "右Ctrl だけを押して離すと、録音を開始・停止します。",
            ExtraKey.RightAlt => "右Alt は録音専用です。通常の Alt 操作には左Alt を使います。",
            ExtraKey.FnAsF13 => "キーボード側で右Fn に F13 を割り当ててください。",
            ExtraKey.Copilot => "Copilot キーが反応しない場合は「Win + C 方式」を試してください。",
            ExtraKey.CopilotWinC => "Copilot キーと Win + C で録音します。Copilot は開きません。",
            ExtraKey.CapsLock => "Caps 単独では、英数や Caps Lock を切り替えずに録音します。",
            _ => "単独キーを使わず、カプセルには予備キーを表示します。"
        };
        backupHint.ForeColor = choice.Error != null || choice.Hook.WinH ? Amber : Soft;
        backupHint.Text = choice.Error ?? (choice.Hook.WinH
            ? "起動中は Win + H で録音を開始・停止します。\nWindows 標準の音声入力は開きません。"
            : choice.Extra == ExtraKey.None
                ? "予備キーかカプセルのボタンで録音を開始・停止します。"
                : "単独キーと予備キーのどちらでも録音を開始・停止できます。");
    }

    private RadioButton[] Choices(int top, string label, string[] names, int[] widths)
    {
        Caption(label, 24, top, 280, 24, 11, true);
        // 同一パネル内の RadioButton はキーボードの矢印でも切り替えられる。
        var row = new Panel { Bounds = new(24, top + 30, 408, 42), AccessibleName = label, TabStop = false };
        Controls.Add(row);
        int left = 0;
        return names.Select((name, i) =>
        {
            var option = new RadioButton
            {
                Text = name, AccessibleName = name, Appearance = Appearance.Button, AutoSize = false,
                Bounds = new(left, 0, widths[i], 42), TabIndex = i,
                FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Font = new Font(Font, FontStyle.Bold)
            };
            left += widths[i] + 6;
            option.FlatAppearance.BorderSize = 0;
            option.Paint += (_, e) => PaintButton(option, e.Graphics, option.Checked, true);
            row.Controls.Add(option);
            return option;
        }).ToArray();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var anchor = (Owner as VoicePanel)?.VisibleCapsule ?? Owner?.Bounds ?? new Rectangle(Cursor.Position, Size.Empty);
        Location = Beside(anchor, Size, Screen.FromRectangle(anchor).WorkingArea);
    }
}
