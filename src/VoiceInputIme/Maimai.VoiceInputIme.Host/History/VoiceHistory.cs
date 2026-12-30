namespace Maimai.VoiceInputIme;

/// <summary>
/// 直接入力できなかった確定文。メモリ上だけに置き、ファイルやログには書かない。
/// 入力済みの文まで混ぜると、全文を貼り付けたときに二重になるため含めない。
/// </summary>
internal sealed class VoiceHistory
{
    internal string Text { get; private set; } = "";
    internal event Action? Changed;

    internal void Add(string words)
    {
        if (words.Length == 0) return;
        Text = Text.Length == 0 ? words : Text + Environment.NewLine + words;
        Changed?.Invoke();
    }

    internal void Clear()
    {
        Text = "";
        Changed?.Invoke();
    }

    /// <summary>範囲を選んでいればその部分、選んでいなければ全文をコピーの対象にする。</summary>
    internal string ToCopy(string selection) => selection.Length == 0 ? Text : selection;
}
