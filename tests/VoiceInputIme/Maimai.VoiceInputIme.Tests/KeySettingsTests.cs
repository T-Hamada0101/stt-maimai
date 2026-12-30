namespace Maimai.VoiceInputIme.Tests;

public sealed class KeySettingsTests
{
    private sealed class Listener : IDisposable
    {
        internal bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void DuplicateF13IsRejectedBeforeRegistration()
    {
        var bindings = new KeyBindings(_ => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException());
        Assert.NotNull(bindings.Apply(new(KeySettings.F13Id, ExtraKey.FnAsF13)));
        Assert.False(bindings.Current.Uses(0));
    }

    [Fact]
    public void F13CanMoveBetweenThePrimaryAndSecondarySlot()
    {
        HashSet<int> registered = [];
        var bindings = new KeyBindings(registered.Add, id => Assert.True(registered.Remove(id)), _ => null);
        Assert.Null(bindings.Apply(new(1, ExtraKey.FnAsF13)));
        Assert.Equal(2, registered.Count);
        Assert.Null(bindings.Apply(new(KeySettings.F13Id, ExtraKey.None)));
        Assert.Equal(KeySettings.F13Id, Assert.Single(registered));
        Assert.Null(bindings.Apply(new(2, ExtraKey.FnAsF13)));
        Assert.True(bindings.Current.Uses(2));
        Assert.True(bindings.Current.Uses(KeySettings.F13Id));
        bindings.Release();
        Assert.Empty(registered);
    }

    [Fact]
    public void FailedRegistrationOrWriteLeavesTheOriginalKeysWorking()
    {
        HashSet<int> registered = [];
        var ctrl = new Listener();
        var alt = new Listener();
        var bindings = new KeyBindings(id => id != KeySettings.F13Id && registered.Add(id),
            id => Assert.True(registered.Remove(id)), keys => keys.Single == Keys.RMenu ? alt : ctrl);
        Assert.Null(bindings.Apply(KeySettings.Default));
        Assert.NotNull(bindings.Apply(new(2, ExtraKey.FnAsF13)));
        Assert.NotNull(bindings.Apply(new(2, ExtraKey.RightAlt), _ => false));
        Assert.True(alt.Disposed);
        Assert.False(ctrl.Disposed);
        Assert.Equal(1, Assert.Single(registered));
        Assert.Equal(KeySettings.Default, bindings.Current);
        bindings.Release();
        Assert.True(ctrl.Disposed);
    }

    [Fact]
    public void HookFailureReleasesOnlyNewRegistrations()
    {
        HashSet<int> registered = [];
        var bindings = new KeyBindings(registered.Add, id => registered.Remove(id), _ => null);
        Assert.Null(bindings.Apply(KeySettings.Demo));
        Assert.NotNull(bindings.Apply(new(2, ExtraKey.RightAlt)));
        Assert.Equal(1, Assert.Single(registered));
    }

    [Fact]
    public void MainDisplayPrefersTheSingleKeyAndUsesTheBackupIfAbsent()
    {
        Assert.Equal("右Ctrl", KeySettings.Default.IdleLabel);
        Assert.Equal("Ctrl + Alt + J", KeySettings.Default.BackupName);
        Assert.Equal("右Fn", new KeySettings(1, ExtraKey.FnAsF13).IdleLabel);
        Assert.Equal("右Alt", new KeySettings(2, ExtraKey.RightAlt).IdleLabel);
        Assert.Equal("F13", new KeySettings(3, ExtraKey.None).IdleLabel);
        Assert.Equal("Copilot", new KeySettings(4, ExtraKey.Copilot).IdleLabel);
        Assert.Equal("Copilot", new KeySettings(4, ExtraKey.CopilotWinC).IdleLabel);
        Assert.Equal("Caps", new KeySettings(4, ExtraKey.CapsLock).IdleLabel);
        Assert.Equal("Win + H", new KeySettings(4, ExtraKey.None).IdleLabel);
        Assert.Equal("押して話す", new KeySettings(0, ExtraKey.None).IdleLabel);
    }

    [Fact]
    public void WindowsHookIsTransactionalAndReleasedWhenNoLongerSelected()
    {
        HashSet<int> registered = [];
        var listeners = new List<(HookKeys Keys, Listener Listener)>();
        var bindings = new KeyBindings(registered.Add, id => Assert.True(registered.Remove(id)), keys =>
        {
            var listener = new Listener();
            listeners.Add((keys, listener));
            return listener;
        });
        Assert.Null(bindings.Apply(new(1, ExtraKey.Copilot)));
        Assert.Equal(1, Assert.Single(registered));
        Assert.Equal(new HookKeys(Keys.F23, false), Assert.Single(listeners).Keys);
        Assert.NotNull(bindings.Apply(new(4, ExtraKey.CapsLock), _ => false));
        Assert.False(listeners[0].Listener.Disposed);
        Assert.True(listeners[1].Listener.Disposed);
        Assert.Equal(1, Assert.Single(registered));
        Assert.Null(bindings.Apply(new(4, ExtraKey.Copilot)));
        Assert.Empty(registered);
        Assert.True(listeners[0].Listener.Disposed);
        Assert.Equal(new HookKeys(Keys.F23, true), listeners[2].Keys);
        Assert.Null(bindings.Apply(new(4, ExtraKey.None)));
        Assert.True(listeners[2].Listener.Disposed);
        Assert.Equal(new HookKeys(Keys.None, true), listeners[3].Keys);
        Assert.Null(bindings.Apply(new(4, ExtraKey.FnAsF13)));
        Assert.Equal(KeySettings.F13Id, Assert.Single(registered));
        Assert.False(listeners[3].Listener.Disposed);
        Assert.Null(bindings.Apply(new(2, ExtraKey.None)));
        Assert.True(listeners[3].Listener.Disposed);
        Assert.Equal(2, Assert.Single(registered));
        bindings.Release();
        Assert.Empty(registered);
    }

    [Fact]
    public void StartupKeepsTheWorkingKeyWhenTheOtherIsUnavailable()
    {
        var listener = new Listener();
        var withoutBackup = new KeyBindings(_ => false, _ => throw new InvalidOperationException(), _ => listener);
        Assert.NotNull(withoutBackup.Initialize(new(1, ExtraKey.CapsLock)));
        Assert.Equal("Caps", withoutBackup.Current.IdleLabel);
        Assert.False(withoutBackup.Current.Uses(1));
        Assert.False(listener.Disposed);
        withoutBackup.Release();
        Assert.True(listener.Disposed);

        HashSet<int> registered = [];
        var withoutSingle = new KeyBindings(registered.Add, id => registered.Remove(id), _ => null);
        Assert.NotNull(withoutSingle.Initialize(new(2, ExtraKey.Copilot)));
        Assert.Equal("Ctrl + Alt + K", withoutSingle.Current.IdleLabel);
        Assert.Equal(2, Assert.Single(registered));
        withoutSingle.Release();
        Assert.Empty(registered);
    }

    [Fact]
    public void NewChoicesRoundTripWithoutChangingOlderIds()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Maimai-SettingsTest-" + Guid.NewGuid().ToString("N"));
        var store = new KeySettingsStore(dir);
        var file = Path.Combine(dir, "Maimai-Keys.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(file, """{"ShortcutId":2,"Extra":3}""");
            Assert.Equal(new KeySettings(2, ExtraKey.FnAsF13), store.Load());
            Assert.True(store.Load().InsertOnPause);
            var stopOnly = store.Load() with { InsertOnPause = false };
            Assert.True(store.Save(stopOnly));
            Assert.Equal(stopOnly, new KeySettingsStore(dir).Load());
            foreach (var extra in new[] { ExtraKey.Copilot, ExtraKey.CopilotWinC, ExtraKey.CapsLock, ExtraKey.None })
            {
                var selected = new KeySettings(4, extra);
                Assert.True(store.Save(selected));
                Assert.Equal(selected, new KeySettingsStore(dir).Load());
            }
            Assert.False(store.Save(new(0, ExtraKey.CapsLock)));
            Assert.False(store.Save(new(4, (ExtraKey)999)));
            Assert.Equal(new KeySettings(4, ExtraKey.None), store.Load());
        }
        finally
        {
            File.Delete(file);
            File.Delete(file + ".tmp");
            Directory.Delete(dir);
        }
    }

    [Fact]
    public void LegacyJsonIsReadOnlyWhenUnambiguousAndNewSettingsTakePriority()
    {
        var dir = Directory.CreateTempSubdirectory("Maimai-SettingsTest-").FullName;
        var first = Path.Combine(dir, "Old-Keys.json");
        var other = Path.Combine(dir, "Alt-Keys.json");
        var current = Path.Combine(dir, "Maimai-Keys.json");
        try
        {
            var store = new KeySettingsStore(dir);
            File.WriteAllText(first, """{"ShortcutId":2,"Extra":3,"InsertOnPause":false}""");
            Assert.Equal(new KeySettings(2, ExtraKey.FnAsF13) { InsertOnPause = false }, store.Load());
            File.Copy(first, other);
            Assert.Equal(KeySettings.Demo, store.Load());
            Assert.True(store.Save(KeySettings.Default));
            Assert.True(File.Exists(current));
            Assert.Equal(KeySettings.Default, store.Load());
            Assert.Equal(File.ReadAllText(first), File.ReadAllText(other));
        }
        finally
        {
            File.Delete(first);
            File.Delete(other);
            File.Delete(current);
            File.Delete(current + ".tmp");
            Directory.Delete(dir);
        }
    }

    [Fact]
    public void LegacyChoiceIsPreservedUntilThePairIsSaved()
    {
        // 自動試験は利用者の設定を読まず、再利用テスト出力内だけで完結させる。
        var dir = Path.Combine(AppContext.BaseDirectory, "Maimai-SettingsTest-" + Guid.NewGuid().ToString("N"));
        var store = new KeySettingsStore(dir);
        Assert.Equal(KeySettings.Default, store.Load());
        Directory.CreateDirectory(dir);
        var old = Path.Combine(dir, "Old-ExtraKey.txt");
        var current = Path.Combine(dir, "Maimai-Keys.json");
        try
        {
            File.WriteAllText(old, "RightAlt");
            Assert.Equal(new KeySettings(1, ExtraKey.RightAlt), store.Load());
            var saved = new KeySettings(2, ExtraKey.None);
            Assert.True(store.Save(saved));
            Assert.Equal(saved, new KeySettingsStore(dir).Load());
            Assert.Equal("RightAlt", File.ReadAllText(old));
            File.WriteAllText(current, "{");
            Assert.Equal(ExtraKey.None, store.Load().Extra);
        }
        finally
        {
            File.Delete(old);
            File.Delete(current);
            File.Delete(current + ".tmp");
            Directory.Delete(dir);
        }
    }
}
