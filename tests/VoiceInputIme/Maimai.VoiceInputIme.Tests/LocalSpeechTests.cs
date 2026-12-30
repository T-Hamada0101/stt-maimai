using Maimai.Desktop.VoiceInput.Recognition;

namespace Maimai.VoiceInputIme.Tests;

/// <summary>日本語SAPIまたはベンチの朗読試料を使用する。録音・実アプリ操作はしない。</summary>
public sealed class LocalSpeechTests
{
    private sealed class LocalSpeechAttribute : FactAttribute
    {
        public LocalSpeechAttribute()
        {
            if (Environment.GetEnvironmentVariable("Maimai_IME_SPEECH_TEST") is not ("1" or "kokoro" or "sherpa"))
                Skip = "日本語SAPIと音声資産を準備した後に Maimai_IME_SPEECH_TEST=1 で実行する。";
        }
    }

    private static string Root()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "stt-maimai.slnx"))) root = root.Parent;
        return root!.FullName;
    }

    private static SpeechRuntime Runtime() =>
        new(Path.Combine(Root(), ".local", "tools", "voice-input", "0.18.1", "runtime"));

    // 同じ音声でも無音で区切った1回目とEOFの2回目は末尾の余白が異なる。
    // 0.3.1のCPU 2スレッドで同じPCM列を認識した結果を全文で比較する。
    private static (byte[] Pcm, string ExpectedPair) Sample()
    {
        var source = Environment.GetEnvironmentVariable("Maimai_IME_SPEECH_TEST");
        if (source == "sherpa")
        {
            var wave = File.ReadAllBytes(Environment.GetEnvironmentVariable("Maimai_IME_SPEECH_WAV")!);
            Assert.Equal("460BD8DCCB0D2A5F4E29C628F837BE4082D13DEFC64C3FC21DD1B6BB0E119095",
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(wave)));
            const string phrase = "うちの中学は弁当制で、持って行けない場合は、五十円の学校販売のパンを買う";
            return (wave[44..], phrase + phrase);
        }
        return source == "kokoro"
            ? (File.ReadAllBytes(Path.Combine(Root(), ".local", "bench", "pcm", "060.pcm")),
                "私が決して世話の焼けるひとでないからかまうまいというと、" +
                "私が決して世話の焼けるひとでないから構うまいというと、")
            : (AudioCheck.Synthesize(), AudioCheck.Phrase + AudioCheck.Phrase);
    }

    [Fact]
    public void DictationUsesTheLocalCpuBudgetAndNoExternalBackend()
    {
        using var runtime = new SpeechRuntime(SpeechRuntime.NativeRoot);
        var info = runtime.StartInfo(Dictation.Settings);
        Assert.Equal("VoiceInputIME.exe", Path.GetFileName(info.FileName));
        string threads = InferenceCores.DictationThreads().ToString();
        Assert.True(threads is "2" or "4");
        Assert.Equal(new[] { "--cpu-asr", threads, "500" }, info.ArgumentList);
        Assert.Equal(new[] { "--cpu-asr", threads, "300" }, runtime.StartInfo(Dictation.LiveSettings).ArgumentList);
        Assert.False(info.Environment.ContainsKey("GGML_BACKEND_PATH"));
        Assert.Null(new Dictation(runtime).Updates);
    }

    [Fact]
    public void ShorterUtterancesAreLimitedToStreamingInChatGptAndTheSharedApp()
    {
        using var runtime = new SpeechRuntime(SpeechRuntime.NativeRoot);
        string threads = Dictation.Settings.Threads.ToString();
        foreach (var app in Enum.GetValues<ChatApp>())
        {
            Assert.Equal(new[] { "--cpu-asr", threads, "500" }, new Dictation(runtime, false, app).WorkerStartInfo().ArgumentList);
            var live = new Dictation(runtime, true, app).WorkerStartInfo();
            Assert.Equal(app is ChatApp.ChatGPT or ChatApp.OpenAI
                ? new[] { "--cpu-asr", threads, "300", "--short-segments" }
                : new[] { "--cpu-asr", threads, "300" }, live.ArgumentList);
        }
    }

    [Fact]
    public async Task CancellingBeforeStartClosesTheLiveReader()
    {
        using var runtime = Runtime();
        var speech = new Dictation(runtime, live: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => speech.RunAsync(
            (_, _) => Assert.Fail("録音せずに中止する"), default, new CancellationToken(true)));
        Assert.False(await speech.Updates!.WaitToReadAsync());
    }

    [LocalSpeech]
    public async Task FirstPhraseArrivesBeforeStopAndOnlyTheTailIsInsertedAtStop()
    {
        using var runtime = Runtime();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var stop = new CancellationTokenSource();
        using var resume = new ManualResetEventSlim();
        var (voice, expected) = Sample();
        var speech = new Dictation(runtime, live: true);
        var output = new DictationOutput(new EditorTarget(new(1, 2, 3, 4, 1041, Field.Notepad), 1, 0, 0, 0, 0));
        var inserted = new List<string>();
        Task<WriteResult> Insert(EditorTarget target, string text)
        {
            inserted.Add(text);
            return Task.FromResult(new WriteResult(Delivery.Inserted,
                target with { Offset = target.Offset + text.Length, Length = target.Length + text.Length }));
        }
        var recording = speech.RunAsync((send, token) =>
        {
            byte[] tail;
            if (Environment.GetEnvironmentVariable("Maimai_IME_SPEECH_TEST") == "sherpa")
            {
                // 同じ音声を約350 msの間でつなぐ。2文目の途中で1文目が確定し、残りは無音を待たず停止する。
                const int bytesPerMs = 32;
                send(voice[..(6280 * bytesPerMs)]);
                send(voice[(260 * bytesPerMs)..(1500 * bytesPerMs)]);
                tail = voice[(1500 * bytesPerMs)..(6300 * bytesPerMs)];
            }
            else
            {
                send(new byte[6400]);
                send(voice);
                send(new byte[32000]);
                tail = voice;
            }
            resume.Wait(token);
            send(tail);
            stop.Cancel();
        }, stop.Token, timeout.Token);
        try
        {
            string first = await speech.Updates!.ReadAsync(timeout.Token);
            await output.AppendAsync(first, Insert);
            Assert.False(stop.IsCancellationRequested);
            Assert.False(recording.IsCompleted);
            Assert.Equal(first, Assert.Single(inserted));
            resume.Set();
            // 手動停止では終了を待たず、到着した確定通知に合わせて追記する。
            string last = await speech.Updates.ReadAsync(timeout.Token);
            await output.AppendAsync(last, Insert);
            string final = await recording;
            await output.AppendAsync(final, Insert);
            Assert.Equal(final, last);
            Assert.False(await speech.Updates.WaitToReadAsync(timeout.Token));
            Assert.Equal(2, inserted.Count);
            Assert.Equal(expected, final.Replace("。", ""));
            Assert.Equal(final, string.Concat(inserted));
            Assert.Empty(output.Remaining(final));
        }
        finally
        {
            timeout.Cancel();
            await ((Task)recording).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    [LocalSpeech]
    public async Task ChatGptKeepsGettingConfirmedTextDuringContinuousSpeech()
    {
        using var runtime = Runtime();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var resume = new SemaphoreSlim(0);
        var (voice, _) = Sample();
        bool sherpa = Environment.GetEnvironmentVariable("Maimai_IME_SPEECH_TEST") == "sherpa";
        // 朗読試料は前後の無音を切り、同じ文を間を空けずにつなぐ。
        var phrase = sherpa ? voice[(530 * 32)..(6080 * 32)] : voice;
        var speech = new Dictation(runtime, true, ChatApp.OpenAI);
        var recording = speech.RunAsync((send, token) =>
        {
            send(new byte[300 * 32]);
            // 無休止の試料は先頭約11秒をまとめて渡し、短い試料は無音で区切る。
            if (sherpa) send(phrase);
            for (int i = 0; i < 3; i++)
            {
                send(phrase);
                if (!sherpa) send(new byte[16000]);
                resume.Wait(token);
            }
        }, default, timeout.Token);
        try
        {
            string confirmed = "";
            for (int i = 0; i < 3; i++)
            {
                string next = await speech.Updates!.ReadAsync(timeout.Token);
                Assert.StartsWith(confirmed, next);
                Assert.True(next.Length > confirmed.Length);
                Assert.False(recording.IsCompleted);
                confirmed = next;
                resume.Release();
            }
            string final = await recording;
            Assert.StartsWith(confirmed, final);
            Assert.Equal(speech.Confirmed, final);
            if (sherpa)
            {
                Assert.True(final.Length > confirmed.Length);
                Assert.Equal(4, final.Split("うちの中学").Length - 1);
                Assert.Equal(4, final.Split("パンを買う").Length - 1);
            }
        }
        finally
        {
            timeout.Cancel();
            await ((Task)recording).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    [LocalSpeech]
    public async Task StopFlushesLastPhraseAndKeepsEarlierPhraseExactlyOnce()
    {
        using var runtime = Runtime();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var stop = new CancellationTokenSource();
        var (voice, expected) = Sample();
        var text = await new Dictation(runtime).RunAsync((send, token) =>
        {
            send(new byte[6400]);
            send(voice);
            send(new byte[48000]);
            send(voice);
            stop.Cancel();
            token.ThrowIfCancellationRequested();
        }, stop.Token, timeout.Token);
        Assert.Equal(expected, text.Replace("。", ""));
    }

    [LocalSpeech]
    public async Task DiscardCancelsResultEvenIfAudioAlreadyEnteredThePipe()
    {
        using var runtime = Runtime();
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new Dictation(runtime).RunAsync((send, token) =>
            {
                send(Sample().Pcm);
                send(new byte[32000]);
                token.WaitHandle.WaitOne(250);
                cancel.Cancel();
            }, CancellationToken.None, cancel.Token));
    }

    [LocalSpeech]
    public async Task SilenceDoesNotProduceText()
    {
        using var runtime = Runtime();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        string text = await new Dictation(runtime).RunAsync((send, _) => send(new byte[64000]),
            CancellationToken.None, timeout.Token);
        Assert.Empty(text);
    }
}
