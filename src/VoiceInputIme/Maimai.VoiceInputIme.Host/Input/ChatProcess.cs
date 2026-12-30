using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Maimai.VoiceInputIme;

internal enum ChatApp { Chrome, Edge, Gemini, Codex, Claude, Copilot, ChatGPT, OpenAI }

/// <summary>Chromium 系ウィンドウだけではブラウザー・チャット・端末を区別できない。</summary>
internal static class ChatProcess
{
    internal static ChatApp? Read(int pid)
    {
        // MainModule は他ユーザーのプロセスで開けない場合がある。イメージ名とパッケージ名だけを照会する。
        using var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process.IsInvalid) return null;
        var path = new StringBuilder(1024);
        int length = path.Capacity;
        if (!QueryFullProcessImageNameW(process, 0, path, ref length)) return null;
        var family = new StringBuilder(128);
        length = family.Capacity;
        return GetPackageFamilyName(process, ref length, family) switch
        {
            0 => Identify(path.ToString(), family.ToString()),
            15700 /* APPMODEL_ERROR_NO_PACKAGE */ => Identify(path.ToString(), ""),
            _ => null
        };
    }

    internal static ChatApp? Identify(string path, string family)
    {
        var name = Path.GetFileName(path);
        // Gemini サイドパネルか通常の入力欄かは、フォーカス中の文書を取得してから判定する。
        if (name.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase)) return ChatApp.Chrome;
        if (name.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase)) return ChatApp.Edge;
        // Microsoft Copilot の本体。補助プロセスや同名の開発ツールは対象外。
        if (name.Equals("copilotapp.exe", StringComparison.OrdinalIgnoreCase) &&
            (IsCopilotPath(path, Environment.SpecialFolder.ProgramFilesX86) ||
             IsCopilotPath(path, Environment.SpecialFolder.ProgramFiles))) return ChatApp.Copilot;
        // 同名の CLI、app\resources 以下の補助プロセスは対象外。
        if (!string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "app", StringComparison.OrdinalIgnoreCase))
            return null;
        // 同じインストール済みの exe を直接起動すると、プロセスにパッケージ ID が付かない。
        if (family.Length == 0) family = InstalledFamily(path);
        // 共通の ChatGPT.exe では、文書を確認するまで ChatGPT と Codex を区別できない。
        if (name.Equals("ChatGPT.exe", StringComparison.OrdinalIgnoreCase))
            return family switch
            {
                "OpenAI.Codex_2p2nqsd0c76g0" => ChatApp.OpenAI,
                "OpenAI.ChatGPT_2p2nqsd0c76g0" => ChatApp.ChatGPT,
                _ => null
            };
        if (family == "OpenAI.Codex_2p2nqsd0c76g0" && name.Equals("Codex.exe", StringComparison.OrdinalIgnoreCase))
            return ChatApp.Codex;
        if (family == "Claude_pzs8sxrjxfjjc" && name.Equals("Claude.exe", StringComparison.OrdinalIgnoreCase))
            return ChatApp.Claude;
        return null;
    }

    private static bool IsCopilotPath(string path, Environment.SpecialFolder folder)
    {
        string root = Environment.GetFolderPath(folder);
        return root.Length > 0 && path.Equals(Path.Combine(root, @"Microsoft\Copilot\Application\copilotapp.exe"),
            StringComparison.OrdinalIgnoreCase);
    }

    private static string InstalledFamily(string path)
    {
        var package = Path.GetDirectoryName(Path.GetDirectoryName(path));
        var store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
        if (!store.Equals(Path.GetDirectoryName(package), StringComparison.OrdinalIgnoreCase)) return "";
        var family = new StringBuilder(128);
        int length = family.Capacity;
        return PackageFamilyNameFromFullName(Path.GetFileName(package)!, ref length, family) == 0 ? family.ToString() : "";
    }

    [DllImport("kernel32")] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder path, ref int size);
    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackageFamilyName(SafeProcessHandle process, ref int length, StringBuilder family);
    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int PackageFamilyNameFromFullName(string fullName, ref int length, StringBuilder family);
}
