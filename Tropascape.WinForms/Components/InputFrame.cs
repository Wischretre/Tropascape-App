using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Rounded text field frame (web input: rounded-md border gray-300, focus ring clay).
/// Wraps a TextBox and changes its border to clay while it has focus.
/// </summary>
public sealed class InputFrame : Panel
{
    private bool _focused;

    public InputFrame(Control inner)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        if (inner is TextBox textBox)
        {
            Theme.StyleInput(textBox);
        }
        else if (inner is NumericUpDown numeric)
        {
            numeric.BorderStyle = BorderStyle.None;
            numeric.BackColor = Theme.White;
            numeric.ForeColor = Theme.Ink;
            numeric.Font = Theme.Body(11f);
        }

        inner.Dock = DockStyle.Fill;
        inner.Enter += (_, _) => SetFocused(true);
        inner.Leave += (_, _) => SetFocused(false);

        Height = 44;
        Padding = new Padding(12, 9, 12, 9);
        BackColor = Theme.White;
        Controls.Add(inner);
    }

    private void SetFocused(bool focused)
    {
        _focused = focused;
        Invalidate();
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
        using GraphicsPath path = Theme.RoundedPath(rect, 6);
        using SolidBrush fill = new(Theme.White);
        using Pen pen = new(_focused ? Theme.Clay : Theme.BorderStrong, _focused ? 2f : 1f);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(pen, path);
    }
}
