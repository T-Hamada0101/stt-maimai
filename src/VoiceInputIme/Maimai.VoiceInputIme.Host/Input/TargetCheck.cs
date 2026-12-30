namespace Maimai.VoiceInputIme;

/// <summary>応答しない外部アプリがある場合は待ち続けずに保留する。読み取りのタイムアウト後に送信しない。</summary>
internal static class TargetCheck
{
    // 同じウィンドウ内で別の入力欄に移っても前の録音の文を流さない。
    internal static EditorTarget? Accept(EditorTarget? current, EditorTarget? queued) =>
        queued == null || queued == current ? current : null;

    private static readonly SemaphoreSlim Reading = new(1, 1);

    internal static async Task<EditorTarget?> ReadAsync(Focus expected, CancellationToken cancel, EditorTarget? previous = null)
    {
        // 直前の録音の監視が終わる直前でも、競合だけで新しい入力欄を失わない。
        if (!await Reading.WaitAsync(350, cancel)) return null;
        var job = Task.Run(() =>
        {
            try
            {
                if (cancel.IsCancellationRequested || Focus.Read(out _) != expected) return null;
                var target = previous == null ? EditorTarget.Read(expected, cancel) : previous.Recheck(cancel);
                return target?.Focus == expected && target.StillHere() ? target : null;
            }
            catch (Exception) { return null; } // ウィンドウの破棄・COM拒否・UIA未対応
            finally { Reading.Release(); }
        });
        try { return await job.WaitAsync(TimeSpan.FromMilliseconds(1800), cancel); }
        catch (TimeoutException) { return null; }
    }

    internal static async Task<WriteResult> FinishAsync(EditorTarget original, string text,
        Func<bool> moved, Action sending, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (!original.Allows(text) || moved()) return new(Delivery.Held);
        // 修飾キーを指から離すのを待つ。押されたままなら自動挿入しない。
        for (int i = 0; Native.Modified && i < 60; i++) await Task.Delay(20, cancel);
        if (Native.Modified || moved()) return new(Delivery.Held);
        // Chromium は ChatPrompt.Insert が書き込みスレッドで直前に全文・欄・IME を確認する。
        // 同じ外部文書の探索を続けて二度行わない。
        if (original.Focus.Field != Field.Chromium &&
            (await ReadAsync(original.Focus, cancel, original) != original || moved())) return new(Delivery.Held);
        cancel.ThrowIfCancellationRequested();

        try
        {
            // ここからは外部アプリが変更済みの可能性がある。タイムアウト後の再送や別経路への切替を禁止。
            sending();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(TimeSpan.FromSeconds(original.Focus.Field == Field.Chromium ? 6 : 3));
            var active = deadline.Token;
            var writing = Task.Run(() =>
            {
                try { return original.Deliver(text, active); }
                catch (Exception) { return new WriteResult(Delivery.Unknown); }
            }, active);
            var delivery = await writing.WaitAsync(active);
            if (delivery.Status != Delivery.Editing) return delivery;
            for (int i = 0; i < 6; i++)
            {
                await Task.Delay(55, cancel);
                if (Focus.Read(out _) is not { Field: Field.CellEditor } current ||
                    current.Window != original.Focus.Window || current.Pid != original.Focus.Pid) break;
                var result = await ReadAsync(current, cancel);
                if (original.MatchesWrittenText(result, text)) return new(Delivery.Editing, result);
                if (result == null) break;
            }
        }
        catch (Exception) { /* 途中まで反映された可能性を画面へ返す。 */ }
        return new(Delivery.Unknown);
    }
}
