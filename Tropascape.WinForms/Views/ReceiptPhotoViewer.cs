using System.Drawing;
using System.Windows.Forms;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Shows one receipt photo in a window, from the JPEG bytes stored in the database.
/// The image is copied out of the stream, so nothing is written to disk and the stream can be closed at once.
/// </summary>
public sealed class ReceiptPhotoViewer : Form
{
    public ReceiptPhotoViewer(string title, byte[] bytes)
    {
        Name = "ReceiptPhotoViewer";
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        ShowInTaskbar = false;
        MinimumSize = new Size(480, 360);
        ClientSize = new Size(900, 680);
        BackColor = Theme.Cream;

        using MemoryStream stream = new(bytes);
        using Image source = Image.FromStream(stream);
        Bitmap copy = new(source);

        PictureBox picture = new()
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Theme.White,
            Image = copy,
        };

        Controls.Add(picture);

        // The picture owns the copy; release it when the window closes.
        FormClosed += (_, _) => copy.Dispose();
    }
}
