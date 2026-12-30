using System.Drawing;
using System.Drawing.Imaging;

namespace Maimai.VoiceInputIme.Tests;

public sealed class CapsuleTests
{
    private const string Words = "明日の会議は午後二時から始めます。資料を先に送ってください";

    private static readonly CapsuleState[] States =
    [
        new(Phase.Busy, "準備中"),
        new(Phase.Idle, "Ctrl + Alt + J"),
        new(Phase.Idle, "テスト　Ctrl + Alt + J"),
        new(Phase.Listening, "", Words, "0:12", Cancel: true),
        new(Phase.Listening, "入力先が変わりました", Words, "残り10", Cancel: true, Hurry: true),
        new(Phase.Finishing, "確定中（履歴に残します）", Words, Cancel: true),
        new(Phase.Finishing, "文字を確定中", Cancel: true),
        new(Phase.Done, "入力しました"),
        new(Phase.Done, "入力しました　Enter で確定"),
        new(Phase.Listening, "履歴に残します", Words, "0:12", Cancel: true),
        new(Phase.Notice, "声が聞き取れませんでした", "文字は入力していません。もう一度開始して話してください。"),
        new(Phase.Notice, "使用中のキーです", "Ctrl + Alt + J は他のアプリが使っています。右クリックで別のキーを選べます。"),
        new(Phase.Notice, "履歴に残しました", Words, Copy: true),
        new(Phase.Notice, "入力欄をご確認ください", Words, Copy: true),
        new(Phase.Notice, "コピーできませんでした", Words, Copy: true),
        new(Phase.Listening, "入力しました", Words, "0:18", Cancel: true),
        new(Phase.Listening, "Codex に入力します", Words, "0:01", Cancel: true),
        new(Phase.Listening, "ChatGPT に入力します", Words, "0:01", Cancel: true),
        new(Phase.Listening, "ChatGPT / Codex に入力", Words, "0:01", Cancel: true),
        new(Phase.Listening, "区切り待ち", Words, "0:05", Cancel: true),
        new(Phase.Listening, "入力を確認中", Words, "0:06", Cancel: true),
        new(Phase.Listening, "Claude に入力します", Words, "0:01", Cancel: true),
        new(Phase.Listening, "Copilot に入力します", Words, "0:01", Cancel: true),
        new(Phase.Listening, "Chrome に入力します", Words, "0:01", Cancel: true),
        new(Phase.Listening, "Edge に入力します", Words, "0:01", Cancel: true),
        new(Phase.Listening, "入力欄をご確認ください", Words, "残り10", Cancel: true),
        new(Phase.Notice, "残りを履歴に残しました", Words, Copy: true),
        new(Phase.Notice, "確定分を履歴に残しました", Words, Copy: true),
        new(Phase.Idle, "入力済みの文は残しました"),
        new(Phase.Idle, KeySettings.Default.IdleLabel),
        new(Phase.Idle, new KeySettings(4, ExtraKey.Copilot).IdleLabel),
        new(Phase.Idle, new KeySettings(4, ExtraKey.CapsLock).IdleLabel),
        new(Phase.Idle, new KeySettings(4, ExtraKey.None).IdleLabel)
    ];

    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void ExpandedCapsuleFitsWithoutLosingTheDraggedPosition(float scale)
    {
        var area = new Rectangle(-1920, -240, 1920, 1040);
        Rectangle Place(CapsuleState state, Point anchor)
        {
            var visible = Capsule.VisibleBounds(state, scale);
            visible.Offset(Capsule.Fit(anchor, area, state, scale));
            Assert.True(area.Contains(visible));
            return visible;
        }

        var idle = States[1];
        var corner = Place(idle, new(area.Right, area.Bottom));
        Assert.Equal(area.Right, corner.Right);
        Assert.Equal(area.Bottom, corner.Bottom);
        var expanded = Place(States[3], corner.Location);
        Assert.Equal(area.Right, expanded.Right);
        Assert.Equal(area.Bottom, expanded.Bottom);
        Assert.True(expanded.Left < corner.Left);
        Assert.Equal(corner, Place(idle, corner.Location));

        foreach (var state in States)
        {
            Assert.Equal(area.Location, Place(state, area.Location).Location);
            Assert.Equal(-1000, Place(state, new(-1000, 200)).Left);
            Assert.Equal(area.Right, Place(state, new(area.Right - 1, area.Top)).Right);
        }
        var near = new Point(corner.Left - 15, 100);
        Assert.Equal(area.Right, Place(States[3], near).Right);
        Assert.Equal(near, Place(idle, near).Location);
    }

    [Fact]
    public void LabelsAndHelpFitAndButtonsDoNotOverlap()
    {
        foreach (var s in States)
        {
            Assert.True(Capsule.LabelWidth(s) <= Capsule.LabelRoom(s) + .5f, $"{s.Label}: {Capsule.LabelWidth(s)} > {Capsule.LabelRoom(s)}");
            Assert.Equal(s.Detail, Capsule.Tail(s.Detail));
            var main = Capsule.Bounds(s, Part.Main);
            Assert.False(main.IntersectsWith(Capsule.Bounds(s, Part.Cancel)));
            Assert.False(main.IntersectsWith(Capsule.Bounds(s, Part.Copy)));
        }
    }

    [Fact]
    public void MainButtonNeverMovesAndHiddenButtonsCannotBeHit()
    {
        var center = new PointF(Capsule.Margin + 26, Capsule.WindowHeight - Capsule.Margin - 26);
        foreach (var s in States)
        {
            Assert.Equal(Part.Main, Capsule.Hit(s, center));
            for (int x = 0; x < Capsule.WindowWidth; x += 4)
            {
                var part = Capsule.Hit(s, new(x, center.Y));
                Assert.False(part == Part.Cancel && !s.Cancel);
                Assert.False(part == Part.Copy && !s.Copy);
            }
        }
        Assert.Equal(Part.None, Capsule.Hit(States[1], new(300, center.Y)));
        Assert.Equal(Part.None, Capsule.Hit(States[1], new(100, 50)));
    }

    [Fact]
    public void LongPreviewKeepsTheNewestWords()
    {
        string text = string.Concat(Enumerable.Repeat(Words, 8)) + "ここが最後";
        string shown = Capsule.Tail(text);
        Assert.StartsWith("…", shown);
        Assert.EndsWith("ここが最後", shown);
        Assert.InRange(shown.Length, 25, 60);
        Assert.Equal("", Capsule.Tail(""));
    }

    /// <summary>Maimai_IME_DESIGN_OUT を指定すると、実際の描画をPNGで見比べられる。</summary>
    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void EveryStateDrawsWithATransparentCorner(float scale)
    {
        var wave = Enumerable.Range(0, Capsule.Bars).Select(i => (float)Math.Abs(Math.Sin(i * .7) * Math.Cos(i * .23))).ToArray();
        const int columns = 3;
        int w = (int)Math.Round(Capsule.WindowWidth * scale), h = (int)Math.Round(Capsule.WindowHeight * scale);
        using var sheet = new Bitmap(w * columns, h * ((States.Length + columns - 1) / columns));
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.White);
            for (int i = 0; i < States.Length; i++)
            {
                using var image = Capsule.Draw(States[i], wave, 270, Part.None, scale);
                Assert.Equal(0, image.GetPixel(0, 0).A);
                Assert.Equal(255, image.GetPixel((int)((Capsule.Margin + 26) * scale), (int)((Capsule.WindowHeight - Capsule.Margin - 4) * scale)).A);
                // 待機中はキー名で幅が変わる。シート上でもカプセルを横に引き伸ばさない。
                g.DrawImageUnscaled(image, i % columns * w, i / columns * h);
            }
        }
        if (Environment.GetEnvironmentVariable("Maimai_IME_DESIGN_OUT") is { Length: > 0 } folder)
            sheet.Save(Path.Combine(folder, $"capsule-{scale * 100:0}.png"), ImageFormat.Png);
    }
}
