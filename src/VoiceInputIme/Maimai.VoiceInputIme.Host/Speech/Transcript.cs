using Maimai.Desktop.VoiceInput;
using Maimai.Desktop.VoiceInput.Recognition;

namespace Maimai.VoiceInputIme;

/// <summary>子の発話順に結合する。表示中の仮説が確定文へ混ざることを防ぐ。</summary>
internal sealed class Transcript
{
    private sealed class Part
    {
        internal string Preview = "";
        internal string? Final;
    }

    private readonly OrderedDictionary<string, Part> turns = [];
    private readonly TranscriptFormatter formatter = new(new VoiceSettings());
    // 先頭から連続して確定した範囲だけが入力可能。先に届いた後続の文はここには含めない。
    internal string Confirmed { get; private set; } = "";

    // SpeechPipeの読み取り側だけから呼ぶ。確定通知が別の発話の後に届いても開始順を守る。
    internal string Accept(RecognitionEvent item)
    {
        if (!turns.TryGetValue(item.Id, out var part))
        {
            if (item.Kind != EventKind.Started || turns.Count >= 512) throw new InvalidDataException();
            turns.Add(item.Id, part = new());
        }
        if (part.Final == null)
        {
            if (item.Kind == EventKind.Preview) part.Preview = formatter.Format(item.Text);
            if (item.Kind == EventKind.Completed)
            {
                part.Final = formatter.Format(item.Text);
                Confirmed = string.Concat(turns.Values.TakeWhile(x => x.Final != null).Select(x => x.Final));
            }
        }
        return string.Concat(turns.Values.Select(x => x.Final ?? x.Preview));
    }

    internal string Close()
    {
        if (turns.Values.Any(x => x.Final == null))
            throw new InvalidDataException("末尾の発話を確認できませんでした。");
        return Confirmed;
    }
}
