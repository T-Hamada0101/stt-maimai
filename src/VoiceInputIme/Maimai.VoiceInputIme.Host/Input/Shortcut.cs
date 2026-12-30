using System.Runtime.InteropServices;

namespace Maimai.VoiceInputIme;

internal sealed record Shortcut(string Name, uint Modifiers, Keys Key)
{
    internal static readonly Shortcut[] Choices =
    [
        new("Ctrl + Alt + J", 3, Keys.J),
        new("Ctrl + Alt + K", 3, Keys.K),
        new("F13", 0, Keys.F13),
        // 保存済みの ID を維持するため、選択肢は末尾に追加する。
        new("Win + H", 8, Keys.H)
    ];

    internal const int HotkeyMessage = 0x0312;
    internal bool Register(nint window, int id) => RegisterHotKey(window, id, Modifiers | 0x4000, (uint)Key);
    [DllImport("user32")] private static extern bool RegisterHotKey(nint window, int id, uint mods, uint key);
    [DllImport("user32")] internal static extern bool UnregisterHotKey(nint window, int id);
}
