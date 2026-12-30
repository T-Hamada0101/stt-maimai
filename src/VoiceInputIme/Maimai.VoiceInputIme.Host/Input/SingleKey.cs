using System.Runtime.InteropServices;

namespace Maimai.VoiceInputIme;

// Maimai-Keys.json には数値で保存する。既存の割り当ては変更しない。
internal enum ExtraKey
{
    None = 0, RightControl = 1, RightAlt = 2, FnAsF13 = 3, Copilot = 4, CapsLock = 5, CopilotWinC = 6
}

internal readonly record struct HookKeys(Keys Single, bool WinH)
{
    internal bool Needed => Single != Keys.None || WinH;
}

[Flags]
internal enum HeldModifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

internal readonly record struct KeyAction(bool Consume, bool Toggle = false, bool MaskWin = false);

/// <summary>登録したキーだけ押下と解放を対にする。長押しによる繰り返しでは再判定しない。</summary>
internal sealed class SingleTap(Keys key, HeldModifiers required)
{
    private bool held, alone, consume;

    internal bool Held => held;

    internal void Interrupt(bool up)
    {
        // Copilot の Win・Shift と Win+H の Win は、本体より先に離される場合もある。
        if (!up || required == HeldModifiers.None) alone = false;
    }

    internal KeyAction Observe(bool up, bool otherHeld, Func<HeldModifiers> modifiers)
    {
        if (up)
        {
            var action = new KeyAction(consume, held && alone);
            held = alone = consume = false;
            return action;
        }
        if (held) return new(consume);
        held = true;
        alone = !otherHeld && modifiers() == required;
        // 右Ctrl は通常の Ctrl 操作に必要。ほかは一致したときだけ標準動作を抑える。
        consume = alone && key != Keys.RControlKey;
        return new(consume, MaskWin: consume && (required & HeldModifiers.Win) != 0);
    }
}

/// <summary>単独キーと Win+H を同時に扱う。無関係なキーの内容は保持しない。</summary>
internal sealed class RecordingKeys(HookKeys keys, Func<HeldModifiers> modifiers, bool injectedOnly = false)
{
    // Copilot は機種によって異なるキー列を送る。選ばれた方式だけを対象にする。
    private readonly SingleTap? single = keys.Single == Keys.None ? null : new(keys.Single, keys.Single switch
    {
        Keys.F23 => HeldModifiers.Win | HeldModifiers.Shift,
        Keys.C => HeldModifiers.Win,
        _ => HeldModifiers.None
    });
    private readonly SingleTap? backup = keys.WinH ? new(Keys.H, HeldModifiers.Win) : null;

    internal KeyAction Observe(Keys input, int scanCode, bool up, bool injected)
    {
        // 通常版の録音は実キー限定。固定文の操作試験だけは逆に実キーを無視する。
        if (injected != injectedOnly)
        {
            if (!up) { single?.Interrupt(false); backup?.Interrupt(false); }
            return default;
        }
        // 日本語106/109の「英数 / Caps Lock」。別のかな・英数キーは横取りしない。
        if (scanCode == 0x3a && (int)input is 0xf0 or 0xf1 or 0xf2) input = Keys.CapsLock;
        bool isSingle = single != null && input == keys.Single;
        bool isBackup = backup != null && input == Keys.H;
        if (!isSingle) single?.Interrupt(up);
        if (!isBackup) backup?.Interrupt(up);
        if (isSingle) return single!.Observe(up, backup?.Held == true, modifiers);
        if (isBackup) return backup!.Observe(up, single?.Held == true, modifiers);
        return default;
    }
}

/// <summary>左右の区別や Windows の予約キーは通常のホットキー登録では扱えない。録音はフック外で行う。</summary>
internal sealed class SingleKey : IDisposable
{
    private readonly Callback callback;
    private readonly RecordingKeys keys;
    private readonly Action toggle;
    private nint hook;

    internal SingleKey(Keys key, Action toggle, bool injectedOnly = false)
        : this(new HookKeys(key, false), toggle, injectedOnly) { }

    internal SingleKey(HookKeys choice, Action toggle, bool injectedOnly = false)
    {
        if (!choice.Needed || choice.Single is not (Keys.None or Keys.RControlKey or Keys.RMenu or Keys.F23 or Keys.C or Keys.CapsLock))
            throw new ArgumentOutOfRangeException(nameof(choice));
        this.toggle = toggle;
        keys = new(choice, Modifiers, injectedOnly);
        callback = Handle;
        hook = SetWindowsHookExW(13, callback, GetModuleHandleW(null), 0);
    }

    internal bool Registered => hook != 0;

    // 対象キーの最初の押下時にだけ、それより前から押されている修飾キーを調べる。
    private static HeldModifiers Modifiers()
    {
        static bool Down(Keys key) => Native.GetAsyncKeyState((int)key) < 0;
        HeldModifiers held = 0;
        if (Down(Keys.ControlKey)) held |= HeldModifiers.Ctrl;
        if (Down(Keys.Menu)) held |= HeldModifiers.Alt;
        if (Down(Keys.ShiftKey)) held |= HeldModifiers.Shift;
        if (Down(Keys.LWin) || Down(Keys.RWin)) held |= HeldModifiers.Win;
        return held;
    }

    private nint Handle(int code, nint message, nint data)
    {
        if (code == 0 && Registered)
        {
            var input = (Keys)Marshal.ReadInt32(data);
            bool up = message is 0x101 or 0x105;
            bool injected = (Marshal.ReadInt32(data, 8) & 0x10) != 0;
            var result = keys.Observe(input, Marshal.ReadInt32(data, 4), up, injected);
            if (result.MaskWin)
            {
                // H / F23 / C を止めると Win 単押しに見える。文字を出さないキーの解放でスタートを抑える。
                var mask = new KeyboardInput { Type = 1, VirtualKey = 0xff, Flags = 2 };
                SendInput(1, in mask, Marshal.SizeOf<KeyboardInput>());
            }
            if (result.Toggle) toggle();
            if (result.Consume) return 1;
        }
        return CallNextHookEx(0, code, message, data);
    }

    public void Dispose()
    {
        if (hook == 0) return;
        UnhookWindowsHookEx(hook);
        hook = 0;
        GC.KeepAlive(callback);
    }

    // Windows x64 の INPUT 共用体のうち KEYBDINPUT の必要なフィールドだけを使う。
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct KeyboardInput
    {
        [FieldOffset(0)] internal uint Type;
        [FieldOffset(8)] internal ushort VirtualKey;
        [FieldOffset(12)] internal uint Flags;
    }

    [DllImport("user32")] private static extern uint SendInput(uint count, in KeyboardInput input, int size);
    private delegate nint Callback(int code, nint message, nint data);
    [DllImport("user32")] private static extern nint SetWindowsHookExW(int type, Callback callback, nint module, uint thread);
    [DllImport("user32")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
}
