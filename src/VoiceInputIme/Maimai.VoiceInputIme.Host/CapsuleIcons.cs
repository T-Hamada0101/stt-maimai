using System.Runtime.InteropServices;

namespace Maimai.VoiceInputIme;

/// <summary>カプセル、履歴のタスクバーボタンと通知領域で、同じ状態のアイコンを共有する。</summary>
internal sealed class CapsuleIcons : IDisposable
{
    private readonly Dictionary<(Phase, int), Icon> icons = [];

    internal void Apply(Phase phase, Form panel, NotifyIcon tray, Form? history)
    {
        if (phase == Phase.Finishing) phase = Phase.Busy;
        panel.Icon = Get(phase, 64);
        if (history != null) history.Icon = panel.Icon;
        // 通知領域では大きなアイコンを縮小するとマイクの細い線が欠ける。
        tray.Icon = Get(phase, SystemInformation.SmallIconSize.Width);
    }

    private Icon Get(Phase phase, int size)
    {
        if (icons.TryGetValue((phase, size), out var existing)) return existing;

        using var image = Capsule.DrawIcon(phase, size);
        nint handle = image.GetHicon();
        try
        {
            // FromHandle は元の HICON を所有しない。複製だけをウィンドウの寿命まで保持する。
            using var borrowed = Icon.FromHandle(handle);
            return icons[(phase, size)] = (Icon)borrowed.Clone();
        }
        finally { DestroyIcon(handle); }
    }

    public void Dispose()
    {
        foreach (var icon in icons.Values) icon.Dispose();
        icons.Clear();
    }

    [DllImport("user32")] private static extern bool DestroyIcon(nint icon);
}
