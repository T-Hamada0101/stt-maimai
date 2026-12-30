using Maimai.Desktop.VoiceInput.Audio;
using Maimai.Desktop.VoiceInput.Recognition;
using Microsoft.Win32;
using InputFocus = Maimai.VoiceInputIme.Focus;

namespace Maimai.VoiceInputIme;

internal sealed partial class VoicePanel : Form
{
    private sealed class Round(Focus? focus, SpeechRuntime runtime, bool live, ChatApp? app) : IDisposable
    {
        internal readonly CancellationTokenSource Stop = new(TimeSpan.FromSeconds(90));
        internal readonly CancellationTokenSource Cancel = new();
        internal readonly Dictation Speech = new(runtime, live, app);
        internal readonly long Start = Environment.TickCount64;
        internal readonly Focus? Field = focus;
        internal DictationOutput Output = new(null);
        internal EditorTarget? Target => Output.Target;
        internal bool Moved, Writing, RequestedStop, KeyboardStop, Discard;
        internal long ShowWrittenUntil;
        internal long? PendingSince;
        /// <summary>入力先がない録音。途中で別の欄を選んでも、そこへは書かない。</summary>
        internal bool ToHistory = focus == null;
        internal Task<bool>? Restoring;
        // 前の文の確定中に押された録音キー。入力欄のスナップショットを開始要求と一緒に保持する。
        internal Task<EditorTarget?>? NextRecording;
        internal Task FieldCheck = Task.CompletedTask;
        internal long NextFieldCheck;
        public void Dispose() { Stop.Dispose(); Cancel.Dispose(); }
    }

    private readonly bool demo;
    private readonly SpeechRuntime runtime = new(SpeechRuntime.NativeRoot);
    private readonly System.Windows.Forms.Timer pulse = new() { Interval = 100 };
    private readonly CancellationTokenSource shutdown = new();
    private Round? round;
    private string result = "";
    private bool ready, closing, locating;
    private nint previousWindow;
    private int previousOwner;
    private long activation;

    internal VoicePanel(bool demo)
    {
        this.demo = demo;
        bindings = new(id => Shortcut.Choices[id - 1].Register(Handle, id),
            id => Shortcut.UnregisterHotKey(Handle, id), ListenForKeys);
        LayoutPanel();
        SetupTray();
        pulse.Tick += (_, _) => Watch();
        Shown += async (_, _) => await InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        PlacePanel();
        SystemEvents.SessionSwitch += SessionChanged;
        SystemEvents.PowerModeChanged += PowerChanged;
        try
        {
            await Task.Run(() => runtime.Verify(shutdown.Token, Dictation.Settings.Threads));
            if (closing) return;
            ready = true;
        }
        catch (Exception)
        {
            // ready=falseのまま待機に戻すと「準備中」に見えるため、この案内は消さない。
            if (!closing) Display(new(Phase.Notice, "音声モデルがありません", "speech フォルダーと一緒に置いて、起動し直してください。"));
            return;
        }
        InitializeKeys();
    }

    protected override void WndProc(ref Message m)
    {
        // 一部の操作支援ツールはボタンを押す前にパネル自体をアクティブにする。
        // WM_ACTIVATEに実際の直前ウィンドウが通知されたときだけ、本人のボタン操作に備える。
        if (m.Msg == 0x0006)
        {
            previousWindow = (m.WParam & 0xffff) == 0 ? 0 : m.LParam;
            previousOwner = 0;
            if (previousWindow != 0)
                Native.GetWindowThreadProcessId(previousWindow, out previousOwner);
            activation = Environment.TickCount64;
        }
        if (m.Msg == 0x0021) { m.Result = 3; return; } // MA_NOACTIVATE
        if (m.Msg == Shortcut.HotkeyMessage && bindings.Current.Uses((int)m.WParam))
        {
            Toggle(fromKeyboard: true);
            return;
        }
        base.WndProc(ref m);
    }

    private bool CameFrom(nint window) => window != 0 && window == previousWindow &&
        Environment.TickCount64 - activation < 1200 && Native.GetForegroundWindow() == Handle &&
        Native.GetWindowThreadProcessId(window, out int owner) != 0 && owner == previousOwner;

    private async void ToggleButton()
    {
        // 設定中は録音しない。押しても無反応に見えないよう、開いている設定画面を示す。
        if (settingsOpen) { settings?.Activate(); return; }
        if (locating || !ready || closing) return;
        nint old = previousWindow;
        if (!CameFrom(old) || Native.Class(old) is not ("Notepad" or "XLMAIN") ||
            (round != null && (round.ToHistory || round.Field?.Window != old || round.Moved)))
        {
            Toggle();
            return;
        }

        // フォーカスがExcel本体に戻った後も、セルが入力を受け取れるまでに数十msかかる。
        // 停止時は先にマイクを閉じ、同じ入力先の復帰を認識と並行して待つ。
        if (round is { } r)
        {
            var owner = previousOwner;
            Toggle();
            r.Restoring = RestoreEditorAsync(old, owner);
            return;
        }

        locating = true;
        bool restored = await RestoreEditorAsync(old, previousOwner);
        locating = false;
        if (closing || !Visible || round != null) return;
        Toggle(historyOnly: !restored);
    }

    private async Task<bool> RestoreEditorAsync(nint window, int owner)
    {
        // 直前にパネルへ移った場合限定。全ウィンドウの探索、最小化の解除、再試行はしない。
        Native.SetForegroundWindow(window);
        for (int i = 0; i < 16 && !closing; i++)
        {
            var current = Native.GetForegroundWindow();
            if (current != 0 && current != Handle && current != window) return false;
            if (InputFocus.Read(out _) is { } f && f.Window == window && f.Pid == owner) return true;
            await Task.Delay(20);
        }
        return false;
    }

    private void Toggle(bool historyOnly = false, bool fromKeyboard = false)
    {
        if (locating || !ready || closing || settingsOpen || menu is { Visible: true } || trayMenu.Visible ||
            historyWindow is { Confirming: true }) return;
        if (round is { } active)
        {
            if (active.Stop.IsCancellationRequested)
            {
                if (fromKeyboard && !active.Discard && !active.Cancel.IsCancellationRequested)
                {
                    // もう一度押せば開始予約だけを取り消す。前の認識処理には触れない。
                    if (active.NextRecording != null) active.NextRecording = null;
                    else if (InputFocus.Read(out _) is { } next)
                        active.NextRecording = TargetCheck.ReadAsync(next, shutdown.Token);
                    ShowRound(active);
                }
            }
            else
            {
                // カプセルのクリックでは、まだ入力していない部分を履歴に残す。
                if (!fromKeyboard && active.Field?.Field is Field.Chromium or Field.Sakura or Field.Terminal) active.ToHistory = true;
                active.RequestedStop = true;
                active.KeyboardStop = fromKeyboard;
                active.Stop.Cancel();
                ShowRound(active);
            }
            return;
        }
        // しまった状態からの再表示で前面が変わっても、開始した瞬間の入力先以外には書かない。
        StartRecording(historyOnly ? null : InputFocus.Read(out _), fromKeyboard);
    }

    private void StartRecording(Focus? focus, bool fromKeyboard, EditorTarget? queued = null)
    {
        // Hold の文は Keep で履歴に登録済み。コピーも再登録もせず新しい録音に切り替える。
        result = "";
        if (state.Copy) ShowIdle();
        if (demo && focus?.Field is Field.Chromium or Field.Sakura ||
            focus?.Field == Field.Terminal && (demo || !fromKeyboard)) focus = null;
        ShowPanel();
        bool live = !demo && DictationOutput.CanStream(focus?.Field, fromKeyboard, bindings.Current.InsertOnPause);
        // アプリ名は録音開始時の区切り設定にだけ使う。書き込み先は文書・欄・位置を別途確認する。
        var app = live && focus is { Field: Field.Chromium } field ? ChatProcess.Read(field.Pid) : null;
        round = new(focus, runtime, live, app);
        ShowRound(round);
        pulse.Start();
        _ = ListenAsync(round, queued);
    }

    /// <summary>録音と確定の表示。入力先が変わったことは色だけでなく文字で伝える。</summary>
    private void ShowRound(Round r)
    {
        if (r.Discard || r.Cancel.IsCancellationRequested) return;
        string words = Capsule.Tail(r.Output.Remaining(r.Speech.Preview));
        if (r.Stop.IsCancellationRequested)
        {
            Display(new(Phase.Finishing, r.NextRecording != null ? "確定後に録音を開始" : r.ToHistory || r.Moved ? "確定中（履歴に残します）" : "文字を確定中", words, Cancel: !r.Writing));
            return;
        }
        long now = Environment.TickCount64;
        int elapsed = (int)((now - r.Start) / 1000), left = Math.Max(0, 90 - elapsed);
        if (words.Length > 0 && r.Speech.Updates != null && r.Target?.Prompt is { IsOpenAI: true })
            r.PendingSince ??= now;
        else r.PendingSince = null;
        string waiting = now - r.PendingSince >= 1500
            ? (r.Output.Busy ? "入力を確認中" : "区切り待ち") : "";
        bool hurry = left <= 10;
        string label = r.Output.Last == Delivery.Unknown ? "入力欄をご確認ください" :
            r.Moved ? "入力先が変わりました" : r.ToHistory ? "履歴に残します" :
            now < r.ShowWrittenUntil ? "入力しました" :
            elapsed < 2 && !r.Output.HasWritten ? r.Target?.Prompt?.App switch
            {
                ChatApp.Chrome => "Chrome に入力します",
                ChatApp.Edge => "Edge に入力します",
                ChatApp.ChatGPT => "ChatGPT に入力します",
                ChatApp.OpenAI => "ChatGPT / Codex に入力",
                ChatApp.Codex => "Codex に入力します",
                ChatApp.Claude => "Claude に入力します",
                ChatApp.Copilot => "Copilot に入力します",
                _ when r.Target?.Terminal != null => "停止後に端末へ入力",
                _ => ""
            } : waiting;
        Display(new(Phase.Listening, label, words,
            hurry ? $"残り{left}" : $"{elapsed / 60}:{elapsed % 60:00}", Cancel: true, Hurry: hurry));
    }

    private void Watch()
    {
        if (round is not { } r || r.Discard || r.Cancel.IsCancellationRequested) return;
        // 自分が送った文字によるカーソル移動は、書き込み側で照合する。
        if (r.Writing) { ShowRound(r); return; }
        if (!r.ToHistory && !r.Moved && r.Field is { } field &&
            r.Restoring is not { IsCompleted: false } && !CameFrom(field.Window) && (r.Target is { } target
            ? !target.StillHere() || (target.Focus.Field == Field.Notepad &&
                EditorTarget.NotePosition(target.Focus.Edit) != (target.Offset, target.Length))
            : InputFocus.Read(out _) != field)) r.Moved = true;
        // 同一 HWND 内の入力欄・選択範囲・スクロールの変化も検出する。UI スレッド外で一度に一回だけ。
        if (!r.Moved && !r.ToHistory && !r.Output.Busy && !r.Stop.IsCancellationRequested &&
            r.Target is { Focus.Field: Field.Chromium or Field.Sakura or Field.Terminal } watched &&
            r.FieldCheck.IsCompleted && Environment.TickCount64 >= r.NextFieldCheck)
        {
            r.NextFieldCheck = Environment.TickCount64 + 300;
            r.FieldCheck = CheckFieldAsync(r, watched);
        }
        ShowRound(r);
    }

    private static async Task CheckFieldAsync(Round r, EditorTarget target)
    {
        var token = r.Cancel.Token;
        try
        {
            if (await TargetCheck.ReadAsync(target.Focus, token, target) != target) r.Moved = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private async Task AppendAsync(Round r, string confirmed)
    {
        if (r.ToHistory || r.Moved) return;
        var token = r.Cancel.Token;
        try
        {
            await r.Output.AppendAsync(confirmed, async (target, next) =>
            {
                // Busy の間は新しい定期照合を始めない。進行中の照合が終わってから直前確認に入る。
                await r.FieldCheck;
                return await TargetCheck.FinishAsync(target, next,
                    () => r.Moved || r.ToHistory || (!r.RequestedStop && r.Stop.IsCancellationRequested),
                    () => { r.Writing = true; ShowRound(r); }, token);
            });
            if (r.Output.Blocked) r.ToHistory = true;
            else if (r.Output.HasWritten)
            {
                r.PendingSince = null;
                r.ShowWrittenUntil = Environment.TickCount64 + 800;
            }
        }
        finally
        {
            r.Writing = false;
            if (r.Discard) r.Cancel.Cancel();
        }
        token.ThrowIfCancellationRequested();
        ShowRound(r);
    }

    private async Task ListenAsync(Round r, EditorTarget? queued)
    {
        var token = r.Cancel.Token;
        try
        {
            // マイクは明示操作後、入力先の確認に重ねて開く。確認できない間は一切挿入しない。
            // 入力先がない・確認できないときも録音は続け、文は履歴だけに残す。
            var reading = r.Field is { } field ? TargetCheck.ReadAsync(field, token, queued) : Task.FromResult<EditorTarget?>(null);
            // 取消済みでも RunAsync の finally で確定通知を必ず閉じる。
            var speech = Task.Run(() => r.Speech.RunAsync(demo ? AudioCheck.Demo : Microphone.Capture,
                r.Stop.Token, token));
            try
            {
                var found = await reading;
                r.Output = new(TargetCheck.Accept(found, queued));
                if (r.Target == null) r.ToHistory = true;
                // 通知から停止時の残りまで一つの読み手で直列化する。推論とマイクは応答待ちの間も動く。
                if (r.Speech.Updates is { } updates)
                {
                    await foreach (string confirmed in updates.ReadAllAsync(token))
                    {
                        // 録音キーで停止したときも、確定通知が来た時点で残りを入力する。
                        // 子プロセスの終了処理は並行して待ち、末尾は同じ出力位置で重複を除く。
                        if (r.ToHistory || r.Moved || r.Discard || r.Stop.IsCancellationRequested && !r.KeyboardStop) break;
                        await AppendAsync(r, confirmed);
                    }
                }
                result = await speech;
            }
            finally
            {
                if (!speech.IsCompleted) r.Cancel.Cancel();
                await ((Task)speech).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            }
            token.ThrowIfCancellationRequested();
            if (result.Length == 0)
            {
                Notice("声が聞き取れませんでした", "文字は入力していません。もう一度開始して話してください。");
                return;
            }
            // 自動停止では追加の書き込みをしない。すでに入力した文は再送・履歴登録しない。
            if (r.RequestedStop && !r.ToHistory && !r.Moved)
            {
                if (r.Restoring != null && !await r.Restoring) r.Moved = true;
                await AppendAsync(r, result);
            }
            if (closing) return;
            token.ThrowIfCancellationRequested();
            string rest = r.Output.Remaining(result);
            if (rest.Length > 0)
            {
                result = rest;
                Keep(r.Output.Last == Delivery.Unknown ? "入力欄をご確認ください" :
                    !r.RequestedStop ? "90秒で停止しました" :
                    r.Output.HasWritten ? "残りを履歴に残しました" : "履歴に残しました");
            }
            else if (r.Output.Last == Delivery.Unknown) Display(new(Phase.Done, "入力位置をご確認ください"), 4);
            else if (r.Field?.Field == Field.Terminal) Display(new(Phase.Done, "端末の入力をご確認ください"), 4);
            else if (r.Output.Last == Delivery.Editing) Display(new(Phase.Done, "入力しました　Enter で確定"), 6);
            else if (r.Target?.Prompt is { IsWebField: false }) Display(new(Phase.Done, "下書きに入力しました"), 4);
            else Display(new(Phase.Done, "入力しました"), 4);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            result = "";
            if (!closing) Display(new(Phase.Idle, r.Output.HasWritten ? "入力済みの文は残しました" : "取り消しました"), 2);
        }
        catch (Exception)
        {
            result = r.Output.Remaining(r.Speech.Confirmed);
            if (result.Length > 0) Keep(r.Output.Last == Delivery.Unknown ? "入力欄をご確認ください" : "確定分を履歴に残しました");
            else if (!closing && r.Output.HasWritten) Notice("認識が中断されました", "入力済みの文は残しました。末尾をご確認ください。");
            else if (!closing) Notice("認識できませんでした", "マイクの接続と、Windowsのマイクの許可を確認してください。");
        }
        finally
        {
            pulse.Stop();
            EditorTarget? next = null;
            if (r.NextRecording is { } pending && !closing && !r.Cancel.IsCancellationRequested)
            {
                try { next = await pending; }
                catch (OperationCanceledException) { }
                if (pending != r.NextRecording || r.Discard || r.Cancel.IsCancellationRequested) next = null;
            }
            r.Dispose();
            round = null;
            if (closing) Close();
            else if (next != null && Visible && !settingsOpen && menu is not { Visible: true } &&
                trayMenu.Visible == false && historyWindow is not { Confirming: true } && InputFocus.Read(out _) == next.Focus)
                StartRecording(next.Focus, true, next);
            else Render();
        }
    }

    /// <summary>入力していない確定文を履歴に加え、その場でもコピーできるようにする。</summary>
    private void Keep(string label)
    {
        if (closing) return;
        history.Add(result);
        Hold(label);
    }

    private void Abort()
    {
        if (round != null) round.NextRecording = null;
        if (round is not { } r || r.Discard || (r.Writing && !Listening)) return;
        // 入力中に取消が来ても、すでに渡し始めた一文の照合だけは終える。入力済みの文は消さない。
        r.Discard = true;
        if (!r.Writing) r.Cancel.Cancel();
        r.Stop.Cancel();
        Display(new(Phase.Finishing, "取り消しています"));
    }

    private void CopyResult()
    {
        if (result.Length == 0 || round != null) return;
        try
        {
            Clipboard.SetText(result);
            Display(new(Phase.Done, "コピーしました"), 3);
        }
        catch (Exception) { Hold("コピーできませんでした"); }
    }

    private void SessionChanged(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff or
            SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) OnInterruption();
    }

    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) OnInterruption();
    }

    private void OnInterruption()
    {
        if (closing || !IsHandleCreated) return;
        try
        {
            BeginInvoke(() =>
            {
                round?.Cancel.Cancel();
                round?.Stop.Cancel();
                result = "";
                // 録音中ならListenAsyncが取消の表示まで行う。
                if (round == null && ready) ShowIdle();
            });
        }
        catch (InvalidOperationException) { } // Windowsの終了通知と競合した場合
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Alt＋F4やタスクバーの「閉じる」ではトレイにしまう。Windowsの終了はそのまま受け入れる。
        if (!closing && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HidePanel();
            return;
        }
        closing = true;
        shutdown.Cancel();
        if (round is { } r)
        {
            e.Cancel = true;
            r.Cancel.Cancel();
            r.Stop.Cancel();
            return;
        }
        bindings.Release();
        SystemEvents.SessionSwitch -= SessionChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        pulse.Dispose();
        frame.Dispose();
        settle.Dispose();
        menu?.Dispose();
        tray.Visible = false; // 先に消さないと、終了後もアイコンがトレイに残る。
        tray.Dispose();
        trayMenu.Dispose();
        historyWindow?.Dispose();
        tips.Dispose();
        runtime.Dispose();
        shutdown.Dispose();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) icons.Dispose();
    }
}
