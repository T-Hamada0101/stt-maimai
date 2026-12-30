using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;
using System.Text.Json;

namespace Maimai.Desktop.VoiceInput.Recognition;

/// <summary>
/// 大きな固定資産だけは4 MiBごとのSHA-256を並列計算し、順に連結したバイト列のSHA-256を照合する。
/// 配布元の全体ハッシュに対応する値を同梱する。ファイル時刻や前回の照合結果は信用しない。
/// </summary>
internal sealed class SpeechAssetHash
{
    private const int BlockBytes = 4 * 1024 * 1024;
    private readonly FileStream stream;
    private readonly string expected;
    private readonly byte[] digests;
    private readonly long size;
    private readonly bool partitioned;
    private MemoryMappedFile? mapping;

    public SpeechAssetHash(FileStream stream, string sha256, JsonElement pins)
    {
        this.stream = stream;
        expected = sha256;
        size = stream.Length;
        partitioned = pins.TryGetProperty(sha256, out var pin);
        if (partitioned)
        {
            if (size != pin.GetProperty("bytes").GetInt64() || size <= 0)
                throw new InvalidDataException("音声資産のサイズが一致しません。");
            expected = pin.GetProperty("digest").GetString()!;
        }
        long parts = partitioned ? (size - 1) / BlockBytes + 1 : 1;
        digests = new byte[parts * SHA256.HashSizeInBytes];
    }

    private void Read(int index)
    {
        if (mapping == null)
        {
            stream.Position = 0;
            SHA256.HashData(stream, digests);
            return;
        }
        // 同じストリームのPositionを共有せず、処理中の区間だけをメモリに割り当てる。
        long offset = (long)index * BlockBytes;
        using var view = mapping.CreateViewStream(offset, Math.Min(size - offset, BlockBytes), MemoryMappedFileAccess.Read);
        SHA256.HashData(view, digests.AsSpan(index * SHA256.HashSizeInBytes));
    }

    public static void Verify(List<SpeechAssetHash> files, int threads, CancellationToken token)
    {
        // ファイルごとに並列化すると巨大なGGUFだけが最後に残る。全ファイルで同じ枠を使う。
        var work = new List<(SpeechAssetHash File, int Index)>();
        try
        {
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                if (file.partitioned)
                    file.mapping = MemoryMappedFile.CreateFromFile(file.stream, null, 0, MemoryMappedFileAccess.Read,
                        HandleInheritability.None, leaveOpen: true);
                for (int i = 0; i < file.digests.Length / SHA256.HashSizeInBytes; i++) work.Add((file, i));
            }
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(threads, 1, 6), CancellationToken = token };
            Parallel.ForEach(work, options, part => part.File.Read(part.Index));
            foreach (var file in files)
            {
                var digest = file.partitioned ? SHA256.HashData(file.digests) : file.digests;
                if (!Convert.ToHexString(digest).Equals(file.expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("音声資産の内容が一致しません。");
            }
        }
        finally
        {
            // 差し替え防止の読取ハンドルは親に残し、照合用のマッピングは待機中に保持しない。
            foreach (var file in files) file.mapping?.Dispose();
        }
    }
}
