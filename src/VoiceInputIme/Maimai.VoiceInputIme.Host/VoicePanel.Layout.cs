using System.Runtime.InteropServices;

namespace Maimai.VoiceInputIme;

/// <summary>カプセルの窓と操作。ボタンを押しても入力先のフォーカスを奪わない。</summary>
/// <remarks>
/// 常設するのは丸ボタンだけ。取消は録音・確定中、コピーは入力できなかったときだけ出す。
/// 履歴・設定・直前の文のコピー・トレイへの格納・終了は右クリックに置く。
/// </remarks>
internal sealed partial class VoicePanel
{
    private readonly ToolTip tips = new();
    // 入力先を調べるpulseとは分け、見た目の更新で他アプリへの問い合わせを増やさない。
    private readonly System.Windows.Forms.Timer frame = new() { Interval = 66 };
    private readonly System.Windows.Forms.Timer settle = new();
    private readonly float[] wave = new float[Capsule.Bars];
    private CapsuleState state = new(Phase.Busy, "準備中");
    private readonly Dictionary<Part, AccessButton> buttons = [];
    private Part hover, pressed;
    private Point? drag;
    private CapsuleMenu? menu;
    private float turn;

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x80000 | 0x40000 | 0x08; // WS_EX_NOACTIVATE | WS_EX_LAYERED | WS_EX_APPWINDOW | WS_EX_TOPMOST
            return p;
        }
    }

    private float Zoom => DeviceDpi / 96f;
    private bool Listening => round is { } r && !r.Stop.IsCancellationRequested;
    private string StopName => round switch
    {
        { ToHistory: false, Moved: false, Output.HasWritten: true, Field.Field: Field.Chromium or Field.Sakura }
            => "停止して残りを履歴に残す（追記するには録音キーで停止）",
        { ToHistory: false, Moved: false, Target.Prompt.IsWebField: true } => "停止して履歴に残す（入力するには録音キーで停止）",
        { ToHistory: false, Moved: false, Target.Prompt: not null } => "停止して履歴に残す（下書きには録音キーで停止）",
        { ToHistory: false, Moved: false, Target.Sakura: not null } => "停止して履歴に残す（本文には録音キーで停止）",
        { ToHistory: false, Moved: false } => "停止して入力",
        _ => "停止して履歴に残す"
    };

    private void LayoutPanel()
    {
        Text = demo ? "音声入力IME・合成音声テスト" : "音声入力IME";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = true;
        icons.Apply(state.Phase, this, tray, historyWindow);
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        foreach (var part in new[] { Part.Main, Part.Cancel, Part.Copy })
        {
            var button = new AccessButton();
            button.Click += (_, _) => Press(part);
            buttons.Add(part, button);
            Controls.Add(button);
        }
        frame.Tick += (_, _) =>
        {
            turn = (turn + 24) % 360;
            if (Listening)
            {
                Array.Copy(wave, 1, wave, 0, wave.Length - 1);
                wave[^1] = (float)Math.Min(1, Math.Sqrt(round!.Speech.Level / 6000d));
            }
            Render();
        };
        settle.Tick += (_, _) => { settle.Stop(); if (round == null) ShowIdle(); };
    }

    // 展開中の一時的な補正でドラッグ位置を上書きしない。
    private Point? preferredBar;
    internal Rectangle VisibleCapsule
    {
        get
        {
            var bounds = Capsule.VisibleBounds(state, Zoom);
            bounds.Offset(Location);
            return bounds;
        }
    }

    private void PlacePanel()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        preferredBar = new(area.Right - 1, area.Bottom - 1);
        KeepOnScreen();
        Render();
    }

    private void KeepOnScreen()
    {
        if (preferredBar is not { } anchor) return;
        Location = Capsule.Fit(anchor, Screen.FromPoint(anchor).WorkingArea, state, Zoom);
    }

    private void DragTo(Point mouse, Point from)
    {
        var origin = Capsule.BarOrigin(Zoom);
        var anchor = new Point(mouse.X - from.X + origin.X, mouse.Y - from.Y + origin.Y);
        Location = Capsule.Fit(anchor, Screen.FromPoint(mouse).WorkingArea, state, Zoom);
        preferredBar = new(Left + origin.X, Top + origin.Y);
    }

    private void Display(CapsuleState next, int seconds = 0)
    {
        settle.Stop();
        if (next.Phase == Phase.Listening && state.Phase != Phase.Listening) Array.Clear(wave);
        if (next.Phase != state.Phase) icons.Apply(next.Phase, this, tray, historyWindow);
        bool changed = next != state;
        state = next;
        frame.Enabled = next.Phase is Phase.Busy or Phase.Listening or Phase.Finishing;
        if (seconds > 0) { settle.Interval = seconds * 1000; settle.Start(); }
        if (!changed) return;
        KeepOnScreen();
        AccessibleName = $"{Text} {next.Label} {next.Detail}".TrimEnd();
        Render();
    }

    private void ShowIdle() => Display(!ready ? new(Phase.Busy, "準備中") :
        new(Phase.Idle, (demo ? "テスト　" : "") + bindings.Current.IdleLabel));

    /// <summary>本人の操作が必要な案内。手順は吹き出しに出し、しばらくして待機表示へ戻す。</summary>
    private void Notice(string label, string detail) => Display(new(Phase.Notice, label, detail), 8);

    /// <summary>入力していない文は、次に録音するか表示を閉じるまで見せる。</summary>
    private void Hold(string label) => Display(new(Phase.Notice, label, result, Copy: true));

    private bool CanPress(Part part) => part switch
    {
        Part.Main => ready && !closing && !locating && (round == null || Listening),
        Part.Cancel => state.Cancel && round is { Discard: false, Cancel.IsCancellationRequested: false } r &&
            (!r.Writing || Listening),
        Part.Copy => state.Copy && round == null && result.Length > 0,
        _ => false
    };

    private void Press(Part part)
    {
        if (!CanPress(part)) return;
        if (part == Part.Main) ToggleButton();
        else if (part == Part.Cancel) Abort();
        else if (part == Part.Copy) CopyResult();
    }

    private Part At(Point p) => Capsule.Hit(state, new(p.X / Zoom, p.Y / Zoom));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        pressed = At(e.Location);
        if (pressed == Part.Body) drag = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (drag is { } from)
        {
            DragTo(PointToScreen(e.Location), from);
            return;
        }
        var part = At(e.Location);
        if (part == hover) return;
        hover = part;
        Cursor = part == Part.Body ? Cursors.SizeAll : CanPress(part) ? Cursors.Hand : Cursors.Default;
        tips.SetToolTip(this, part switch
        {
            Part.Main when Listening => StopName,
            Part.Main when CanPress(part) => "録音を開始",
            Part.Cancel when round?.Speech.Updates != null => "録音を取り消す（入力済みの文は残ります）",
            Part.Cancel => "入力せずに取り消す",
            Part.Copy => "認識した文をコピー",
            Part.Body when round == null && bindings.Current is { Extra: not ExtraKey.None, ShortcutId: > 0 } keys
                => $"予備キー　{keys.BackupName}\n右クリックで履歴・設定・終了",
            Part.Body when round == null => "右クリックで履歴・設定・終了",
            _ => ""
        });
        Render();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hover = Part.None;
        Render();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right) { OpenMenu(e.Location); return; }
        if (e.Button != MouseButtons.Left) return;
        var part = pressed;
        pressed = Part.None;
        if (drag != null) { drag = null; return; }
        if (part == At(e.Location)) Press(part);
    }

    /// <summary>
    /// メニューは前面にならないと外側のクリックで閉じない。録音中に開くと入力先が変わった扱いになるため、待機中に限る。
    /// </summary>
    private void OpenMenu(Point where)
    {
        if (round != null || locating || closing || At(where) == Part.None) return;
        nint before = Native.GetForegroundWindow();
        menu?.Dispose();
        menu = new CapsuleMenu();
        menu.Items.Add(new ToolStripMenuItem("直前の文をコピー", null, (_, _) => CopyResult()) { Enabled = result.Length > 0 });
        if (state.Phase == Phase.Notice) menu.Items.Add("この表示を閉じる", null, (_, _) => ShowIdle());
        menu.Items.Add("トレイにしまう", null, (_, _) => HidePanel());
        AddCommon(menu);
        menu.Closed += (_, _) =>
        {
            // 別の画面を選んで閉じた場合は、本人が選んだ画面を優先する。
            if (!closing && before != 0 && before != Handle && Native.GetForegroundWindow() == Handle) Native.SetForegroundWindow(before);
        };
        Native.SetForegroundWindow(Handle);
        menu.Show(this, where);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (drag == null) BeginInvoke(KeepOnScreen);
        Render();
    }

    private void Render()
    {
        if (!IsHandleCreated || IsDisposed) return;
        SyncButtons();
        using var image = Capsule.Draw(state, wave, turn, CanPress(hover) ? hover : Part.None, Zoom);
        nint screen = GetDC(0), memory = CreateCompatibleDC(screen), bitmap = image.GetHbitmap(Color.FromArgb(0));
        nint old = SelectObject(memory, bitmap);
        try
        {
            var size = image.Size;
            var origin = Point.Empty;
            var blend = new Blend { Alpha = 255, Format = 1 };
            UpdateLayeredWindow(Handle, screen, 0, ref size, memory, ref origin, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    /// <summary>
    /// 読み上げと操作支援ツールのための実ボタン。見た目は透過画像が受け持ち、この部品は画面に出ない。
    /// AccessibleObjectの子だけを返す方法ではUI Automationに現れなかった。マウスは親へ通し、当たり判定を1か所に保つ。
    /// </summary>
    private sealed class AccessButton : Button
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084) { m.Result = -1; return; } // WM_NCHITTEST → HTTRANSPARENT
            base.WndProc(ref m);
        }
    }

    private void SyncButtons()
    {
        foreach (var (part, button) in buttons)
        {
            bool can = CanPress(part);
            button.AccessibleName = button.Text = part switch
            {
                Part.Cancel => "取消",
                Part.Copy => "コピー",
                _ => Listening ? StopName : round != null ? "確定中" : "開始"
            };
            button.Enabled = can;
            button.Visible = part == Part.Main || can;
            var b = Capsule.Bounds(state, part);
            if (!b.IsEmpty) button.Bounds = Rectangle.Round(new(b.X * Zoom, b.Y * Zoom, b.Width * Zoom, b.Height * Zoom));
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Blend { internal byte Operation, Flags, Alpha, Format; }

    [DllImport("user32")] private static extern bool UpdateLayeredWindow(nint window, nint screen, nint position, ref Size size,
        nint source, ref Point origin, int key, ref Blend blend, int flags);
    [DllImport("user32")] private static extern nint GetDC(nint window);
    [DllImport("user32")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint item);
}
