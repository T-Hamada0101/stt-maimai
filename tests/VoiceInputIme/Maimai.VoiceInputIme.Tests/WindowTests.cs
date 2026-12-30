using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.ExceptionServices;

namespace Maimai.VoiceInputIme.Tests;

/// <summary>小窓を画面に出さずに組み立てる。前面の切り替えやマイクには触れない。</summary>
public sealed class WindowTests
{
    private static void OnUiThread(Action work)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() => { try { work(); } catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static T Find<T>(Control root, string name) where T : Control =>
        root.Controls.Cast<Control>().SelectMany(c => c.Controls.Cast<Control>().Prepend(c)).OfType<T>()
            .Single(c => c.AccessibleName == name || c.Text == name);

    // 親のテスト用フォームが非表示だと Visible は全て false。子自身の WS_VISIBLE で表示対象を判定する。
    private static bool ShownInParent(Control control) =>
        (Native.GetWindowLongPtrW(control.Handle, -16) & 0x10000000) != 0;

    private static void Shot(Form form, string name)
    {
        if (Environment.GetEnvironmentVariable("Maimai_IME_DESIGN_OUT") is not { Length: > 0 } folder) return;
        using var image = new Bitmap(form.Width, form.Height);
        // 非表示の窓では子が描かれないため、奥から順に重ねる。
        void Add(Control control, Point at)
        {
            _ = control.Handle;
            using (var part = new Bitmap(control.Width, control.Height))
            {
                control.DrawToBitmap(part, new(Point.Empty, control.Size));
                using var g = Graphics.FromImage(image);
                g.DrawImageUnscaled(part, at);
            }
            foreach (Control child in control.Controls)
                if (ShownInParent(child)) Add(child, new(at.X + child.Left, at.Y + child.Top));
        }
        Add(form, Point.Empty);
        image.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
    }

    [Fact]
    public void TaskbarAndTrayFollowTheCapsulePhase() => OnUiThread(() =>
    {
        using var icons = new CapsuleIcons();
        using var panel = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = true };
        using var tray = new NotifyIcon();
        icons.Apply(Phase.Busy, panel, tray, null);
        using var history = new VoiceHistoryWindow(new VoiceHistory(), panel.Icon);
        var busy = panel.Icon;
        var drawings = new HashSet<nint>();
        foreach (var phase in new[] { Phase.Busy, Phase.Idle, Phase.Listening, Phase.Finishing, Phase.Done, Phase.Notice })
        {
            icons.Apply(phase, panel, tray, history);
            var icon = Assert.IsType<Icon>(panel.Icon);
            var notification = Assert.IsType<Icon>(tray.Icon);
            Assert.Equal(SystemInformation.SmallIconSize, notification.Size);
            Assert.Same(icon, history.Icon);
            if (phase == Phase.Finishing) Assert.Same(busy, icon);
            else Assert.True(drawings.Add(icon.Handle));

            // タイトルバーなしの窓でも、Windows が問い合わせる大小のアイコンが切り替わること。
            const uint getIcon = 0x007F;
            Assert.Equal(icon.Handle, Native.Query(panel.Handle, getIcon, 1));
            Assert.Equal(icon.Handle, Native.Query(history.Handle, getIcon, 1));
            var small = Native.Query(panel.Handle, getIcon, 0) ?? 0;
            Assert.NotEqual(0, small);
            using var smallIcon = Icon.FromHandle(small);
            using var smallImage = smallIcon.ToBitmap();
            using var image = icon.ToBitmap();
            using var trayImage = notification.ToBitmap();
            foreach (var bitmap in new[] { image, smallImage, trayImage })
            {
                Assert.Equal(0, bitmap.GetPixel(0, 0).A);
                var center = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
                var face = bitmap.GetPixel(bitmap.Width / 5, bitmap.Height / 2);
                if (phase == Phase.Listening)
                {
                    Assert.Equal(Color.FromArgb(255, 111, 97).ToArgb(), face.ToArgb());
                    Assert.Equal(CapsuleWindow.Ink.ToArgb(), center.ToArgb());
                }
                if (phase == Phase.Idle) Assert.Equal(CapsuleWindow.Mint.ToArgb(), face.ToArgb());
                if (phase == Phase.Notice) Assert.Equal(CapsuleWindow.Amber.ToArgb(), face.ToArgb());
            }
            if (Environment.GetEnvironmentVariable("Maimai_IME_DESIGN_OUT") is { Length: > 0 } folder)
            {
                image.Save(Path.Combine(folder, $"icon-{phase}.png"), ImageFormat.Png);
                trayImage.Save(Path.Combine(folder, $"icon-tray-{phase}.png"), ImageFormat.Png);
            }
            icons.Apply(phase, panel, tray, history);
            Assert.Same(icon, panel.Icon);
            Assert.Same(notification, tray.Icon);
        }
    });

    [Fact]
    public void HistoryFollowsNewWordsWithoutLosingTheSelection() => OnUiThread(() =>
    {
        var history = new VoiceHistory();
        using var window = new VoiceHistoryWindow(history, null);
        window.CreateControl();
        _ = window.Handle;
        var box = Find<TextBox>(window, "認識した文");
        var copy = Find<Button>(window, "すべてコピー");
        Assert.False(copy.Enabled);
        Shot(window, "history-empty");

        history.Add("明日の会議は午後二時から始めます。");
        Assert.True(copy.Enabled);
        box.Select(3, 2);
        history.Add("資料を先に送ってください。");
        Assert.Equal("会議", box.SelectedText);
        Assert.Equal("選択をコピー", copy.Text);
        Assert.Equal(history.Text, box.Text);
        Shot(window, "history");

        history.Clear();
        Assert.Equal("", box.Text);
        Assert.False(copy.Enabled);
        Assert.Equal("すべてコピー", copy.Text);
    });

    [Theory]
    [InlineData(1540, 866)] // 右下（起動時の位置）
    [InlineData(1540, 0)]
    [InlineData(0, 0)]
    [InlineData(0, 866)]
    [InlineData(700, 300)]
    public void WindowsNeverOpenUnderTheCapsule(int x, int y)
    {
        var area = new Rectangle(0, 0, 1920, 1032);
        var capsule = new Rectangle(x, y, 380, 166);
        var window = new Rectangle(CapsuleWindow.Beside(capsule, new(456, 396), area), new(456, 396));
        Assert.False(window.IntersectsWith(capsule));
        Assert.True(area.Contains(window));
    }

    [Fact]
    public void SettingsKeepTheirSelectionInTheSharedFrame() => OnUiThread(() =>
    {
        KeySettings? applied = null;
        using var window = new VoiceSettingsDialog(new(2, ExtraKey.RightAlt), false, value => { applied = value; return null; });
        _ = window.Handle;
        Assert.True(Find<RadioButton>(window, "右Alt").Checked);
        Shot(window, "settings");
        Assert.Null(applied);
        Assert.False(window.Saved);
    });

    [Fact]
    public void MainAndBackupOptionsFitAndCanBeChangedIndependently() => OnUiThread(() =>
    {
        using var window = new VoiceSettingsDialog(KeySettings.Default, false, _ => throw new InvalidOperationException());
        _ = window.Handle;
        var main = Find<Panel>(window, "単独キー（メイン）");
        var backup = Find<Panel>(window, "予備キー（ショートカット）");
        Assert.True(main.Bottom < backup.Top);
        Assert.Equal(6, main.Controls.Count);
        Assert.Equal(4, backup.Controls.Count);
        foreach (var row in new[] { main, backup })
        {
            int last = 0;
            foreach (var option in row.Controls.OfType<RadioButton>())
            {
                Assert.True(row.ClientRectangle.Contains(option.Bounds));
                Assert.True(last <= option.Left);
                var size = TextRenderer.MeasureText(option.Text, option.Font, Size.Empty, TextFormatFlags.NoPadding);
                Assert.True(size.Width < option.Width, option.Text);
                last = option.Right;
            }
        }
        Assert.True(Find<RadioButton>(window, "右Ctrl").Checked);
        Assert.True(Find<RadioButton>(window, "Ctrl + Alt + J").Checked);
        var streaming = Find<CheckBox>(window, "録音中も話の区切りで入力する");
        Assert.True(streaming.Checked);
        Assert.True(backup.Bottom < streaming.Top);
        Assert.True(streaming.Bottom < Find<Button>(window, "保存").Top);
        var alternate = Find<CheckBox>(window, "Win + C 方式");
        Assert.False(ShownInParent(alternate));
        Shot(window, "settings-default");
        streaming.Checked = false;
        Find<RadioButton>(window, "Copilot").Checked = true;
        Find<RadioButton>(window, "Win + H").Checked = true;
        Assert.True(Find<RadioButton>(window, "Copilot").Checked);
        Assert.Contains(window.Controls.OfType<Label>(), l => l.Text.Contains("Windows 標準"));
        Shot(window, "settings-copilot");
        Assert.True(ShownInParent(alternate));
        Assert.False(alternate.Checked);
        alternate.Checked = true;
        Assert.Contains(window.Controls.OfType<Label>(), l => l.Text.Contains("Win + C で録音"));
        Shot(window, "settings-copilot-winc");
        Find<RadioButton>(window, "Caps").Checked = true;
        Assert.False(ShownInParent(alternate));
        Assert.True(Find<RadioButton>(window, "Win + H").Checked);
        Assert.False(streaming.Checked);
        Assert.False(Find<RadioButton>(window, "Copilot").Checked);
        Shot(window, "settings-caps");
        Find<RadioButton>(window, "右Fn").Checked = true;
        Find<RadioButton>(window, "F13").Checked = true;
        Assert.False(Find<Button>(window, "保存").Enabled);
        Find<RadioButton>(window, "なし").Checked = true;
        Assert.True(Find<Button>(window, "保存").Enabled);
        Assert.False(window.Saved);
        using var restored = new VoiceSettingsDialog(new(1, ExtraKey.CopilotWinC) { InsertOnPause = false }, false, _ => null);
        Assert.False(Find<CheckBox>(restored, "録音中も話の区切りで入力する").Checked);
        Assert.True(Find<RadioButton>(restored, "Copilot").Checked);
        Assert.True(Find<CheckBox>(restored, "Win + C 方式").Checked);
    });

    [Fact]
    public void MenuUsesTheCapsuleColors() => OnUiThread(() =>
    {
        using var menu = new CapsuleMenu();
        menu.Items.Add("認識履歴");
        menu.Items.Add(new ToolStripMenuItem("設定…") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("完全終了");
        menu.PerformLayout();
        menu.Size = menu.GetPreferredSize(Size.Empty);
        menu.Items[0].Select();
        using var image = new Bitmap(menu.Width, menu.Height);
        menu.DrawToBitmap(image, new(Point.Empty, menu.Size));
        Assert.Equal(CapsuleWindow.Ink.ToArgb(), image.GetPixel(menu.Width / 2, 2).ToArgb());
        if (Environment.GetEnvironmentVariable("Maimai_IME_DESIGN_OUT") is { Length: > 0 } folder)
            image.Save(Path.Combine(folder, "menu.png"), ImageFormat.Png);
    });
}
