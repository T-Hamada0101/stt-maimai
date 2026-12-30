using System.Text.Json;

namespace Maimai.Desktop.VoiceInput.Recognition;

internal enum EventKind { Started, Stopped, Delta, Preview, Completed }

internal sealed record RecognitionEvent(EventKind Kind, string Id, string Text = "", long AudioMs = 0)
{
    /// <summary>発話IDと終端を区別する。タイムスタンプはプロセスへ渡した先頭サンプルからの相対値。</summary>
    public static RecognitionEvent? Parse(string line)
    {
        using var json = JsonDocument.Parse(line);
        var item = json.RootElement;
        string Read(string key) => item.GetProperty(key).GetString() ?? throw new InvalidDataException();
        long Timestamp(string key) => item.GetProperty(key).GetInt64() is >= 0 and var ms ? ms : throw new InvalidDataException();
        string type = Read("type");
        if (type == "input_audio_buffer.committed") return null;
        string id = Read("item_id");
        if (id.Length is 0 or > 100) throw new InvalidDataException();

        return type switch
        {
            "input_audio_buffer.speech_started" => new(EventKind.Started, id, AudioMs: Timestamp("audio_start_ms")),
            "input_audio_buffer.speech_stopped" => new(EventKind.Stopped, id, AudioMs: Timestamp("audio_end_ms")),
            "conversation.item.input_audio_transcription.delta" => new(EventKind.Delta, id, Read("delta")),
            "Maimai.preview" => new(EventKind.Preview, id, Read("text")),
            "conversation.item.input_audio_transcription.completed" when Read("stop") == "complete" =>
                new(EventKind.Completed, id, Read("transcript")),
            _ => throw new InvalidDataException("認識を完了できませんでした。")
        };
    }
}
