using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Notification bell (web header bell) with a red pill badge at the top-right when there are unread notifications.
/// The badge shows the exact count up to 9, then "9+".
/// </summary>
public sealed class BellButton : Panel
{
    private const int BadgeHeight = 16;

    private int _count;

    public BellButton()
    {
        Size = new Size(40, 40);
        Cursor = Cursors.Hand;
        BackColor = Theme.White;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public int Count
    {
        get => _count;
        set
        {
            _count = Math.Max(0, value);
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        using Pen pen = new(Theme.Ink, 1.8f);
        e.Graphics.DrawArc(pen, 11, 10, 18, 18, 180, 180);
        e.Graphics.DrawLine(pen, 11, 19, 11, 26);
        e.Graphics.DrawLine(pen, 29, 19, 29, 26);
        e.Graphics.DrawLine(pen, 8, 26, 32, 26);
        using SolidBrush clapper = new(Theme.Ink);
        e.Graphics.FillEllipse(clapper, 17, 29, 6, 6);

        if (_count > 0)
        {
            DrawBadge(e.Graphics);
        }
    }

    private void DrawBadge(Graphics graphics)
    {
        string text = _count > 9 ? "9+" : _count.ToString();
        using Font font = Theme.Body(7f, FontStyle.Bold);
        Size textSize = TextRenderer.MeasureText(text, font);

        int width = Math.Max(BadgeHeight, textSize.Width + 8);
        Rectangle badge = new(Width - width - 1, 1, width, BadgeHeight);

        using GraphicsPath path = Theme.RoundedPath(badge, BadgeHeight / 2);
        using SolidBrush red = new(Theme.Danger);
        graphics.FillPath(red, path);

        TextRenderer.DrawText(
            graphics,
            text,
            font,
            badge,
            Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
