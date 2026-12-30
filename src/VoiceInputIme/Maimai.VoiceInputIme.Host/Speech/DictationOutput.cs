namespace Maimai.VoiceInputIme;

/// <summary>一回の録音に対して、挿入を確認できた先頭部分と、その直後のカーソル位置を対で管理する。</summary>
internal sealed class DictationOutput(EditorTarget? target)
{
    private string written = "";
    internal EditorTarget? Target { get; private set; } = target;
    internal bool HasWritten => written.Length > 0;
    internal bool Busy { get; private set; }
    internal Delivery? Last { get; private set; }
    internal bool Blocked => Target == null || Last is Delivery.Held or Delivery.Unknown;

    // Excel は空セルから編集欄へ遷移するので従来どおり停止後に一括で書く。
    internal static bool CanStream(Field? field, bool fromKeyboard, bool enabled) =>
        enabled && fromKeyboard && field is Field.Chromium or Field.Sakura or Field.Notepad;

    internal string Remaining(string text) => text.StartsWith(written, StringComparison.Ordinal)
        ? text[written.Length..] : throw new InvalidDataException("確定した文が変わりました。");

    // 通知と停止時の最終結果を同じ経路に通す。位置不明や反映不明の後は自動入力を再開しない。
    internal async Task AppendAsync(string confirmed, Func<EditorTarget, string, Task<WriteResult>> write)
    {
        if (Blocked || Target == null || Busy) return;
        string next = Remaining(confirmed);
        if (next.Length == 0) return;
        if (confirmed.Length > EditorTarget.MaxInput || !Target.Allows(next))
        {
            Last = Delivery.Held;
            return;
        }
        Busy = true;
        try
        {
            // 文字ごと・短い単位で反映を確認する欄では、長文でも応答待ちの上限は延ばさず、
            // 照合できた分を記録し、途中で入力先が変わったら残りだけを保留する。
            int size = Target.Prompt is { VerifyEachCharacter: true } or { IsOpenAI: true } ? ChatPrompt.BatchSize : next.Length;
            while (Target != null && written.Length < confirmed.Length)
            {
                int end = Math.Min(written.Length + size, confirmed.Length);
                var result = await write(Target, confirmed[written.Length..end]);
                Last = result.Status;
                if (Last is not (Delivery.Inserted or Delivery.Editing))
                {
                    // 外側の64文字が途中で止まっても、すでに照合した分までコピー対象に戻さない。
                    if (Last == Delivery.Unknown && Target.Prompt != null &&
                        result.VerifiedPrefix > 0 && result.VerifiedPrefix <= end - written.Length)
                        written = confirmed[..(written.Length + result.VerifiedPrefix)];
                    break;
                }
                written = confirmed[..end];
                Target = result.Next;
            }
        }
        finally { Busy = false; }
    }
}
