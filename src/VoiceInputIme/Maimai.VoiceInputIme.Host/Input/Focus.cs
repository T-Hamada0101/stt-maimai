using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Maimai.VoiceInputIme;

internal enum Field { Notepad, Grid, CellEditor, Chromium, Sakura, Terminal }

/// <summary>プロセス・前面ウィンドウ・実際の入力部品を照合する。本文やウィンドウ名は保存しない。</summary>
internal readonly record struct Focus(nint Window, nint Edit, int Pid, uint Thread, nint Layout, Field Field)
{
    internal static Focus? Read(out Native.Gui g)
    {
        g = new() { Size = Marshal.SizeOf<Native.Gui>() };
        var root = Native.GetForegroundWindow();
        var thread = Native.GetWindowThreadProcessId(root, out var pid);
        if (root == 0 || thread == 0) return null;
        // 従来のコンソールの HWND はクライアント所有で GUI スレッドにフォーカスがない場合がある。
        if (Native.Class(root) == TerminalInput.ConsoleClass)
        {
            if (!Native.IsWindowEnabled(root) || !Native.IsWindowVisible(root)) return null;
            return new(root, root, pid, thread, Native.GetKeyboardLayout(thread), Field.Terminal);
        }
        if (!Native.GetGUIThreadInfo(thread, ref g) || g.Active != root ||
            g.Focus == 0 || (g.Flags & ~1u) != 0 || Native.GetAncestor(g.Focus, 2) != root ||
            !Native.IsWindowEnabled(g.Focus) || !Native.IsWindowVisible(g.Focus)) return null;
        var input = Native.GetWindowThreadProcessId(g.Focus, out var owner);
        if (input == 0 || owner != pid) return null;
        Field? type = (Native.Class(root), Native.Class(g.Focus)) switch
        {
            (TerminalInput.ModernClass, _) => Field.Terminal,
            ("Notepad", "RichEditD2DPT") => Field.Notepad,
            ("XLMAIN", "EXCEL7") => Field.Grid,
            ("XLMAIN", "EXCEL6") => Field.CellEditor,
            (var window, var edit) when SakuraCaret.IsBody(window, edit) => Field.Sakura,
            // Chrome とデスクトップ版チャットは HWND だけでは入力欄を区別できない。
            // ここでは候補に留め、ChatPrompt.Read が実際の入力欄を識別する。
            (var window, _) when window.StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal) => Field.Chromium,
            _ => null
        };
        var layout = Native.GetKeyboardLayout(input);
        if (type == null || layout == 0) return null;
        return new(root, g.Focus, pid, input, layout, type.Value);
    }

    internal bool IsSupportedApp(out ChatApp? app)
    {
        app = null;
        if (Field == Field.Chromium)
        {
            app = ChatProcess.Read(Pid);
            return app != null;
        }
        if (Field == Field.Terminal && Native.Class(Window) == TerminalInput.ConsoleClass) return true;
        using var p = Process.GetProcessById(Pid);
        string name = Field switch
        {
            Field.Terminal => "WindowsTerminal",
            Field.Notepad => "Notepad",
            Field.Grid or Field.CellEditor => "EXCEL",
            Field.Sakura => "sakura",
            _ => ""
        };
        return p.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase);
    }
}

internal static partial class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Gui
    {
        internal int Size;
        internal uint Flags;
        internal nint Active, Focus, Capture, Menu, Move, Caret;
        internal int Left, Top, Right, Bottom;
    }

    internal static string Class(nint hwnd)
    {
        var name = new StringBuilder(80);
        return GetClassName(hwnd, name, name.Capacity) == 0 ? "" : name.ToString();
    }

    // サクラのスクロール位置・ステータスバーと IME の照会は、認識中に 250 ms を超えることがある。
    // UI スレッドで行うメモ帳の確認は短いままにし、ワーカー側の読み取りだけに余裕を持たせる。
    internal static nint? Query(nint hwnd, uint message, nuint w = 0)
    {
        uint timeout = message is 0x000E or 0x00B0 ? 250u : 550u;
        return hwnd != 0 && SendMessageTimeoutW(hwnd, message, w, 0, 0x23, timeout, out var result) != 0 ? result : null;
    }

    // EM_REPLACESEL はタイムアウトでも反映済みの可能性がある。書き込みは必ず一度だけ。
    internal static bool ReplaceSelection(nint edit, nint text) =>
        SendMessageTimeoutW(edit, 0x00C2, 1, text, 0x23, 250, out _) != 0;

    internal static nint? Mode(nint field) => Query(ImmGetDefaultIMEWnd(field), 0x0283, 5);

    [DllImport("user32")] internal static extern bool SetForegroundWindow(nint window);
    [DllImport("user32")] internal static extern nint GetForegroundWindow();
    [DllImport("user32")] internal static extern uint GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32")] internal static extern bool GetGUIThreadInfo(uint thread, ref Gui gui);
    [DllImport("user32")] internal static extern nint GetAncestor(nint h, uint flags);
    [DllImport("user32")] internal static extern bool IsWindowEnabled(nint h);
    [DllImport("user32")] internal static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] internal static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint h, StringBuilder buffer, int size);
    [DllImport("user32")] internal static extern nint SendMessageTimeoutW(nint h, uint message, nuint w, nint l, uint flags, uint timeout, out nint result);
    [DllImport("imm32")] internal static extern nint ImmGetDefaultIMEWnd(nint h);
}
