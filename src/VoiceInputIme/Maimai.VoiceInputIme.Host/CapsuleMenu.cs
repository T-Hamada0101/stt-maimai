using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Maimai.VoiceInputIme;

/// <summary>カプセルと同じ配色の右クリックメニュー。カプセルとトレイの両方で使う。</summary>
internal sealed class CapsuleMenu : ContextMenuStrip
{
    private static readonly Font Face = new("Yu Gothic UI", 10.5f);

    internal CapsuleMenu()
    {
        ShowImageMargin = false;
        Font = Face;
        BackColor = CapsuleWindow.Ink;
        ForeColor = CapsuleWindow.Soft;
        Padding = new(6);
        Renderer = new Look();
    }

    protected override void OnItemAdded(ToolStripItemEventArgs e)
    {
        if (e.Item is ToolStripMenuItem item) item.Padding = new(8, 6, 20, 6);
        base.OnItemAdded(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // 角丸はWindows 11に任せる。Regionで切り抜くと縁がぎざぎざになり、影も消える。未対応の環境では四角のまま。
        int round = 2, edge = ColorTranslator.ToWin32(CapsuleWindow.Edge);
        DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE
        DwmSetWindowAttribute(Handle, 34, ref edge, sizeof(int)); // DWMWA_BORDER_COLOR
    }

    private sealed class Look : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(CapsuleWindow.Ink);

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var shape = new GraphicsPath();
            shape.AddRoundedRectangle(new Rectangle(2, 1, e.Item.Width - 5, e.Item.Height - 3), new Size(9, 9));
            using var fill = new SolidBrush(CapsuleWindow.Raised);
            g.FillPath(fill, shape);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            int left = e.ToolStrip?.LogicalToDeviceUnits(14) ?? 14;
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, new Rectangle(left, 0, e.Item.Width - left, e.Item.Height),
                !e.Item.Enabled ? Color.FromArgb(112, 130, 126) : e.Item.Selected ? Color.White : CapsuleWindow.Soft,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var line = new Pen(CapsuleWindow.Edge);
            int margin = e.ToolStrip?.LogicalToDeviceUnits(12) ?? 12;
            e.Graphics.DrawLine(line, margin, e.Item.Height / 2, e.Item.Width - margin, e.Item.Height / 2);
        }
    }

    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
