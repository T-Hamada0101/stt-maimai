using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace Maimai.VoiceInputIme;

internal enum Phase { Busy, Idle, Listening, Finishing, Done, Notice }
internal enum Part { None, Body, Main, Cancel, Copy }

/// <summary>表示する内容だけを持つ。録音や入力先の判断はVoicePanelに置く。</summary>
/// <param name="Label">バーの1行。空なら録音の波形を出す。</param>
/// <param name="Detail">上の吹き出し。空なら吹き出しを出さない。</param>
internal sealed record CapsuleState(Phase Phase, string Label, string Detail = "", string Time = "",
    bool Cancel = false, bool Copy = false, bool Hurry = false);

/// <summary>
/// A案「カプセル」の描画と当たり判定。図は docs/desktop/voice-input-ime/design/voice-ime-a-capsule.svg。
/// 丸ボタンはバーの左端に固定し、画面端で収まらないときだけ窓の位置を補正する。
/// Regionで切り抜くと縁がぎざぎざになるため、透過画像を作って窓全体に反映する。
/// </summary>
internal static class Capsule
{
    internal const int Margin = 20, FullWidth = 340, BarHeight = 52, BubbleHeight = 66, Bars = 31;
    internal const int WindowWidth = FullWidth + Margin * 2;
    internal const int WindowHeight = BubbleHeight + 8 + BarHeight + Margin * 2;
    private const int BarTop = Margin + BubbleHeight + 8;
    private static readonly Color Ink = Color.FromArgb(19, 33, 31);
    private static readonly Color Soft = Color.FromArgb(201, 216, 212);
    private static readonly Color Mint = Color.FromArgb(44, 196, 170);
    private static readonly Color Coral = Color.FromArgb(255, 111, 97);
    private static readonly Color Amber = Color.FromArgb(244, 190, 85);
    private static readonly Font Strong = new("Yu Gothic UI", 14, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly Font Plain = new("Yu Gothic UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
    private static readonly Font Words = new("Yu Gothic UI", 15, FontStyle.Regular, GraphicsUnit.Pixel);
    private static readonly StringFormat Line = new(StringFormat.GenericTypographic)
    {
        FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter,
        LineAlignment = StringAlignment.Center
    };
    private static readonly StringFormat Middle = new(Line) { Alignment = StringAlignment.Center };
    private static readonly StringFormat Wrap = new(StringFormat.GenericTypographic)
    {
        FormatFlags = StringFormatFlags.LineLimit, Trimming = StringTrimming.EllipsisCharacter,
        LineAlignment = StringAlignment.Center
    };
    // 文字幅の計測専用。描画先がなくても当たり判定と幅を同じ計算で決める。
    private static readonly Bitmap Scratch = new(1, 1);
    private static readonly Graphics Ruler = Graphics.FromImage(Scratch);

    private static Font LabelFont(CapsuleState s) => s.Phase == Phase.Idle ? Plain : Strong;

    internal static float LabelWidth(CapsuleState s) => Ruler.MeasureString(s.Label, LabelFont(s), 2000, Line).Width;

    private static float Reserved(CapsuleState s) =>
        (s.Copy ? 98 : s.Cancel ? 44 : 20) + (s.Time.Length > 0 ? 54 : 0);

    internal static float BarWidth(CapsuleState s) => s.Phase == Phase.Listening || s.Detail.Length > 0 ? FullWidth :
        Math.Min(FullWidth, (float)Math.Ceiling(56 + LabelWidth(s) + 2 + Reserved(s)));

    // 影と透明部分を除く。描画と同じ座標を両端で丸め、125%表示でも端を合わせる。
    internal static Rectangle VisibleBounds(CapsuleState s, float scale)
    {
        int Px(float value) => (int)Math.Round(value * scale);
        return Rectangle.FromLTRB(Px(Margin), Px(s.Detail.Length == 0 ? BarTop : Margin),
            Px(Margin + BarWidth(s)), Px(BarTop + BarHeight));
    }

    internal static Point BarOrigin(float scale) =>
        new((int)Math.Round(Margin * scale), (int)Math.Round(BarTop * scale));

    /// <summary>バー左上の希望位置を維持し、はみ出す分だけ窓を内側へずらす。</summary>
    internal static Point Fit(Point anchor, Rectangle area, CapsuleState s, float scale)
    {
        var origin = BarOrigin(scale);
        var body = VisibleBounds(s, scale);
        int left = area.Left - body.Left, top = area.Top - body.Top;
        return new(Math.Clamp(anchor.X - origin.X, left, Math.Max(left, area.Right - body.Right)),
            Math.Clamp(anchor.Y - origin.Y, top, Math.Max(top, area.Bottom - body.Bottom)));
    }

    internal static float LabelRoom(CapsuleState s) => BarWidth(s) - 56 - Reserved(s);

    /// <summary>96dpiの座標で、押せる場所を返す。</summary>
    internal static RectangleF Bounds(CapsuleState s, Part part)
    {
        float right = Margin + BarWidth(s);
        return part switch
        {
            Part.Main => new(Margin + 4, BarTop + 4, 44, 44),
            Part.Cancel when s.Cancel => new(right - 48, BarTop + 6, 40, 40),
            Part.Copy when s.Copy => new(right - 90, BarTop + 8, 82, 36),
            Part.Body => new(Margin, BarTop, right - Margin, BarHeight),
            _ => RectangleF.Empty
        };
    }

    internal static Part Hit(CapsuleState s, PointF p)
    {
        foreach (var part in new[] { Part.Main, Part.Cancel, Part.Copy, Part.Body })
            if (Bounds(s, part).Contains(p)) return part;
        return s.Detail.Length > 0 && new RectangleF(Margin, Margin, FullWidth, BubbleHeight).Contains(p) ? Part.Body : Part.None;
    }

    /// <summary>話している途中は新しい側の2行を残す。固定の文字数で切ると、字幅によって末尾が隠れる。</summary>
    internal static string Tail(string text)
    {
        if (Fits(text)) return text;
        int from = Math.Max(1, text.Length - 80);
        while (from < text.Length && !Fits("…" + text[from..])) from++;
        if (from < text.Length && char.IsLowSurrogate(text[from])) from++;
        return "…" + text[from..];

        // 描画と同じ枠で、全文字が収まるかを数える。
        static bool Fits(string value)
        {
            Ruler.MeasureString(value, Words, new SizeF(FullWidth - 44, BubbleHeight - 16), Wrap, out int shown, out _);
            return shown >= value.Length;
        }
    }

    internal static Bitmap Draw(CapsuleState s, ReadOnlySpan<float> wave, float turn, Part hover, float scale)
    {
        var image = new Bitmap((int)Math.Round((BarWidth(s) + 2 * Margin) * scale), (int)Math.Round(WindowHeight * scale), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(image);
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        // 透過画像ではClearTypeの縁に色が残る。
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using var white = new SolidBrush(Color.White);
        using var soft = new SolidBrush(Soft);

        if (s.Detail.Length > 0)
        {
            Surface(g, new(Margin, Margin, FullWidth, BubbleHeight), 18);
            g.DrawString(s.Detail, Words, white, new RectangleF(Margin + 22, Margin + 8, FullWidth - 44, BubbleHeight - 16), Wrap);
        }
        float width = BarWidth(s), middle = BarTop + BarHeight / 2f, x = Margin + 26;
        Surface(g, new(Margin, BarTop, width, BarHeight), BarHeight / 2f);

        DrawMain(g, s.Phase, x, middle, turn, hover == Part.Main);

        if (s.Label.Length > 0)
            g.DrawString(s.Label, LabelFont(s), s.Phase == Phase.Idle ? soft : white,
                new RectangleF(Margin + 56, BarTop, LabelRoom(s), BarHeight), Line);
        else
        {
            using var bar = Round(Coral, 3);
            for (int i = 0; i < Math.Min(Bars, wave.Length); i++)
            {
                float h = 1 + Math.Clamp(wave[i], 0, 1) * 14;
                g.DrawLine(bar, Margin + 62 + i * 6, middle - h, Margin + 62 + i * 6, middle + h);
            }
        }
        if (s.Time.Length > 0)
        {
            using var hurry = new SolidBrush(Amber);
            g.DrawString(s.Time, Strong, s.Hurry ? hurry : white, new RectangleF(Margin + width - 98, BarTop, 52, BarHeight), Middle);
        }
        if (s.Cancel)
        {
            var box = Bounds(s, Part.Cancel);
            float cx = box.X + box.Width / 2;
            if (hover == Part.Cancel)
            {
                using var glow = new SolidBrush(Color.FromArgb(40, Color.White));
                g.FillEllipse(glow, cx - 16, middle - 16, 32, 32);
            }
            using var cross = Round(Soft, 1.8f);
            g.DrawLine(cross, cx - 4.5f, middle - 4.5f, cx + 4.5f, middle + 4.5f);
            g.DrawLine(cross, cx + 4.5f, middle - 4.5f, cx - 4.5f, middle + 4.5f);
        }
        if (s.Copy)
        {
            var box = Bounds(s, Part.Copy);
            using var ink = new SolidBrush(Ink);
            using var fill = new SolidBrush(hover == Part.Copy ? ControlPaint.Light(Amber, .35f) : Amber);
            using var shape = Rounded(box, box.Height / 2);
            g.FillPath(fill, shape);
            g.DrawString("コピー", Strong, ink, box, Middle);
        }
        return image;
    }

    // タスクバーでは波形や回転のフレームごとにアイコンを差し替えず、状態ごとの絵を使う。
    internal static Bitmap DrawIcon(Phase phase, int size)
    {
        var image = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(image);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(size / 36f, size / 36f);
        if (phase is Phase.Busy or Phase.Finishing)
        {
            // 半透明のリングの下に、カプセルと同じ濃色を敷く。
            using var background = new SolidBrush(Ink);
            g.FillEllipse(background, 0, 0, 36, 36);
        }
        DrawMain(g, phase, 18, 18, -90, false);
        return image;
    }

    private static void DrawMain(Graphics g, Phase phase, float x, float middle, float turn, bool hover)
    {
        if (phase is Phase.Busy or Phase.Finishing)
        {
            using var track = new Pen(Color.FromArgb(46, Color.White), 3);
            using var arc = Round(Mint, 3);
            g.DrawEllipse(track, x - 16.5f, middle - 16.5f, 33, 33);
            g.DrawArc(arc, x - 16.5f, middle - 16.5f, 33, 33, turn, 90);
        }
        else
        {
            var color = phase switch { Phase.Listening => Coral, Phase.Notice => Amber, _ => Mint };
            using var fill = new SolidBrush(hover ? ControlPaint.Light(color, .35f) : color);
            g.FillEllipse(fill, x - 18, middle - 18, 36, 36);
            if (phase == Phase.Listening)
            {
                using var stop = Rounded(new(x - 6, middle - 6, 12, 12), 2.5f);
                using var ink = new SolidBrush(Ink);
                g.FillPath(ink, stop);
            }
            else if (phase == Phase.Done)
            {
                using var check = Round(Ink, 2.6f);
                g.DrawLines(check, new PointF[] { new(x - 7.5f, middle + .5f), new(x - 2.5f, middle + 5.5f), new(x + 7.5f, middle - 5.5f) });
            }
            else DrawMic(g, x, middle);
        }
    }

    private static void DrawMic(Graphics g, float x, float y)
    {
        using var pen = Round(Ink, 1.9f);
        using var head = Rounded(new(x - 3.2f, y - 8.5f, 6.4f, 11), 3.2f);
        g.DrawPath(pen, head);
        g.DrawArc(pen, x - 6.5f, y - 7.5f, 13, 13, 0, 180);
        g.DrawLine(pen, x, y + 5.5f, x, y + 8.5f);
    }

    private static void Surface(Graphics g, RectangleF box, float radius)
    {
        // 影は薄い輪郭を重ねる。ぼかし処理は録音中の再描画には重い。
        for (int i = 8; i > 0; i--)
        {
            var spread = RectangleF.Inflate(box, i, i);
            spread.Offset(0, 4);
            using var shade = new SolidBrush(Color.FromArgb(7, 11, 31, 28));
            using var shadow = Rounded(spread, radius + i);
            g.FillPath(shade, shadow);
        }
        using var ink = new SolidBrush(Ink);
        using var edge = new Pen(Color.FromArgb(36, Color.White));
        using var shape = Rounded(box, radius);
        using var inside = Rounded(RectangleF.Inflate(box, -.5f, -.5f), radius - .5f);
        g.FillPath(ink, shape);
        g.DrawPath(edge, inside);
    }

    private static Pen Round(Color color, float width) => new(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
