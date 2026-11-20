using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Pill-shaped status badge (web statusBadge). Tones: teal, sage, sun, danger, muted.
/// </summary>
public sealed class StatusPill : Label
{
    private Color _pillColor;

    /// <summary>Pill with explicit colors, for web badge styles that have no tone name (for example bg-gray-200).</summary>
    public StatusPill(string text, Color fore, Color back)
    {
        Font = Theme.Body(9f, FontStyle.Bold);
        ForeColor = fore;
        _pillColor = back;
        AutoSize = false;
        TextAlign = ContentAlignment.MiddleCenter;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Text = text;
        Size = TextRenderer.MeasureText(text, Font) + new Size(24, 10);
    }

    public StatusPill(string text, string tone)
    {
        Font = Theme.Body(9f, FontStyle.Bold);
        (Color fore, Color back) = Theme.PillColors(tone);
        ForeColor = fore;
        _pillColor = back;
        AutoSize = false;
        TextAlign = ContentAlignment.MiddleCenter;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Text = text;
        Size = TextRenderer.MeasureText(text, Font) + new Size(24, 10);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using SolidBrush parentBrush = new(Parent?.BackColor ?? Theme.Cream);
        e.Graphics.FillRectangle(parentBrush, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle rect = new(0, 0, Width - 1, Height - 1);
        using GraphicsPath path = Theme.RoundedPath(rect, Math.Max(1, Height / 2));
        using SolidBrush fill = new(_pillColor);
        e.Graphics.FillPath(fill, path);
        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            ClientRectangle,
            ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}
