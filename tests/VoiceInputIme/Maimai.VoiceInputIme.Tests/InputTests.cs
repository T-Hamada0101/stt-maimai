namespace Maimai.VoiceInputIme.Tests;

public sealed class InputTests
{
    private static EditorTarget Position(Field field, string left = "", string right = "") =>
        new(new(10, field == Field.Grid ? 11 : 12, 333, 5, 1041, field), 1,
            left.Length, left.Length + right.Length, 4, 27, left, right);

    [Fact]
    public void NoteSelectionRequiresExactlyOnePosition()
    {
        Assert.Equal((1, 2), EditorTarget.Selection(0x00010001, 2));
        Assert.Equal((0, 0), EditorTarget.Selection(0, 0));
        Assert.Null(EditorTarget.Selection(0x00020001, 2));
        Assert.Null(EditorTarget.Selection(0x00030003, 2));
        Assert.Null(EditorTarget.Selection(uint.MaxValue, 100000));
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("  +42")]
    [InlineData("-123")]
    [InlineData("@SUM(B1:B3)")]
    [InlineData("　＝関数")]
    [InlineData("－１")]
    [InlineData("＠名前")]
    [InlineData("＋電話")]
    [InlineData("'引用")]
    [InlineData("{数式}")]
    public void NeverStartsAnExcelFormula(string text)
    {
        Assert.False(Position(Field.Grid).Allows(text));
        Assert.False(Position(Field.CellEditor, " ", "b").Allows(text));
        Assert.True(Position(Field.Notepad).Allows(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("　 ")]
    [InlineData("改行\r\n次")]
    [InlineData("\0")]
    [InlineData("列\t移動")]
    [InlineData("次\u2028行")]
    [InlineData("\u001b")]
    public void NoEmptyStringsOrCommands(string text)
    {
        foreach (var field in Enum.GetValues<Field>()) Assert.False(Position(field).Allows(text));
    }

    [Fact]
    public void InCellInsertionChecksWholeTextAndLimit()
    {
        var edit = Position(Field.CellEditor, "a", "b");
        Assert.True(edit.Allows("音声入力テスト"));
        Assert.True(edit.Allows(new string('声', 1022)));
        Assert.False(edit.Allows(new string('声', 1023)));
        Assert.False(Position(Field.CellEditor, "＝", "b").Allows("声"));
        Assert.True(Position(Field.Notepad).Allows(new string('声', 1024)));
        Assert.False(Position(Field.Notepad).Allows(new string('声', 1025)));
    }

    [Fact]
    public void ExcelOnlyReportsVerifiedOutputWithBothSidesAndMatchingWindow()
    {
        var original = Position(Field.CellEditor, "a", "b");
        var read = Position(Field.CellEditor, "aテスト", "b");
        Assert.True(original.MatchesWrittenText(read, "テスト"));
        Assert.False(original.MatchesWrittenText(null, "テスト"));
        Assert.False(original.MatchesWrittenText(read with { Before = "aてすと" }, "テスト"));
        Assert.False(original.MatchesWrittenText(read with { After = "" }, "テスト"));
        Assert.False(original.MatchesWrittenText(read with { Focus = read.Focus with { Window = 900 } }, "テスト"));
        Assert.False(original.MatchesWrittenText(read with { Ime = 0 }, "テスト"));
        Assert.False(original.MatchesWrittenText(read with { Focus = read.Focus with { Edit = 55 } }, "テスト"));
    }

    [Fact]
    public void EmptyCellCanChangeToEditorWithinSameWorkbook()
    {
        var grid = Position(Field.Grid) with { Sheet = "A" };
        var read = Position(Field.CellEditor, "会議");
        Assert.True(grid.MatchesWrittenText(read, "会議"));
        Assert.False(grid.MatchesWrittenText(read with { Focus = read.Focus with { Pid = 4 } }, "会議"));
        Assert.NotEqual(grid, grid with { Sheet = "B" });
        Assert.NotEqual(grid, grid with { X = 55 });
    }

    [Fact]
    public async Task MovedOrInvalidDoesNotEnterWritePhase()
    {
        var original = Position(Field.Grid);
        int attempts = 0;
        Assert.Equal(new WriteResult(Delivery.Held), await TargetCheck.FinishAsync(original, "保留", () => true, () => attempts++, default));
        Assert.Equal(new WriteResult(Delivery.Held), await TargetCheck.FinishAsync(original, "=1", () => false, () => attempts++, default));
        Assert.Equal(0, attempts);
    }

    [Fact]
    public async Task ExplicitCancelAlwaysWinsBeforeAnyWindowAccess()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        int attempts = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TargetCheck.FinishAsync(
            Position(Field.Notepad), "話し終えた内容", () => false, () => attempts++, cancel.Token));
        Assert.Equal(0, attempts);
    }

    [Fact]
    public void WindowsVoiceShortcutIsOptInAndHandledOutsideRegisterHotKey()
    {
        Assert.Equal(Keys.J, Shortcut.Choices[0].Key);
        Assert.Equal(3u, Shortcut.Choices[0].Modifiers);
        Assert.Contains(Shortcut.Choices, c => c.Modifiers == 0 && c.Key == Keys.F13);
        Assert.DoesNotContain(Shortcut.Choices, c => c.Key == Keys.KanaMode);
        Assert.Equal(8u, Assert.Single(Shortcut.Choices, c => c.Key == Keys.H).Modifiers);
        Assert.False(KeySettings.Default.Hook.WinH);
        var winH = new KeySettings(KeySettings.WinHId, ExtraKey.None);
        Assert.True(winH.Hook.WinH);
        Assert.False(winH.Uses(KeySettings.WinHId));
    }
}
