using System.Net.Http;
using Maimai.Updates;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;

internal static class Program
{
    const string Host = "VoiceInputIME.dll";
    const string Pending = "pending.pkg";
    const string Backup = "previous.bak";
    const int MaxSize = 16 * 1024 * 1024;

    static int Main(string[] args)
    {
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        using var gate = new Mutex(false, @"Local\stt-maimai.update");
        try { if (!gate.WaitOne(12000)) return 2; }
        catch (AbandonedMutexException) { }
        try
        {
            if (args is ["--apply-only"]) return Try(Apply);
            if (args.Length == 0)
            {
                Try(Apply);
                try { StartHost("").Dispose(); }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "stt-maimai 起動エラー");
                    return 1;
                }
            }
            else if (args is not ["--check-only"]) return 2;
        }
        finally { gate.ReleaseMutex(); }
        // GitHub の応答待ちでカプセルの表示や次回起動を妨げない。
        if (args.Length != 0) return RunCheck();
        RunCheck();
        return 0;
    }

    static int RunCheck()
    {
        using var check = new Mutex(true, @"Local\stt-maimai.check", out bool owner);
        return owner ? Try(Check) : 2;
    }

    static Process StartHost(string args) => Process.Start(new ProcessStartInfo(
        Path.GetFullPath("VoiceInputIME.exe"), args) {
            WorkingDirectory = AppContext.BaseDirectory, UseShellExecute = false
        })!;

    static int Try(Action action)
    {
        try { action(); return 0; }
        catch (Exception ex)
        {
            try { File.WriteAllText("update-error.log", $"{DateTime.Now:s} {action.Method.Name} {ex.Message}"); }
            catch { }
            return 1;
        }
    }

    static byte[] ReadLimited(string path, int limit)
    {
        using var file = File.OpenRead(path);
        if (file.Length <= 0 || file.Length > limit) throw new InvalidDataException();
        var data = new byte[(int)file.Length];
        file.ReadExactly(data);
        return data;
    }

    static Version Installed => AssemblyName.GetAssemblyName(Host).Version!;

    // 先頭64バイトは P-256 の固定長署名。検証済みのメモリからのみ展開する。
    static Version Verify(byte[] package)
    {
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(File.ReadAllBytes("update.pub"), out _);
        if (package.Length <= 64 || !key.VerifyData(package.AsSpan(64), package.AsSpan(0,64),
                HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            throw new CryptographicException("更新署名が一致しません。");
        using var stream = new MemoryStream(package, 64, package.Length - 64, false);
        using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
        var metadata = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
        var assembly = metadata.GetAssemblyDefinition();
        if (metadata.GetString(assembly.Name) != "VoiceInputIME") throw new InvalidDataException();
        return assembly.Version;
    }

    static void Check()
    {
        var source = File.ReadAllText("update-source.txt").Trim();
        using var client = new HttpClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(16));
        byte[] Fetch(string name, int limit) =>
            Path.IsPathFullyQualified(source) && Path.GetPathRoot(source)?.Length == 3
                ? ReadLimited(Path.Combine(source, name), limit)
                : ReleaseFeed.Download(client, source, name, limit, deadline.Token).GetAwaiter().GetResult();
        var latest = ReleaseFeed.VersionFrom(Fetch("latest.txt", 64));
        if (latest <= Installed) return;
        if (File.Exists(Pending))
        {
            try { if (Verify(ReadLimited(Pending, MaxSize)) >= latest) return; }
            catch (Exception ex) when (ex is CryptographicException or InvalidDataException or FileNotFoundException) { }
        }
        var package = Fetch($"VoiceInputIME-{latest}.pkg", MaxSize);
        if (Verify(package) != latest) throw new InvalidDataException();
        // 通信中は起動を妨げず、保存時だけ適用処理と排他する。
        using var gate = new Mutex(false, @"Local\stt-maimai.update");
        try { if (!gate.WaitOne(1500)) throw new TimeoutException(); }
        catch (AbandonedMutexException) { }
        try
        {
            if (latest <= Installed) return;
            File.WriteAllBytes("pending.tmp", package);
            File.Move("pending.tmp", Pending, true);
        }
        finally { gate.ReleaseMutex(); }
    }

    static void Apply()
    {
        if (!File.Exists(Pending)) return;
        using var host = new Mutex(true, @"Local\Maimai.VoiceInputIME.Host", out bool idle);
        if (!idle) return;
        var package = ReadLimited(Pending, MaxSize);
        var version = Verify(package);
        if (version > Installed)
        {
            File.WriteAllBytes("next.tmp", package.AsSpan(64));
            File.Replace("next.tmp", Host, Backup);
            try
            {
                using var test = StartHost("--verify-install");
                if (!test.WaitForExit(10000) || test.ExitCode != 0 || Installed != version)
                    throw new InvalidDataException("更新版の起動確認に失敗しました。");
            }
            catch
            {
                File.Replace(Backup, Host, null);
                throw;
            }
        }
        File.Delete(Pending);
    }
}
