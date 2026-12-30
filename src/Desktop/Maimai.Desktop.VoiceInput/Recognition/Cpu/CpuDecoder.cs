using System.Threading.Channels;

namespace Maimai.Desktop.VoiceInput.Recognition;

/// <summary>
/// Haas は1モデル・1推論ずつ使う。VAD側は推論を待たず、表示用の古い読みはキューに積まない。
/// 終端候補の推論は無音待ちに重ね、実際に確定した区間と両端が一致した場合だけ採用する。
/// </summary>
internal sealed class CpuDecoder : IDisposable
{
    private const int PreviewInterval = SpeechSegments.Rate / 5;
    private const int PreviewWindow = SpeechSegments.Rate * 28 / 10;
    private readonly object gate = new();
    private readonly Channel<Reading> jobs = Channel.CreateBounded<Reading>(
        new BoundedChannelOptions(8) { SingleReader = true, SingleWriter = true });
    private readonly Func<float[], CancellationToken, string> transcribe;
    private readonly Action<RecognitionEvent> send;
    private readonly Task worker;
    private int outstanding, sequence;
    private volatile bool ready;
    private Turn? current;
    private (Reading Job, CancellationTokenSource Stop)? active;

    private sealed class Turn(string id, long start)
    {
        public string Id => id;
        public long Start => start;
        public long? PreviewEnd;
        public LivePreview Preview { get; } = new();
        public Reading? Candidate;
    }

    private sealed class Reading(Turn turn, long end, float[] audio, bool preview, bool clipped)
    {
        public Turn Turn => turn;
        public long End => end;
        public float[] Audio => audio;
        public bool Preview => preview;
        public bool Clipped => clipped;
        public bool Committed;
        public string? Result;
    }

    public CpuDecoder(Func<float[], CancellationToken, string> transcribe, Action<RecognitionEvent> send, Action? prepare = null)
    {
        this.transcribe = transcribe;
        this.send = send;
        ready = prepare == null;
        worker = Task.Run(() => DecodeAsync(prepare));
    }

    public void Check()
    {
        if (worker.IsFaulted) worker.GetAwaiter().GetResult();
    }

    private static long Milliseconds(long sample) => (sample + 8) / 16;

    private Turn Start(long start)
    {
        if (current == null)
        {
            current = new((++sequence).ToString(), start);
            send(new(EventKind.Started, current.Id, AudioMs: Milliseconds(start)));
        }
        if (current.Start != start) throw new InvalidDataException("発話の開始位置が変わりました。");
        return current;
    }

    public void Listen(SpeechSegments samples, long start, long heard, long? paddedEnd, bool enoughSpeech)
    {
        lock (gate)
        {
            var turn = Start(start);
            if (turn.Candidate is { } previous && previous.End != paddedEnd)
            {
                turn.Candidate = null;
                CancelStale();
            }
            if (paddedEnd is { } end)
            {
                // 末尾300msが実音声として揃うまで待つ。ゼロ埋めで句読点等が変わるのを防ぐ。
                if (heard >= end && turn.Candidate == null)
                {
                    turn.Candidate = Schedule(samples, turn, end, false);
                    CancelStale();
                }
                if (turn.PreviewEnd != null || heard >= end) return;
            }
            // 起動時に溜まった語頭だけを遅れて表示せず、モデル読込後の最新区間から表示する。
            if (!ready || !enoughSpeech || outstanding != 0 || heard - turn.PreviewEnd < PreviewInterval) return;
            turn.PreviewEnd = heard;
            Schedule(samples, turn, heard, true);
        }
    }

    public void Commit(SpeechSegments samples, long start, long end)
    {
        lock (gate)
        {
            var turn = Start(start);
            send(new(EventKind.Stopped, turn.Id, AudioMs: Milliseconds(end)));
            if (turn.Candidate?.End != end) turn.Candidate = Schedule(samples, turn, end, false);
            var final = turn.Candidate;
            final.Committed = true;
            if (final.Result != null) send(new(EventKind.Completed, turn.Id, final.Result));
            current = null;
            CancelStale();
        }
    }

    private Reading Schedule(SpeechSegments samples, Turn turn, long end, bool preview)
    {
        long first = preview ? Math.Max(turn.Start, end - PreviewWindow) : turn.Start;
        var job = new Reading(turn, end, samples.Audio(first, end), preview, first > turn.Start);
        if (!jobs.Writer.TryWrite(job)) throw new IOException("音声認識が遅れています。");
        outstanding++;
        return job;
    }

    private bool Stale(Reading job) => job.Preview
        ? current != job.Turn || job.Turn.Candidate != null
        : job.Turn.Candidate != job;

    // gate 内で、確定に使えなくなった推論だけを中止する。前の発話の確定や
    // そのまま確定に昇格する終端候補は、次の発話が始まっても最後まで処理する。
    private void CancelStale()
    {
        if (active is { } running && Stale(running.Job)) running.Stop.Cancel();
    }

    private async Task DecodeAsync(Action? prepare)
    {
        prepare?.Invoke();
        ready = true;
        await foreach (var job in jobs.Reader.ReadAllAsync())
        {
            using var stop = new CancellationTokenSource();
            lock (gate)
            {
                if (Stale(job)) { outstanding--; continue; }
                active = (job, stop);
            }
            string text;
            try { text = transcribe(job.Audio, stop.Token); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { continue; }
            finally
            {
                lock (gate) { active = null; outstanding--; }
            }
            lock (gate)
            {
                if (stop.IsCancellationRequested || Stale(job)) continue;
                var turn = job.Turn;
                if (job.Preview)
                {
                    if (turn.Preview.Update(text, job.Clipped) is { } visible)
                        send(new(EventKind.Preview, turn.Id, visible));
                }
                else if (job.Committed) send(new(EventKind.Completed, turn.Id, text));
                else job.Result = text;
            }
        }
    }

    public void Dispose()
    {
        jobs.Writer.TryComplete();
        worker.GetAwaiter().GetResult();
    }
}
