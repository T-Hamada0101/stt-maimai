using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Maimai.Desktop.VoiceInput.Recognition;
using CpuSet = Maimai.Desktop.VoiceInput.Recognition.InferenceCores.CpuSet;

namespace Maimai.VoiceInputIme.Tests;

public sealed class CpuDecoderTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    [Fact]
    public void FourThreadsRequireEightAvailableFastPhysicalCores()
    {
        var cores = Enumerable.Range(0, 16).Select(i => new CpuSet
        {
            Size = (uint)Marshal.SizeOf<CpuSet>(), Id = (uint)i + 100, Logical = (byte)i,
            Core = (byte)(i / 2), EfficiencyClass = 1
        }).ToArray();
        int Budget() => InferenceCores.DictationThreads(MemoryMarshal.AsBytes(cores.AsSpan()));
        Assert.Equal(4, Budget());
        Assert.Empty(InferenceCores.Select(MemoryMarshal.AsBytes(cores.AsSpan()), 4));
        Assert.Equal(new uint[] { 100, 102 }, InferenceCores.Select(MemoryMarshal.AsBytes(cores.AsSpan()), 2));
        cores[0].Flags = cores[1].Flags = 2;
        Assert.Equal(2, Budget());
        cores[0].Flags = cores[1].Flags = 0;
        cores[0].EfficiencyClass = cores[1].EfficiencyClass = 0;
        Assert.Equal(2, Budget());
        Assert.Equal(new uint[] { 102, 104, 106, 108 }, InferenceCores.Select(MemoryMarshal.AsBytes(cores.AsSpan()), 4));
        cores[0].EfficiencyClass = cores[1].EfficiencyClass = 1;
        cores[1].Group = 1;
        Assert.Equal(2, Budget());
        cores[1].Group = 0;
        cores[0].Size = 0;
        Assert.Equal(2, Budget());
        Assert.Equal(2, InferenceCores.DictationThreads([]));
    }

    [Fact]
    public void StopCancelsThePreviewAndTranscribesTheEntirePhraseOnce()
    {
        var events = new ConcurrentQueue<RecognitionEvent>();
        using var preview = new ManualResetEventSlim();
        using var aborted = new ManualResetEventSlim();
        int calls = 0;
        string Recognize(float[] samples, CancellationToken token)
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                preview.Set();
                Assert.True(token.WaitHandle.WaitOne(Timeout));
                aborted.Set();
                token.ThrowIfCancellationRequested();
            }
            Assert.Equal(11000, samples.Length);
            Assert.False(token.IsCancellationRequested);
            return "確定した文";
        }

        using (var decoder = new CpuDecoder(Recognize, events.Enqueue))
        {
            var samples = new SpeechSegments(300, decoder);
            samples.Append(new float[11000]);
            decoder.Listen(samples, 0, 7000, null, true);
            Assert.True(preview.Wait(Timeout));
            decoder.Commit(samples, 0, 11000);
            Assert.True(aborted.Wait(Timeout));
        }
        Assert.Equal(2, calls);
        Assert.Equal(new[] { EventKind.Started, EventKind.Stopped, EventKind.Completed }, events.Select(e => e.Kind));
        Assert.Equal("確定した文", events.Last().Text);
    }

    [Fact]
    public void MatchingCandidateAndPreviousFinalSurviveTheNextTurn()
    {
        var events = new ConcurrentQueue<RecognitionEvent>();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int calls = 0;
        string Recognize(float[] samples, CancellationToken token)
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                entered.Set();
                Assert.True(release.Wait(Timeout));
            }
            Assert.False(token.IsCancellationRequested);
            return samples.Length.ToString();
        }

        using (var decoder = new CpuDecoder(Recognize, events.Enqueue))
        {
            var samples = new SpeechSegments(500, decoder);
            samples.Append(new float[24000]);
            decoder.Listen(samples, 0, 13000, 12000, true);
            Assert.True(entered.Wait(Timeout));
            decoder.Commit(samples, 0, 12000);
            decoder.Commit(samples, 14000, 24000);
            release.Set();
        }
        Assert.Equal(2, calls);
        var completed = events.Where(e => e.Kind == EventKind.Completed).ToArray();
        Assert.Equal(new[] { "1", "2" }, completed.Select(e => e.Id));
        Assert.Equal(new[] { "12000", "10000" }, completed.Select(e => e.Text));
    }

    [Fact]
    public void ACancelledCandidateCannotBecomeFinalEvenIfTheDecoderReturnsText()
    {
        var events = new ConcurrentQueue<RecognitionEvent>();
        using var entered = new ManualResetEventSlim();
        using var rejected = new ManualResetEventSlim();
        string Recognize(float[] samples, CancellationToken token)
        {
            if (samples.Length != 12000) return "最後まで話した文";
            entered.Set();
            Assert.True(token.WaitHandle.WaitOne(Timeout));
            rejected.Set();
            return "途中までの文";
        }

        using (var decoder = new CpuDecoder(Recognize, events.Enqueue))
        {
            var samples = new SpeechSegments(500, decoder);
            samples.Append(new float[20000]);
            decoder.Listen(samples, 0, 13000, 12000, true);
            Assert.True(entered.Wait(Timeout));
            decoder.Listen(samples, 0, 14500, null, true);
            Assert.True(rejected.Wait(Timeout));
            decoder.Commit(samples, 0, 20000);
        }
        Assert.Equal("最後まで話した文", Assert.Single(events, e => e.Kind == EventKind.Completed).Text);
        Assert.DoesNotContain(events, e => e.Text == "途中までの文");
    }
}
