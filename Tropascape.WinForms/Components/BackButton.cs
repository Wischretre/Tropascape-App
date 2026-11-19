using System.Drawing;
using System.Windows.Forms;

namespace Tropascape.WinForms.Components;

/// <summary>
/// The one Back button used on every child page: a secondary button labelled with a left arrow.
/// Hosts place it at the top-left of a child page and wire its Click to the page they return to.
/// </summary>
public sealed class BackButton : Button
{
    public BackButton()
    {
        Name = "BackButton";
        Text = "\u2190 Back";
        AutoSize = true;
        Height = 38;
        MinimumSize = new Size(0, 38);
        Margin = new Padding(0);

        Theme.StyleSecondary(this);

        // Set after the theme style, which pads 12px: the label must not truncate.
        Padding = new Padding(16, 0, 16, 0);
        Theme.Round(this, 8);
    }
}
