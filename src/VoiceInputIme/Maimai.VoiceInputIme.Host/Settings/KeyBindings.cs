namespace Maimai.VoiceInputIme;

/// <summary>新規の登録と保存が両方成功してから、不要になったキーだけを解放する。</summary>
internal sealed class KeyBindings(Func<int, bool> register, Action<int> unregister,
    Func<HookKeys, IDisposable?> listen)
{
    internal KeySettings Current { get; private set; } = new(0, ExtraKey.None);
    private IDisposable? listener;

    // 起動時に予備キーが競合しても単独キーは使えるようにする。保存済み設定は変更しない。
    internal string? Initialize(KeySettings initial)
    {
        var error = Apply(initial);
        if (error == null || initial.Extra == ExtraKey.None || initial.Error != null) return error;
        if (Change(initial with { ShortcutId = 0 }, null) != null)
            Apply(initial with { Extra = ExtraKey.None });
        return error;
    }

    internal string? Apply(KeySettings next, Func<KeySettings, bool>? save = null) =>
        next.Error ?? Change(next, save);

    private string? Change(KeySettings next, Func<KeySettings, bool>? save)
    {
        var added = new List<int>();
        IDisposable? pending = null;
        try
        {
            for (int id = 1; id <= Shortcut.Choices.Length; id++)
            {
                if (!next.Uses(id) || Current.Uses(id)) continue;
                if (!register(id)) return $"{Shortcut.Choices[id - 1].Name} は使用中です。別のキーを選んでください。";
                added.Add(id);
            }
            if (next.Hook != Current.Hook && next.Hook.Needed)
            {
                pending = listen(next.Hook);
                if (pending == null) return "録音キーを登録できません。別のキーを選んでください。";
            }
            if (save != null && !save(next)) return "設定を保存できませんでした。以前の設定を維持します。";
            added.Clear();
            if (next.Hook != Current.Hook)
            {
                listener?.Dispose();
                listener = pending;
                pending = null;
            }
            for (int id = 1; id <= Shortcut.Choices.Length; id++)
                if (Current.Uses(id) && !next.Uses(id)) unregister(id);
            Current = next;
            return null;
        }
        finally
        {
            foreach (var id in added) unregister(id);
            pending?.Dispose();
        }
    }

    internal void Release()
    {
        listener?.Dispose();
        listener = null;
        for (int id = 1; id <= Shortcut.Choices.Length; id++)
            if (Current.Uses(id)) unregister(id);
        Current = new(0, ExtraKey.None);
    }
}
