using System.Globalization;

namespace Maimai.Desktop.VoiceInput;

/// <summary>
/// 設定ファイルの「語=表記」を画面と認識処理で共用する。右側の = は表記の一部として残す。
/// 編集していないときは既存の改行や登録順もそのまま保存する。
/// </summary>
internal sealed record Replacement(string From, string To);

internal static class ReplacementDictionary
{
    internal const int MaxLength = 8192;
    internal const int WordLimit = 100;

    internal static List<Replacement> Parse(string source)
    {
        if (source.Length > MaxLength) throw new InvalidDataException("辞書の文字数が上限の8,192文字を超えています。");
        var entries = new List<Replacement>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in source.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('=', 2);
            if (parts.Length != 2) throw new InvalidDataException("辞書に表記がない行があります。");
            var entry = Create(parts[0], parts[1]);
            if (!seen.Add(entry.From)) throw new InvalidDataException("同じ言葉が登録済みです。一覧から選んで編集してください。");
            entries.Add(entry);
        }
        return entries;
    }

    internal static Replacement Create(string from, string to)
    {
        string word = from.Trim(), spelling = to.Trim();
        if (word.Length == 0 || spelling.Length == 0)
            throw new InvalidDataException("認識される言葉と変換後の表記を両方入力してください。");
        if (word.Contains('=')) throw new InvalidDataException("認識される言葉には半角の「=」を使えません。");
        if (word.Length > WordLimit || spelling.Length > WordLimit || word.Any(char.IsControl) || spelling.Any(char.IsControl))
            throw new InvalidDataException("言葉と表記はそれぞれ100文字以内で、改行やタブを含めずに入力してください。");
        return new(word, spelling);
    }

    internal static string Serialize(IEnumerable<Replacement> entries)
    {
        string result = string.Join("\n", entries.Select(e => Create(e.From, e.To)).Select(e => $"{e.From}={e.To}"));
        // 行を更新する前に、既存データとの重複と辞書全体の容量も検証する。
        Parse(result);
        return result;
    }

    /// <summary>
    /// 保留文の編集前後だけを比較する。語の追加・削除や広すぎる一文字の置換は提案しない。
    /// 確認画面に出す候補であり、修正しただけでは登録しない。
    /// </summary>
    internal static Replacement? Suggest(string before, string after)
    {
        int start = before.AsSpan().CommonPrefixLength(after.AsSpan());
        int endBefore = before.Length, endAfter = after.Length;
        while (endBefore > start && endAfter > start && before[endBefore - 1] == after[endAfter - 1])
        {
            endBefore--;
            endAfter--;
        }
        if (endBefore - start is < 2 or > 32 || endAfter - start is < 1 or > 32) return null;
        string word = before[start..endBefore].Trim(), spelling = after[start..endAfter].Trim();
        // 文や複数箇所をまとめて辞書に入れる事故を避け、短い語の候補に絞る。
        static bool Unsuitable(char c) => char.IsControl(c) || char.IsWhiteSpace(c) ||
            c is '=' or '。' or '、' or '！' or '？';
        if (word == spelling || spelling.Length == 0 || word.Any(Unsuitable) || spelling.Any(Unsuitable) ||
            new StringInfo(word).LengthInTextElements < 2) return null;
        // 共通の上位サロゲートや濁点だけを切り離さない。
        static bool WholeElements(string value, int first, int end)
        {
            var positions = StringInfo.ParseCombiningCharacters(value);
            return Array.BinarySearch(positions, first) >= 0 &&
                (end == value.Length || Array.BinarySearch(positions, end) >= 0);
        }
        return WholeElements(before, start, endBefore) && WholeElements(after, start, endAfter)
            ? new(word, spelling) : null;
    }
}
