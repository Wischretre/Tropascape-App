using System.Drawing;
using System.Windows.Forms;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Sidebar button: an optional vector icon at the left and the label drawn to its right.
/// The label is drawn here (not by Button) so the icon and text never overlap.
/// </summary>
public sealed class NavButton : Button
{
    private const int IconSize = 20;
    private const int IconLeft = 16;
    private const int LabelLeft = IconLeft + IconSize + 10;

    /// <summary>Draws the icon into the given rectangle using the given color.</summary>
    public Action<Graphics, Rectangle, Color>? Icon { get; set; }

    public NavButton()
    {
        TextAlign = ContentAlignment.MiddleLeft;
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        Graphics g = pevent.Graphics;
        g.Clear(BackColor);

        if (Icon is not null)
        {
            Rectangle iconRect = new(IconLeft, (Height - IconSize) / 2, IconSize, IconSize);
            Icon(g, iconRect, ForeColor);
        }

        Rectangle textRect = new(LabelLeft, 0, Math.Max(0, Width - LabelLeft - 8), Height);
        TextRenderer.DrawText(
            g,
            Text,
            Font,
            textRect,
            ForeColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }
}
