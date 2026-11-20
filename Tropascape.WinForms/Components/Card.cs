using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Tropascape.WinForms.Components;

/// <summary>
/// White rounded card with a 1px border (web: rounded-xl border border-gray-200 bg-white shadow-sm).
/// </summary>
public class Card : Panel
{
    public int Radius { get; set; } = 12;

    public Color BorderColor { get; set; } = Theme.Border;

    public Card()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.White;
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
        using GraphicsPath path = Theme.RoundedPath(rect, Radius);
        using SolidBrush fill = new(BackColor);
        using Pen pen = new(BorderColor);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(pen, path);
    }
}
