using System.Runtime.InteropServices;

namespace Maimai.Desktop.VoiceInput.Audio;

/// <summary>
/// 省メモリ待受だけに使う音量判定。起動後の発話確定は常にSileroに任せる。
/// 復帰のきっかけになった音の先頭を落とさないよう、直前約0.8秒を含めて渡す。
/// </summary>
internal sealed class WakeBuffer
{
    private readonly Queue<byte[]> blocks = new();
    private int bytes;
    private int loudBytes;
    public const int BytesPerMs = 32;
    private const int WakeLevel = 160;
    private long lastSound;

    /// <summary>
    /// Sileroの開始通知は音声より遅れる。待受に移る直前に声が入ったら、
    /// 静かになってから確定用の無音（最大1.5秒）と余裕を確保して再判定する。
    /// </summary>
    public bool CanStandBy(long tick, long lastSpeech, int level)
    {
        if (level >= WakeLevel) lastSound = tick;
        return tick - lastSpeech >= 90_000 && tick - lastSound >= 2_000;
    }

    public bool Push(byte[] block)
    {
        blocks.Enqueue(block);
        bytes += block.Length;
        while (bytes - blocks.Peek().Length >= 800 * BytesPerMs) bytes -= blocks.Dequeue().Length;
        loudBytes = Level(block) >= WakeLevel ? loudBytes + block.Length : 0;
        return loudBytes >= 30 * BytesPerMs;
    }

    public byte[] Drain()
    {
        var buffer = new byte[bytes];
        int offset = 0;
        while (blocks.TryDequeue(out var block))
        {
            block.CopyTo(buffer, offset);
            offset += block.Length;
        }
        loudBytes = bytes = 0;
        return buffer;
    }

    public static int Level(byte[] block)
    {
        var samples = MemoryMarshal.Cast<byte, short>(block);
        long sum = 0;
        foreach (int s in samples) sum += s * s;
        return samples.Length == 0 ? 0 : (int)Math.Sqrt((double)sum / samples.Length);
    }
}
