using System.Text.Json;

namespace Maimai.VoiceInputIme;

/// <summary>従来の設定ファイルと互換にするため、単独キーは Extra、予備キーは ShortcutId として保存する。</summary>
internal sealed record KeySettings(int ShortcutId, ExtraKey Extra)
{
    // 項目のない旧設定も、録音キーで開始したときは区切りごとに入力する。
    public bool InsertOnPause { get; init; } = true;
    internal static readonly KeySettings Default = new(1, ExtraKey.RightControl);
    internal static readonly KeySettings Demo = new(1, ExtraKey.None);
    internal static readonly int F13Id = Array.FindIndex(Shortcut.Choices, item => item.Key == Keys.F13) + 1;
    internal static readonly int WinHId = Array.FindIndex(Shortcut.Choices, item => item.Key == Keys.H) + 1;

    internal static string SingleName(ExtraKey key) => key switch
    {
        ExtraKey.RightControl => "右Ctrl",
        ExtraKey.RightAlt => "右Alt",
        ExtraKey.FnAsF13 => "右Fn",
        ExtraKey.Copilot or ExtraKey.CopilotWinC => "Copilot",
        ExtraKey.CapsLock => "Caps",
        _ => "なし"
    };

    internal string BackupName => ShortcutId > 0 ? Shortcut.Choices[ShortcutId - 1].Name : "";
    internal string IdleLabel => Extra != ExtraKey.None ? SingleName(Extra)
        : ShortcutId > 0 ? BackupName : "押して話す";

    // 単独キーと Windows 予約キーを同じフックで扱い、二重に登録しない。
    internal HookKeys Hook => new(Extra switch
    {
        ExtraKey.RightControl => Keys.RControlKey,
        ExtraKey.RightAlt => Keys.RMenu,
        ExtraKey.Copilot => Keys.F23,
        ExtraKey.CopilotWinC => Keys.C,
        ExtraKey.CapsLock => Keys.CapsLock,
        _ => Keys.None
    }, ShortcutId == WinHId);

    internal string? Error => ShortcutId < 1 || ShortcutId > Shortcut.Choices.Length || !Enum.IsDefined(Extra)
        ? "使用できるキーを選択してください。"
        : ShortcutId == F13Id && Extra == ExtraKey.FnAsF13
            ? "右Fn は F13 を使います。別の予備キーを選んでください。"
            : null;

    // RegisterHotKey で扱うキー。右Fn と予備の F13 は役割が入れ替わっても再登録しない。
    internal bool Uses(int id) => id > 0 && id != WinHId &&
        (id == ShortcutId || (Extra == ExtraKey.FnAsF13 && id == F13Id));
}

internal sealed class KeySettingsStore(string directory)
{
    internal static KeySettingsStore ForUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Maimai", "Data", "voice-input-ime", "v1"));

    private readonly string file = Path.Combine(directory, "Maimai-Keys.json");

    internal KeySettings Load()
    {
        try
        {
            // 旧版は専用ディレクトリ内で3文字の接頭辞を使用。候補が複数なら自動選択しない。
            string? Legacy(string suffix)
            {
                var matches = Directory.GetFiles(directory, "???-" + suffix);
                return matches.Length switch
                {
                    0 => null,
                    1 => matches[0],
                    _ => throw new IOException("旧設定ファイルが複数あります。")
                };
            }

            if (!Directory.Exists(directory)) return KeySettings.Default;
            var current = File.Exists(file) ? file : Legacy("Keys.json");
            if (current != null)
            {
                var saved = JsonSerializer.Deserialize<KeySettings>(File.ReadAllText(current));
                return saved is { Error: null } ? saved : KeySettings.Demo;
            }
            // 0.2.3 の選択（追加なしを含む）を初回だけ引き継ぐ。旧版のファイルは残す。
            var previous = Legacy("ExtraKey.txt");
            if (previous == null) return KeySettings.Default;
            if (Enum.TryParse<ExtraKey>(File.ReadAllText(previous), out var extra) && Enum.IsDefined(extra))
                return new(1, extra);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        // 壊れた設定から単独押しでマイクが起動しないようにする。
        return KeySettings.Demo;
    }

    internal bool Save(KeySettings value)
    {
        if (value.Error != null) return false;
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(value));
            File.Move(file + ".tmp", file, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
