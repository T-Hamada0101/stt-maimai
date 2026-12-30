using System.Runtime.InteropServices;
using Maimai.Desktop.VoiceInput.Audio;
using Maimai.Desktop.VoiceInput.Recognition;

namespace Maimai.VoiceInputIme;

/// <summary>固定の日本語を合成して、マイクや出力スピーカーを使わず実際の音声認識を試す。</summary>
internal static class AudioCheck
{
    internal const string Phrase = "明日の会議";
    internal static byte[] Synthesize()
    {
        dynamic speaker = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!)!;
        dynamic memory = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpMemoryStream")!)!;
        try
        {
            speaker.Voice = speaker.GetVoices("Language=411").Item(0);
            memory.Format.Type = 18; // 16 kHz 16 bit 1 ch
            speaker.AudioOutputStream = memory;
            speaker.Speak(Phrase);
            return (byte[])memory.GetData();
        }
        finally
        {
            Marshal.ReleaseComObject(speaker);
            Marshal.ReleaseComObject(memory);
        }
    }

    internal static void Demo(Action<byte[]> submit, CancellationToken stop)
    {
        var data = Synthesize();
        submit(new byte[6400]);
        for (int offset = 0; offset < data.Length; offset += 640)
        {
            if (stop.IsCancellationRequested) return;
            submit(data[offset..Math.Min(data.Length, offset + 640)]);
            if (stop.WaitHandle.WaitOne(20)) return;
        }
        // 実際のキー操作で停止するまで、マイクと同じように無音を流す。
        while (!stop.WaitHandle.WaitOne(20)) submit(new byte[640]);
    }

    internal static async Task<int> RunAsync()
    {
        try
        {
            using var runtime = new SpeechRuntime(SpeechRuntime.NativeRoot);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            runtime.Verify(timeout.Token, Dictation.Settings.Threads);
            Console.WriteLine("Model verified");
            var sample = Synthesize();
            var speech = new Dictation(runtime);
            using var stop = new CancellationTokenSource();
            // 最後に追加の無音を与えず、通常の停止通知とパイプのEOFで最終発話を確定する。
            var text = await speech.RunAsync((send, token) =>
            {
                send(new byte[6400]);
                send(sample);
                stop.Cancel();
                token.ThrowIfCancellationRequested();
            }, stop.Token, timeout.Token);
            Console.WriteLine($"Synthetic Japanese final match={text.TrimEnd('。') == Phrase}, length={text.Length}");
            if (!text.Contains(Phrase, StringComparison.Ordinal)) return 3;
            await Task.Run(Microphone.VerifyFormat);
            Console.WriteLine("Microphone shared format 16 kHz initialized; no capture");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Check failed: {ex.GetType().Name} {ex.HResult:X8}");
            return 1;
        }
    }
}
