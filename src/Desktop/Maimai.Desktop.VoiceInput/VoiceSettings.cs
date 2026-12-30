using System.Text;
using System.Text.Json;

namespace Maimai.Desktop.VoiceInput;

internal enum ListeningMode { Continuous, Single, Eco }
internal enum ToggleKey { Shortcut, Kana, Copilot, RightAlt }

internal sealed record VoiceSettings
{
    public ListeningMode Mode { get; init; }
    public bool PreviewOnly { get; init; }
    public bool Commands { get; init; }
    public int Threads { get; init; } = 2;
    public int SilenceMs { get; init; } = 500;
    public string Hotkey { get; init; } = "V";
    // 以前の設定には種別がない。専用キーを選んでも元の Ctrl + Alt + 英字を残す。
    public ToggleKey KeyMode { get; init; }
    public string Dictionary { get; init; } = "";

    public VoiceSettings Validate()
    {
        if (!Enum.IsDefined(Mode) || !Enum.IsDefined(KeyMode) || Threads is < 1 or > 16 || SilenceMs is < 300 or > 1500
            || Hotkey is not [>= 'A' and <= 'Z'] || Dictionary is null)
            throw new InvalidDataException("設定値の範囲を確認してください。");
        _ = new TranscriptFormatter(this);
        return this;
    }

    public static VoiceSettings Load(string path)
    {
        if (!File.Exists(path)) return new() { KeyMode = ToggleKey.Kana };
        if (new FileInfo(path).Length > 100_000) throw new InvalidDataException();
        return (JsonSerializer.Deserialize<VoiceSettings>(File.ReadAllText(path)) ?? throw new InvalidDataException()).Validate();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(Validate()));
        File.Move(path + ".tmp", path, true);
    }
}

/// <summary>置換先を再度置換しない。辞書の内容は利用者PCに閉じ、子プロセスの引数にも載せない。</summary>
internal sealed class TranscriptFormatter
{
    private readonly List<Replacement> replacements;
    private readonly bool commands;

    public TranscriptFormatter(VoiceSettings settings)
    {
        commands = settings.Commands;
        replacements = ReplacementDictionary.Parse(settings.Dictionary);
        replacements.Sort((a,b) => b.From.Length.CompareTo(a.From.Length));
    }

    public string Format(string transcript)
    {
        // キー操作や改行は生成しない。コマンドは発話全体の一致だけを採用する。
        var text = string.Concat(transcript.Where(c => !char.IsControl(c) && c is not ('\u2028' or '\u2029'))).Trim();
        if (commands)
        {
            switch (text.TrimEnd('。', '、', '.', '！', '？'))
            {
                case "句点" or "くてん": return "。";
                case "読点" or "とうてん": return "、";
                case "かっこ" or "括弧": return "（）";
                case "入力取り消し" or "入力取消": return "";
            }
        }
        if (replacements.Count == 0) return text;
        var result = new StringBuilder();
        for (int i = 0; i < text.Length;)
        {
            var match = replacements.Find(pair => text.AsSpan(i).StartsWith(pair.From, StringComparison.Ordinal));
            if (match is null) result.Append(text[i++]);
            else { result.Append(match.To); i += match.From.Length; }
        }
        return result.ToString();
    }
}
