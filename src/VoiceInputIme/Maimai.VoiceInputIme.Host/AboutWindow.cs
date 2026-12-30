using System.Diagnostics;

namespace Maimai.VoiceInputIme;

internal sealed class AboutWindow : Form
{
    private static readonly string Root = AppContext.BaseDirectory;
    private readonly Button check = new() { Text = "更新を確認", AutoSize = true };
    private readonly Label status = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly ComboBox licenses = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox body = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill, BackColor = SystemColors.Window, MaxLength = 0 };

    public AboutWindow()
    {
        Text = "About — stt-maimai";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(580, 510);
        MinimumSize = new(470, 410);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16), ColumnCount = 1, RowCount = 6 };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (int i = 0; i < 6; i++) layout.RowStyles.Add(i == 4 ? new(SizeType.Percent, 100) : new(SizeType.AutoSize));
        Controls.Add(layout);
        var version = typeof(AboutWindow).Assembly.GetName().Version!;
        layout.Controls.Add(new Label { Text = $"stt-maimai   v{version.ToString(version.Revision == 0 ? 3 : 4)}",
            AutoSize = true, Font = new Font(Font.FontFamily, 15, FontStyle.Bold) });
        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new(0, 8, 0, 12) };
        row.Controls.AddRange([check, status]);
        row.SizeChanged += (_, _) => status.MaximumSize = new(Math.Max(1, row.ClientSize.Width - check.Width - 16), 0);
        layout.Controls.Add(row);
        check.Click += CheckUpdates;
        layout.Controls.Add(new Label { Text = "ライセンスと著作権表示", AutoSize = true });
        layout.Controls.Add(licenses);
        layout.Controls.Add(body);
        var close = new Button { Text = "閉じる", AutoSize = true, Anchor = AnchorStyles.Right };
        close.Click += (_, _) => Close();
        CancelButton = close;
        layout.Controls.Add(close);

        var entries = new List<(string Title, string File)>
        {
            ("stt-maimai 本体 — MIT", ""),
            ("Haas-ja-v1.0 · Third Intelligence / GGUF · Sakasegawa — Apache 2.0", "speech/licenses-LICENSE-2.0.txt"),
            ("speech.cpp · Sakasegawa — MIT", "speech/nyosegawa-LICENSE"),
            ("Silero VAD · Silero Team — MIT", "speech/snakers4-LICENSE"),
            ("ggml — MIT", "speech/ggml-LICENSE"),
            ("cpp-httplib — MIT", "speech/cpp-httplib-LICENSE"),
            ("miniaudio — Public Domain / MIT-0", "speech/miniaudio-LICENSE")
        };
        foreach (string fx in new[] { "Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App" })
            foreach (string name in new[] { "LICENSE", "LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT" })
                if (File.Exists(Path.Combine(Root, $"{fx}-{name}")))
                    entries.Add(($"{fx} — {name}", $"{fx}-{name}"));
        foreach (var entry in entries) licenses.Items.Add(entry.Title);
        licenses.SelectedIndexChanged += (_, _) =>
        {
            try { body.Text = ReadLicense(entries[licenses.SelectedIndex].File).ReplaceLineEndings(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { body.Text = "ライセンスを読み込めませんでした。"; }
        };
        licenses.SelectedIndex = 0;
    }

    internal static string ReadLicense(string file)
    {
        if (file.Length != 0) return File.ReadAllText(Path.Combine(Root, file));
        using var reader = new StreamReader(typeof(AboutWindow).Assembly.GetManifestResourceStream("Maimai.LICENSE")!);
        return reader.ReadToEnd();
    }

    private async void CheckUpdates(object? sender, EventArgs e)
    {
        check.Enabled = false;
        status.Text = "確認中…";
        try
        {
            var result = await Task.Run(() => CheckAsync(Root)).WaitAsync(TimeSpan.FromSeconds(25));
            if (!IsDisposed) status.Text = result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException
            or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            if (!IsDisposed) status.Text = "更新を確認できません。接続先を確認してください。";
        }
        finally { if (!IsDisposed) check.Enabled = true; }
    }

    internal static async Task<string> CheckAsync(string root)
    {
        string launcher = Path.Combine(root, "Maimai.exe");
        string source = Path.Combine(root, "update-source.txt");
        if (!File.Exists(launcher) || !File.Exists(source) || string.IsNullOrWhiteSpace(File.ReadAllText(source)))
            return "この環境では更新先が設定されていません。";

        // 配布済みランチャーに署名検証と次回起動用の保存を任せる。
        using var process = Process.Start(new ProcessStartInfo(launcher, "--check-only")
        {
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true
        })!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            return "タイムアウトしました。接続先を確認してください。";
        }
        return process.ExitCode switch
        {
            0 when File.Exists(Path.Combine(root, "pending.pkg")) => "更新候補があります。完全終了後に Maimai.exe から起動してください。",
            0 => "最新バージョンです。",
            2 => "更新処理中です。しばらくしてから再確認してください。",
            _ => "更新を確認できません。接続先または更新ログを確認してください。"
        };
    }
}
