using System.Drawing.Drawing2D;

namespace Maimai.VoiceInputIme;

/// <summary>設定と認識履歴に共通する、カプセルと同じ配色の小窓。見出しのドラッグで動かせる。</summary>
internal abstract class CapsuleWindow : Form
{
    internal static readonly Color Ink = Color.FromArgb(19, 33, 31);
    internal static readonly Color Raised = Color.FromArgb(39, 56, 53);
    internal static readonly Color Edge = Color.FromArgb(54, 74, 70);
    internal static readonly Color Mint = Color.FromArgb(44, 196, 170);
    internal static readonly Color Soft = Color.FromArgb(201, 216, 212);
    internal static readonly Color Amber = Color.FromArgb(244, 190, 85);

    /// <param name="closeName">読み上げと操作支援ツールに伝える「×」の名前。</param>
    protected CapsuleWindow(string name, string heading, string closeName, int height = 396)
    {
        Text = name;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Ink;
        ForeColor = Color.White;
        Font = new Font("Yu Gothic UI", 10.5f);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new(456, height);
        var title = Caption(heading, 68, 18, 332, 36, 13, true);
        Point? drag = null;
        title.Cursor = Cursors.SizeAll;
        title.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) drag = e.Location; };
        title.MouseMove += (_, e) => { if (drag is { } p) Location = new(Left + e.X - p.X, Top + e.Y - p.Y); };
        title.MouseUp += (_, _) => drag = null;
        var close = Command("×", 399, 16, 38, 38, false);
        close.AccessibleName = closeName;
        close.Font = new Font("Segoe UI", 15f);
        close.TabStop = false;
        // どの小窓もShowで開く。ShowDialogにすると、開いている間カプセルを動かせない。
        close.Click += (_, _) => Close();
    }

    protected Label Caption(string text, int x, int y, int width, int height, float size, bool bold)
    {
        var label = new Label
        {
            Text = text, Bounds = new(x, y, width, height), TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font.FontFamily, size, bold ? FontStyle.Bold : FontStyle.Regular)
        };
        Controls.Add(label);
        return label;
    }

    protected Button Command(string name, int x, int y, int width, int height, bool accent)
    {
        var button = new Button
        {
            Text = name, Bounds = new(x, y, width, height), Cursor = Cursors.Hand,
            FlatStyle = FlatStyle.Flat, ForeColor = accent ? Ink : Soft,
            Font = new Font(Font, accent ? FontStyle.Bold : FontStyle.Regular)
        };
        button.FlatAppearance.BorderSize = 0;
        button.Paint += (_, e) => PaintButton(button, e.Graphics, accent, false);
        Controls.Add(button);
        return button;
    }

    protected static void PaintButton(ButtonBase button, Graphics g, bool active, bool option)
    {
        g.Clear(Ink);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool hot = button.Enabled && button.ClientRectangle.Contains(button.PointToClient(Cursor.Position));
        var surface = active && button.Enabled ? Mint : option || active ? Raised : Ink;
        var foreground = !button.Enabled ? Color.Gray : active ? Ink : Soft;
        using var fill = new SolidBrush(hot ? ControlPaint.Light(surface, .16f) : surface);
        using var shape = new GraphicsPath();
        int radius = option ? button.Height / 3 : button.Height / 2 - 1;
        shape.AddRoundedRectangle(new Rectangle(1, 1, button.Width - 2, button.Height - 2), new Size(radius, radius));
        g.FillPath(fill, shape);
        if (button.Focused) g.DrawPath(Pens.White, shape);
        TextRenderer.DrawText(g, button.Text, button.Font, button.ClientRectangle, foreground,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
    }

    /// <summary>カプセルは常に最前面なので、重ねるとコピーのボタンが隠れる。上に置き、入らなければ左右に置く。</summary>
    internal static Point Beside(Rectangle capsule, Size size, Rectangle area)
    {
        int x = Math.Clamp(capsule.Right - size.Width, area.Left, Math.Max(area.Left, area.Right - size.Width));
        if (capsule.Top - size.Height >= area.Top) return new(x, capsule.Top - size.Height);
        int y = Math.Clamp(capsule.Bottom - size.Height, area.Top, Math.Max(area.Top, area.Bottom - size.Height));
        return new(capsule.Left - size.Width >= area.Left ? capsule.Left - size.Width :
            Math.Clamp(capsule.Right, area.Left, Math.Max(area.Left, area.Right - size.Width)), y);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(DeviceDpi / 96f, DeviceDpi / 96f);
        using var edge = new Pen(Edge);
        g.DrawLine(edge, 24, 72, 432, 72);
        float footer = ClientSize.Height * 96f / DeviceDpi - 76;
        g.DrawLine(edge, 24, footer, 432, footer);
        using var icon = new SolidBrush(Mint);
        g.FillEllipse(icon, 24, 19, 34, 34);
        using var pen = new Pen(Ink, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        int[] levels = [2, 5, 8, 4, 2];
        for (int i = 0; i < levels.Length; i++) g.DrawLine(pen, 33 + 4 * i, 36 - levels[i], 33 + 4 * i, 36 + levels[i]);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Width < 36 || Height < 36) return;
        using var outline = new GraphicsPath();
        int radius = LogicalToDeviceUnits(16);
        outline.AddRoundedRectangle(ClientRectangle, new Size(radius, radius));
        Region = new Region(outline);
    }
}
