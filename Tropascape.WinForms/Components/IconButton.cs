using System.Drawing;
using System.Windows.Forms;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Button with an optional line icon drawn to the left of its label (web: "flex items-center gap-2", 16px icon).
/// The icon is rendered into the button's standard Image, so the normal Button painting (theme borders and colors) is kept.
/// Call SetIcon after the button's colors are set, so the icon uses the final ForeColor.
/// </summary>
public sealed class IconButton : Button
{
    private const int IconSize = 16;

    public IconButton()
    {
        ImageAlign = ContentAlignment.MiddleLeft;
        TextImageRelation = TextImageRelation.ImageBeforeText;
    }

    /// <summary>Renders the icon at 16 x 16 px in the current ForeColor and shows it before the label.</summary>
    public void SetIcon(Action<Graphics, Rectangle, Color> draw)
    {
        Bitmap bitmap = new(IconSize, IconSize);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            draw(g, new Rectangle(0, 0, IconSize, IconSize), ForeColor);
        }

        Image?.Dispose();
        Image = bitmap;
    }
}
