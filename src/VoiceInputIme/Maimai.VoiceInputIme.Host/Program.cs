using Maimai.Desktop.VoiceInput.Recognition;

namespace Maimai.VoiceInputIme;

internal static class Program
{
    internal static bool IsPanelCommand(string[] args) => args is [] or ["--demo"];

    [STAThread]
    static int Main(string[] args)
    {
        if (args is [CpuWorker.Command, ..]) return CpuWorker.Run(args);
        if (args is ["--self-test"]) return AudioCheck.RunAsync().GetAwaiter().GetResult();
        ApplicationConfiguration.Initialize();
        if (args is ["--verify-install"])
        {
            try
            {
                using var runtime = new SpeechRuntime(SpeechRuntime.NativeRoot);
                runtime.Verify(CancellationToken.None, Dictation.Settings.Threads);
                return 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return 1;
            }
        }
        if (!IsPanelCommand(args)) return 2;
        using var instance = new Mutex(true, @"Local\Maimai.VoiceInputIME.Host", out bool first);
        if (!first)
        {
            MessageBox.Show("音声入力IMEは起動済みです。タスクトレイのアイコンをクリックすると表示できます。", "音声入力IME");
            return 1;
        }
        Application.Run(new VoicePanel(args.Length > 0));
        return 0;
    }
}
