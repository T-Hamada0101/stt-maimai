using System.Threading.Channels;
using Maimai.Desktop.VoiceInput;
using Maimai.Desktop.VoiceInput.Audio;
using Maimai.Desktop.VoiceInput.Recognition;

namespace Maimai.VoiceInputIme;

/// <summary>停止は録音を閉じるだけ。取消は受信中の認識結果と子プロセスも無効にする。</summary>
internal sealed class Dictation(SpeechRuntime runtime, bool live = false, ChatApp? app = null)
{
    internal delegate void AudioSource(Action<byte[]> submit, CancellationToken stop);
    internal static readonly VoiceSettings Settings = new VoiceSettings { Threads = InferenceCores.DictationThreads() }.Validate();
    internal static readonly VoiceSettings LiveSettings = (Settings with { SilenceMs = 300 }).Validate();
    // 通知は先頭からの確定全文。欄の応答待ちに複数の文が確定しても、最新の一件で全て拾える。
    private readonly Channel<string>? updates = live ? Channel.CreateBounded<string>(new BoundedChannelOptions(1)
    {
        SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.DropOldest
    }) : null;
    internal ChannelReader<string>? Updates => updates?.Reader;
    private volatile string display = "";
    private volatile string confirmed = "";
    private int level;
    internal string Preview => display;
    internal string Confirmed => confirmed;
    internal int Level => Volatile.Read(ref level);

    internal System.Diagnostics.ProcessStartInfo WorkerStartInfo()
    {
        var info = runtime.StartInfo(updates == null ? Settings : LiveSettings);
        if (updates != null && app is ChatApp.ChatGPT or ChatApp.OpenAI)
            info.ArgumentList.Add(CpuWorker.ShortSegments);
        return info;
    }

    // 録音スレッドをUIAや推論でブロックしない。失敗時に溜まったデータだけを遅れて入力しない。
    internal async Task<string> RunAsync(AudioSource source, CancellationToken stop, CancellationToken cancel)
    {
        try { return await RecognizeAsync(source, stop, cancel).ConfigureAwait(false); }
        finally { updates?.Writer.TryComplete(); }
    }

    private async Task<string> RecognizeAsync(AudioSource source, CancellationToken stop, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var settings = updates == null ? Settings : LiveSettings;
        runtime.Verify(cancel, settings.Threads);
        var info = WorkerStartInfo();
        var transcript = new Transcript();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        using var mic = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, stop);
        var frames = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(512)
        {
            SingleReader = true, SingleWriter = true
        });

        var capture = Task.Factory.StartNew(() =>
        {
            try
            {
                source(data =>
                {
                    if (!frames.Writer.TryWrite(data)) throw new IOException("認識の処理が遅れています。");
                    Volatile.Write(ref level, WakeBuffer.Level(data));
                }, mic.Token);
            }
            catch (OperationCanceledException) when (mic.IsCancellationRequested) { }
            catch
            {
                lifetime.Cancel();
                throw;
            }
            finally { frames.Writer.TryComplete(); }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        var worker = SpeechPipe.RunAsync(info, frames.Reader, item =>
        {
            cancel.ThrowIfCancellationRequested();
            display = transcript.Accept(item);
            if (transcript.Confirmed.Length > confirmed.Length)
            {
                confirmed = transcript.Confirmed;
                updates?.Writer.TryWrite(confirmed);
            }
        }, lifetime.Token);
        try
        {
            var first = await Task.WhenAny(worker, capture).ConfigureAwait(false);
            if (first == worker && !capture.IsCompleted) mic.Cancel();
            await Task.WhenAll(capture, worker).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            return transcript.Close();
        }
        finally
        {
            lifetime.Cancel();
            await Task.WhenAll(worker, capture).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
