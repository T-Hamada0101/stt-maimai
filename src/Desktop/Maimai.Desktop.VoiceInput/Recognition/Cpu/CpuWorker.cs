using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace Maimai.Desktop.VoiceInput.Recognition;

/// <summary>CPU用の子プロセス。既存のパイプ境界を維持し、マイクOFF時はモデルごと終了する。</summary>
internal static class CpuWorker
{
    public const string Command = "--cpu-asr";
    internal const string ShortSegments = "--short-segments";

    public static int Run(string[] args)
    {
        try
        {
            bool shorten = args is [Command, _, _, ShortSegments];
            if (shorten) args = args[..3];
            if (args is not [Command, var threads, var silence] ||
                !Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
            var settings = new VoiceSettings { Threads = int.Parse(threads), SilenceMs = int.Parse(silence) }.Validate();
            Environment.SetEnvironmentVariable("GGML_BACKEND_PATH", null);
            string root = Environment.CurrentDirectory;
            InferenceCores.PreferPhysicalCores(settings.Threads);
            using var files = SpeechRuntime.LockWorkerBinaries(root);
            using var engine = new SpeechNative(root, settings, shorten);
            using var input = Console.OpenStandardInput();
            // 親の資産照合中に子とVADを準備する。照合成功後に届く最初のPCMまでHaasは開かない。
            byte[] bytes = new byte[1024];
            int firstRead = input.Read(bytes);
            if (firstRead == 0) return 0;
            using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            using var decoder = new CpuDecoder(engine.Transcribe, item => output.WriteLine(Serialize(item)),
                () => engine.LoadRecognizer(root, settings.Threads));
            var segments = new SpeechSegments(settings.SilenceMs, decoder);
            // パイプは1サンプルの途中で分割される場合もある。次のブロックを待たず読めた分をVADへ渡す。
            float[] frame = new float[bytes.Length / 2];
            int carry = 0;
            for (int read = firstRead; read > 0; read = input.Read(bytes, carry, bytes.Length - carry))
            {
                int count = (carry + read) / 2;
                carry = (carry + read) % 2;
                for (int i = 0; i < count; i++)
                    frame[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i * 2)) / 32768f;
                if (carry != 0) bytes[0] = bytes[count * 2];
                if (count == 0) continue;
                segments.Append(frame.AsSpan(0, count));
                engine.Detect(segments, frame, count);
            }
            if (carry != 0) throw new InvalidDataException();
            engine.Detect(segments, frame, 0);
            return 0;
        }
        catch (Exception error)
        {
            // ユーザーのパスや認識結果を親へ返さない。親は終了コードから処理を中断する。
            Console.Error.WriteLine(error.GetType().Name);
            return 1;
        }
    }

    internal static string Serialize(RecognitionEvent item) => item.Kind switch
    {
        EventKind.Started => JsonSerializer.Serialize(new
            { type = "input_audio_buffer.speech_started", item_id = item.Id, audio_start_ms = item.AudioMs }),
        EventKind.Stopped => JsonSerializer.Serialize(new
            { type = "input_audio_buffer.speech_stopped", item_id = item.Id, audio_end_ms = item.AudioMs }),
        EventKind.Preview => JsonSerializer.Serialize(new { type = "Maimai.preview", item_id = item.Id, text = item.Text }),
        EventKind.Completed => JsonSerializer.Serialize(new
            { type = "conversation.item.input_audio_transcription.completed", item_id = item.Id, transcript = item.Text, stop = "complete" }),
        _ => throw new InvalidDataException()
    };
}
