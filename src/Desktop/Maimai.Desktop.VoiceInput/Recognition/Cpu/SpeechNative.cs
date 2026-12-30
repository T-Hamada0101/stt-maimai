using System.Runtime.InteropServices;

namespace Maimai.Desktop.VoiceInput.Recognition;

/// <summary>
/// 子プロセスだけが使う speech.cpp 0.18.1 の C API。固定の GGUF と同じ配布物の speech.h (API 4.6) に対応。
/// VADは音声受信スレッド、Haasは推論スレッドだけがそれぞれのモデルを操作する。
/// </summary>
internal sealed class SpeechNative : IDisposable
{
    private const string Library = "speech.dll";
    private nint model, vad, detection;

    public SpeechNative(string directory, VoiceSettings settings, bool shortSegments)
    {
        // PATHやトレイ本体のフォルダーから同名のDLLを拾わない。ggmlはspeech.dllの隣のbackendを使う。
        var library = NativeLibrary.Load(Path.Combine(SpeechRuntime.NativeRoot, Library), typeof(SpeechNative).Assembly,
            DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32);
        NativeLibrary.SetDllImportResolver(typeof(SpeechNative).Assembly, (name, _, _) => name == Library ? library : 0);
        try
        {
            vad = Load(Path.Combine(directory, SpeechRuntime.Vad), 1);
            Check(speech_request_new(vad, out var request));
            try
            {
                // 通常は前後300ms込みで10秒。順次入力用の指定があれば長い無休止の発話を早めに確定する。
                // 表示用の途中結果は使わず、境界と前後の余白は通常と同じ方法で決める。
                int segmentMs = shortSegments ? 6800 : 10000;
                Check(speech_request_set_int(request, Option.Silence, settings.SilenceMs));
                Check(speech_request_set_int(request, Option.Padding, 0));
                Check(speech_request_set_float(request, Option.MaxSpeech, (segmentMs - 2 * SpeechSegments.PaddingMs) / 1000d));
                Check(speech_detection_start(request, SpeechSegments.Rate, out detection));
            }
            finally { speech_request_free(request); }
        }
        catch { Dispose(); throw; }
    }

    // Sileroを先に起動し、Haasをロードしている間も発話開始位置を追う。
    public void LoadRecognizer(string directory, int threads) =>
        model = Load(Path.Combine(directory, SpeechRuntime.Model), threads);

    private static nint Load(string file, int threads)
    {
        Check(speech_load_params_new(out var options));
        try
        {
            Check(speech_load_params_set_device(options, "cpu"));
            Check(speech_load_params_set_threads(options, threads));
            Check(speech_load_params_set_warmup(options, 0));
            Check(speech_model_load(file, options, out var loaded));
            return loaded;
        }
        finally { speech_load_params_free(options); }
    }

    private static void Check(int status)
    {
        if (status != 0) throw new InvalidDataException($"音声処理に失敗しました ({status})。");
    }

    public string Transcribe(float[] audio, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        Check(speech_request_new(model, out var request));
        try
        {
            Check(speech_request_set_audio(request, audio, (nuint)audio.Length, SpeechSegments.Rate));
            // speech.cpp 0.18.1 の cancel はこの要求だけに作用する。登録を解除し、
            // 別スレッドのコールバックが終わってから request を解放する。
            using var registration = cancel.Register(() => speech_request_cancel(request));
            int status = speech_transcribe(request);
            if (status == 1 /* SPEECH_CANCELLED */) cancel.ThrowIfCancellationRequested();
            Check(status);
            var result = speech_request_result(request);
            if (result == 0 || speech_result_stop(result) != 0) throw new InvalidDataException("未完の認識結果です。");
            return Marshal.PtrToStringUTF8(speech_result_text(result)) ?? throw new InvalidDataException();
        }
        finally { speech_request_free(request); }
    }

    private nuint consumed;

    public void Detect(SpeechSegments segments, float[] frame, int length)
    {
        if (length == 0) Check(speech_detection_end(detection));
        else Check(speech_detection_push(detection, frame, (nuint)length));
        while (consumed < speech_detection_region_count(detection))
        {
            Check(speech_detection_region(detection, consumed++, out var first, out var last));
            segments.Region(Sample(first), Sample(last));
        }
        bool active = speech_detection_speaking(detection, out var start, out int kept) != 0;
        long? ending = speech_detection_ending(detection, out var end) != 0 ? Sample(end) : null;
        segments.Advance(active ? Sample(start) : null, kept != 0, ending, length == 0);
    }

    private static long Sample(double seconds) =>
        checked((long)Math.Round(seconds * SpeechSegments.Rate, MidpointRounding.AwayFromZero));

    public void Dispose()
    {
        speech_detection_free(detection);
        speech_model_free(vad);
        speech_model_free(model);
        detection = vad = model = 0;
    }

    private enum Option { Silence = 41, Padding = 42, MaxSpeech = 43 }

    [DllImport(Library)] private static extern int speech_load_params_new(out nint options);
    [DllImport(Library)] private static extern void speech_load_params_free(nint options);
    [DllImport(Library)] private static extern int speech_load_params_set_device(nint options, [MarshalAs(UnmanagedType.LPUTF8Str)] string device);
    [DllImport(Library)] private static extern int speech_load_params_set_threads(nint options, int threads);
    [DllImport(Library)] private static extern int speech_load_params_set_warmup(nint options, int warmup);
    [DllImport(Library)] private static extern int speech_model_load([MarshalAs(UnmanagedType.LPUTF8Str)] string path, nint options, out nint model);
    [DllImport(Library)] private static extern void speech_model_free(nint model);
    [DllImport(Library)] private static extern int speech_request_new(nint model, out nint request);
    [DllImport(Library)] private static extern void speech_request_free(nint request);
    [DllImport(Library)] private static extern int speech_request_set_int(nint request, Option option, long value);
    [DllImport(Library)] private static extern int speech_request_set_float(nint request, Option option, double value);
    [DllImport(Library)] private static extern int speech_request_set_audio(nint request, float[] data, nuint count, int rate);
    [DllImport(Library)] private static extern int speech_transcribe(nint request);
    [DllImport(Library)] private static extern void speech_request_cancel(nint request);
    [DllImport(Library)] private static extern nint speech_request_result(nint request);
    [DllImport(Library)] private static extern int speech_result_stop(nint result);
    [DllImport(Library)] private static extern nint speech_result_text(nint result);
    [DllImport(Library)] private static extern int speech_detection_start(nint request, int rate, out nint detection);
    [DllImport(Library)] private static extern int speech_detection_push(nint detection, float[] data, nuint count);
    [DllImport(Library)] private static extern int speech_detection_end(nint detection);
    [DllImport(Library)] private static extern void speech_detection_free(nint detection);
    [DllImport(Library)] private static extern nuint speech_detection_region_count(nint detection);
    [DllImport(Library)] private static extern int speech_detection_region(nint detection, nuint index, out double start, out double end);
    [DllImport(Library)] private static extern int speech_detection_speaking(nint detection, out double start, out int kept);
    [DllImport(Library)] private static extern int speech_detection_ending(nint detection, out double end);
}
