namespace Maimai.Desktop.VoiceInput.Recognition;

/// <summary>
/// Silero の区間に CLI の RegionCut と同じ前後余白を付ける。時刻は丸め誤差が積算しないよう
/// 入力先頭からのサンプル番号で持ち、表示用に切り詰めた音声は確定に使わない。
/// </summary>
internal sealed class SpeechSegments(int silenceMs, CpuDecoder decoder)
{
    internal const int Rate = 16000;
    internal const int PaddingMs = 300;
    private const int Pad = PaddingMs * (Rate / 1000);
    private readonly int silence = silenceMs * (Rate / 1000);
    // 確定の上限10秒と最大1.5秒の無音待ち、VADのフレーム境界を含めても上書きしない。
    private readonly float[] ring = new float[13 * Rate];
    private readonly Queue<(long Start, long End)> held = new();
    private long heard, previousEnd;

    public void Append(ReadOnlySpan<float> frame)
    {
        int offset = (int)(heard % ring.Length);
        int n = Math.Min(frame.Length, ring.Length - offset);
        frame[..n].CopyTo(ring.AsSpan(offset));
        frame[n..].CopyTo(ring);
        heard += frame.Length;
    }

    internal float[] Audio(long start, long end)
    {
        if (start < 0 || start < heard - ring.Length || end > heard || end <= start)
            throw new InvalidDataException("発話区間が録音の範囲外です。");
        int offset = (int)(start % ring.Length);
        var samples = new float[end - start];
        int n = Math.Min(samples.Length, ring.Length - offset);
        ring.AsSpan(offset, n).CopyTo(samples);
        ring.AsSpan(0, samples.Length - n).CopyTo(samples.AsSpan(n));
        return samples;
    }

    public void Region(long start, long end) => held.Enqueue((start, end));

    public void Advance(long? speaking, bool kept, long? ending, bool eof)
    {
        decoder.Check();
        while (held.TryPeek(out var region))
        {
            // 長さ上限で切れたときは次の声が短すぎて棄却される可能性がある。
            // 次区間が残るか、必要な無音が揃うまで余白の境界を決めない。
            long? next = held.Count > 1 ? held.ElementAt(1).Start : null;
            if (next == null && speaking - region.End < silence)
            {
                if (kept) next = speaking;
                else if (!eof) return;
            }
            if (!eof && next == null && heard - region.End < silence) return;
            long first = Math.Max(previousEnd, region.Start - Pad);
            long last = Math.Min(heard, region.End + Pad);
            if (next is { } following && following - region.End < silence)
                last = Math.Min(last, region.End + (following - region.End) / 2);
            held.Dequeue();
            decoder.Commit(this, first, last);
            previousEnd = last;
        }
        // VADの採用直後（約250ms）だけでは、最初の単語すら別の語に聞き違えやすい。
        // 入力先の確保はすぐ行い、表示には約1音節分を足した音声を使う。
        if (speaking is { } start && kept)
            decoder.Listen(this, Math.Max(previousEnd, start - Pad), heard, ending + Pad,
                heard - start >= 360 * (Rate / 1000));
    }
}
