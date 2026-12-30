using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Maimai.Desktop.VoiceInput.Recognition;

/// <summary>同梱した固定版のみを起動する。モデル名による自動ダウンロードやPATH探索は行わない。</summary>
internal sealed partial class SpeechRuntime(string modelDirectory) : IDisposable
{
    // ネイティブコードは実行ファイル直下に限定し、実測時だけGGUFを準備先から読む。
    internal static readonly string NativeRoot = Path.Combine(AppContext.BaseDirectory, "speech");
    internal const string Model = "Haas-616M-ja-v1.0-Q4_K.gguf";
    internal const string Vad = "silero-vad-309K-v6.2-F32.gguf";
    private readonly string models = Path.GetFullPath(modelDirectory);

    private readonly List<FileStream> verified = [];
    private readonly HashSet<string> allowed = new(StringComparer.OrdinalIgnoreCase);
    private readonly object gate = new();
    private bool disposed;

    // 起動直後にバックグラウンドで1度だけ照合する。発話ごとに400MBを読み直すと
    // 検証機で先頭の発話開始通知が2秒超になった。以後は読取共有で差替えを防ぐ。
    public void Verify(CancellationToken token, int threads)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            try
            {
                if (verified.Count == 0) VerifyFiles(token, threads, worker: false);
                VerifyDllList();
            }
            catch
            {
                CloseFiles();
                throw;
            }
        }
    }

    // 子だけを直接起動されても任意のDLLをロードしない。大きなGGUFは親の照合・読取ロックを維持する。
    internal static SpeechRuntime LockWorkerBinaries(string modelDirectory)
    {
        var files = new SpeechRuntime(modelDirectory);
        try
        {
            files.VerifyFiles(default, 2, worker: true);
            files.VerifyDllList();
            return files;
        }
        catch
        {
            files.Dispose();
            throw;
        }
    }

    private void VerifyDllList()
    {
        // ggmlの自動探索先に旧配置のVulkan DLLが残っている場合も拒否する。
        if (Directory.EnumerateFiles(NativeRoot, "*.dll").Any(file => !allowed.Contains(file)))
            throw new InvalidDataException("未定義の音声DLLがあります。");
    }

    private void VerifyFiles(CancellationToken token, int threads, bool worker)
    {
        using var source = typeof(SpeechRuntime).Assembly.GetManifestResourceStream("speech.lock.json")!;
        using var manifest = JsonDocument.Parse(source);
        var pins = manifest.RootElement.GetProperty("sha256Of4MiBBlocks");
        var files = new List<SpeechAssetHash>();
        foreach (string group in new[] { "binaries", "models" })
        foreach (var entry in manifest.RootElement.GetProperty(group).EnumerateObject())
        {
            // 子が先に開くVADも子自身で照合する。Haasは親の照合後、最初のPCMが届くまで開かない。
            var path = Path.Combine(group == "models" ? models : NativeRoot, entry.Name);
            if (group == "binaries") allowed.Add(path);
            if (worker && entry.Name == Model) continue;
            token.ThrowIfCancellationRequested();
            var stream = File.OpenRead(path);
            verified.Add(stream);
            files.Add(new SpeechAssetHash(stream, entry.Value.GetString()!, pins));
        }
        SpeechAssetHash.Verify(files, threads, token);
    }

    private void CloseFiles()
    {
        foreach (var stream in verified) stream.Dispose();
        verified.Clear();
        allowed.Clear();
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            CloseFiles();
        }
    }

    public ProcessStartInfo StartInfo(VoiceSettings settings)
    {
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "VoiceInputIME.exe"))
        {
            WorkingDirectory = models, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        info.Environment.Remove("GGML_BACKEND_PATH");
        info.Environment["SPEECH_NO_UPDATE_CHECK"] = "1";
        info.ArgumentList.Add(CpuWorker.Command);
        info.ArgumentList.Add(settings.Threads.ToString());
        info.ArgumentList.Add(settings.SilenceMs.ToString());
        return info;
    }

    internal static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { } // 自然終了と競合した場合
    }
}
