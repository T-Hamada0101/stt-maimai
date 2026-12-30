using System.Diagnostics;
using System.Threading.Channels;

namespace Maimai.Desktop.VoiceInput.Recognition;

/// <summary>1回の起動だけを所有する。標準出力と標準エラーを並行して読み、録音側のスレッドを待たせない。</summary>
internal static class SpeechPipe
{
    public static async Task RunAsync(ProcessStartInfo info, ChannelReader<byte[]> audio,
        Action<RecognitionEvent> notify, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(info) ?? throw new IOException();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var stop = lifetime.Token.Register(() => SpeechRuntime.Stop(process));
        var output = ReadEventsAsync(process.StandardOutput, notify);
        var errors = DiscardAsync(process.StandardError);
        var input = WriteAudioAsync(process.StandardInput.BaseStream, audio, lifetime.Token);
        try
        {
            // 予期しないEOF・パース失敗・パイプ切断も片側だけ残したままにしない。
            var first = await Task.WhenAny(input, output);
            await first;
            token.ThrowIfCancellationRequested();
            if (first != input && !audio.Completion.IsCompleted)
                throw new IOException("音声認識が停止しました。");
            await Task.WhenAll(input, output, process.WaitForExitAsync()).WaitAsync(TimeSpan.FromSeconds(15), token);
            if (process.ExitCode != 0) throw new IOException("推論デバイスとモデルを確認してください。");
        }
        finally
        {
            lifetime.Cancel();
            await process.WaitForExitAsync();
            // 終了に伴うBroken pipeは元の例外を上書きしない。
            await Task.WhenAll(input, output, errors).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private static async Task WriteAudioAsync(Stream stream, ChannelReader<byte[]> audio, CancellationToken token)
    {
        try
        {
            await foreach (var block in audio.ReadAllAsync(token))
            {
                token.ThrowIfCancellationRequested();
                await stream.WriteAsync(block, token);
            }
            // 一時停止もEOFで最後の発話を確定する。キャンセル時は親も結果を受け付けない。
        }
        finally { stream.Close(); }
    }

    private static async Task ReadEventsAsync(StreamReader reader, Action<RecognitionEvent> notify)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.Length > 32768) throw new InvalidDataException();
            if (RecognitionEvent.Parse(line) is { } item) notify(item);
        }
    }

    private static async Task DiscardAsync(StreamReader reader)
    {
        // 標準エラーにはパスなどが混じるため、永続ログにも画面にも転送しない。
        while (await reader.ReadLineAsync() != null) { }
    }
}
