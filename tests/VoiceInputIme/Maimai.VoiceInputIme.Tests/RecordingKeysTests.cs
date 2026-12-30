namespace Maimai.VoiceInputIme.Tests;

/// <summary>仮想キーの列を直接渡す。実際のキーボード操作、マイク起動、Windows への入力は行わない。</summary>
public sealed class RecordingKeysTests
{
    private const HeldModifiers Win = HeldModifiers.Win;
    private const HeldModifiers Copilot = Win | HeldModifiers.Shift;

    [Theory]
    [InlineData(1, Keys.RControlKey, false)]
    [InlineData(2, Keys.RMenu, true)]
    [InlineData(5, Keys.CapsLock, true)]
    public void UnmodifiedTapFiresOnlyOnceOnRelease(int id, Keys key, bool consume)
    {
        var recorder = new RecordingKeys(new KeySettings(1, (ExtraKey)id).Hook, () => HeldModifiers.None);
        Assert.Equal(default, recorder.Observe(key, 0, true, false));
        Assert.Equal(new KeyAction(consume), recorder.Observe(key, 0, false, false));
        Assert.Equal(new KeyAction(consume), recorder.Observe(key, 0, false, false));
        Assert.Equal(new KeyAction(consume, Toggle: true), recorder.Observe(key, 0, true, false));
        Assert.Equal(default, recorder.Observe(key, 0, true, false));
    }

    [Fact]
    public void JapaneseCapsUsesThePhysicalEisuPositionAndLeavesShiftCapsAndKanaAlone()
    {
        HeldModifiers held = 0;
        var recorder = new RecordingKeys(new KeySettings(1, ExtraKey.CapsLock).Hook, () => held);
        Assert.True(recorder.Observe((Keys)0xf0, 0x3a, false, false).Consume);
        Assert.Equal(new KeyAction(true, true), recorder.Observe((Keys)0xf2, 0x3a, true, false));
        Assert.True(recorder.Observe((Keys)0xf2, 0x3a, false, false).Consume);
        Assert.Equal(new KeyAction(true, true), recorder.Observe(Keys.CapsLock, 0x3a, true, false));
        foreach (var key in new[] { Keys.KanaMode, (Keys)0xf0, (Keys)0xf2, Keys.LControlKey })
        {
            Assert.Equal(default, recorder.Observe(key, 0x70, false, false));
            Assert.Equal(default, recorder.Observe(key, 0x70, true, false));
        }
        held = HeldModifiers.Shift;
        Assert.Equal(default, recorder.Observe(Keys.CapsLock, 0x3a, false, false));
        held = 0;
        Assert.Equal(default, recorder.Observe(Keys.CapsLock, 0x3a, false, false));
        Assert.Equal(default, recorder.Observe(Keys.CapsLock, 0x3a, true, false));
    }

    [Fact]
    public void ExistingCtrlShortcutsAndAltGrDoNotToggleTheMicrophone()
    {
        var ctrl = new RecordingKeys(KeySettings.Default.Hook, () => 0);
        Assert.Equal(default, ctrl.Observe(Keys.RControlKey, 0, false, false));
        Assert.Equal(default, ctrl.Observe(Keys.C, 0, false, false));
        Assert.Equal(default, ctrl.Observe(Keys.C, 0, true, false));
        Assert.Equal(default, ctrl.Observe(Keys.RControlKey, 0, true, false));
        var alt = new RecordingKeys(new KeySettings(1, ExtraKey.RightAlt).Hook, () => HeldModifiers.Ctrl);
        Assert.Equal(default, alt.Observe(Keys.RMenu, 0, false, false));
        Assert.Equal(default, alt.Observe(Keys.RMenu, 0, true, false));
    }

    [Theory]
    [InlineData(Keys.H, 8)]
    [InlineData(Keys.F23, 12)]
    public void WindowsChordsMatchOnlyExactModifiersAndDoNotRepeat(Keys key, int expected)
    {
        var active = new KeySettings(KeySettings.WinHId, ExtraKey.Copilot);
        for (var bits = 0; bits < 16; bits++)
        {
            var held = (HeldModifiers)bits;
            var recorder = new RecordingKeys(active.Hook, () => held);
            bool match = bits == expected;
            Assert.Equal(new KeyAction(match, MaskWin: match), recorder.Observe(key, 0, false, false));
            Assert.Equal(new KeyAction(match), recorder.Observe(key, 0, false, false));
            held = 0;
            Assert.Equal(default, recorder.Observe(Keys.LShiftKey, 0, true, false));
            Assert.Equal(default, recorder.Observe(Keys.RWin, 0, true, false));
            Assert.Equal(new KeyAction(match), recorder.Observe(key, 0, false, false));
            Assert.Equal(new KeyAction(match, Toggle: match), recorder.Observe(key, 0, true, false));
            Assert.Equal(default, recorder.Observe(key, 0, true, false));
        }
    }

    [Fact]
    public void SelectingOneWindowsKeyDoesNotClaimTheOther()
    {
        var primary = new RecordingKeys(new KeySettings(1, ExtraKey.Copilot).Hook, () => Win);
        var backup = new RecordingKeys(new KeySettings(KeySettings.WinHId, ExtraKey.None).Hook, () => Copilot);
        var standard = new RecordingKeys(KeySettings.Default.Hook, () => 0);
        foreach (bool up in new[] { false, true })
        {
            Assert.Equal(default, primary.Observe(Keys.H, 0, up, false));
            Assert.Equal(default, backup.Observe(Keys.F23, 0, up, false));
            Assert.Equal(default, standard.Observe(Keys.CapsLock, 0x3a, up, false));
        }
    }

    [Fact]
    public void AlternateCopilotModeClaimsWinCOnlyAndLeavesCopyAlone()
    {
        var held = Win;
        var standard = new RecordingKeys(new KeySettings(4, ExtraKey.Copilot).Hook, () => held);
        var alternate = new RecordingKeys(new KeySettings(4, ExtraKey.CopilotWinC).Hook, () => held);
        foreach (bool up in new[] { false, true }) Assert.Equal(default, standard.Observe(Keys.C, 0, up, false));
        Assert.Equal(new KeyAction(true, MaskWin: true), alternate.Observe(Keys.C, 0, false, false));
        Assert.Equal(new KeyAction(true, true), alternate.Observe(Keys.C, 0, true, false));
        held = Copilot;
        foreach (bool up in new[] { false, true }) Assert.Equal(default, alternate.Observe(Keys.F23, 0, up, false));
        foreach (var other in new[] { HeldModifiers.None, HeldModifiers.Ctrl, Copilot, Win | HeldModifiers.Alt })
        {
            held = other;
            Assert.Equal(default, alternate.Observe(Keys.C, 0, false, false));
            Assert.Equal(default, alternate.Observe(Keys.C, 0, true, false));
        }
        held = Win;
        Assert.True(alternate.Observe(Keys.H, 0, false, false).Consume);
        Assert.True(alternate.Observe(Keys.H, 0, true, false).Toggle);
    }

    [Fact]
    public void CopilotAndWinHShareAListenerAndWorkIndependently()
    {
        var held = Copilot;
        var recorder = new RecordingKeys(new KeySettings(KeySettings.WinHId, ExtraKey.Copilot).Hook, () => held);
        Assert.True(recorder.Observe(Keys.F23, 0, false, false).MaskWin);
        Assert.Equal(default, recorder.Observe((Keys)0xff, 0, true, true));
        Assert.True(recorder.Observe(Keys.F23, 0, true, false).Toggle);
        held = Win;
        Assert.True(recorder.Observe(Keys.H, 0, false, false).MaskWin);
        Assert.True(recorder.Observe(Keys.H, 0, true, false).Toggle);
    }

    [Fact]
    public void UnrelatedKeysCancelATapAndSyntheticInputNeverStartsRecording()
    {
        var recorder = new RecordingKeys(new KeySettings(KeySettings.WinHId, ExtraKey.CapsLock).Hook, () => 0);
        Assert.True(recorder.Observe(Keys.CapsLock, 0x3a, false, false).Consume);
        Assert.Equal(default, recorder.Observe(Keys.A, 0, false, false));
        Assert.Equal(new KeyAction(true), recorder.Observe(Keys.CapsLock, 0x3a, true, false));
        foreach (var key in new[] { Keys.CapsLock, Keys.F23, Keys.H, Keys.RControlKey })
        {
            var injected = new RecordingKeys(new HookKeys(key == Keys.H ? Keys.None : key, true),
                () => key == Keys.F23 ? Copilot : key == Keys.H ? Win : 0);
            Assert.Equal(default, injected.Observe(key, 0, false, true));
            Assert.Equal(default, injected.Observe(key, 0, true, true));
        }
    }
}
