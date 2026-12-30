namespace Maimai.Desktop.VoiceInput.Recognition;

/// <summary>
/// 表示専用。語頭の初出は待たせず、それ以降は隣り合う2回の読みで一致したところまで更新する。
/// 前に表示した仮名を漢字へ訂正できるよう、表示済みの文との前方一致は要求しない。
/// </summary>
internal sealed class LivePreview
{
    private string previous = "", visible = "";

    public string? Update(string snapshot, bool clipped)
    {
        string text = snapshot.Trim().TrimEnd('。', '、', '.', ',');
        if (text.Length == 0) return null;
        string agreed;
        if (previous.Length == 0) agreed = clipped ? "…" + text : text;
        else if (!clipped) agreed = text[..previous.AsSpan().CommonPrefixLength(text)];
        else
        {
            // 音節の途中から読み直すと先頭を誤認することがある。2回共通する部分だけを
            // 表示済みの文へつなぎ、直前の仮説にしかなかった語を残さない。
            var overlap = Match(previous, text);
            var stable = text.Substring(overlap.Right, overlap.Length);
            var anchor = Match(visible, stable);
            agreed = overlap.Length < 4 ? "" : anchor.Length < 3 ? "…" + stable :
                visible[..anchor.Left] + stable[anchor.Right..];
        }
        previous = text;
        if (agreed.Length > 0 && char.IsHighSurrogate(agreed[^1])) agreed = agreed[..^1];
        if (visible.StartsWith(agreed, StringComparison.Ordinal)) return null;
        return visible = agreed;
    }

    // 表示は末尾23文字。長い発話でも照合範囲を直近の文字に限る。
    private static (int Left, int Right, int Length) Match(string before, string text)
    {
        int best = 0, left = 0, right = 0;
        for (int i = Math.Max(0, before.Length - 40); i < before.Length; i++)
        for (int j = 0; j < Math.Min(12, text.Length); j++)
        {
            if (char.IsLowSurrogate(text[j])) continue;
            int length = before.AsSpan(i).CommonPrefixLength(text.AsSpan(j));
            if (length <= best) continue;
            (best, left, right) = (length, i, j);
        }
        return (left, right, best);
    }
}
