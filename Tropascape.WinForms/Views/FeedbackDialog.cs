using System.Drawing;
using System.Windows.Forms;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Tropascape-styled notice with one OK button. Replaces MessageBox.Show for information and error messages.
/// The heading turns red for an error. Use ConfirmActionForm for yes/no questions.
/// </summary>
public sealed class FeedbackDialog : Form
{
    private FeedbackDialog(string title, string message, bool isError)
    {
        Name = "FeedbackDialog";
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(440, 200);
        BackColor = Theme.White;
        Font = Theme.Body();

        Label heading = new()
        {
            Name = "FeedbackHeading",
            Dock = DockStyle.Top,
            Height = 48,
            Text = title,
            Font = Theme.Body(16f, FontStyle.Bold),
            ForeColor = isError ? Theme.Danger : Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(24, 14, 24, 0),
        };

        Label body = new()
        {
            Name = "FeedbackBody",
            Dock = DockStyle.Fill,
            Text = message,
            Font = Theme.Body(Theme.TextSm),
            ForeColor = Theme.Muted,
            Padding = new Padding(24, 4, 24, 0),
        };

        Panel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            Padding = new Padding(24, 12, 24, 12),
            BackColor = Theme.White,
        };

        Button ok = new() { Name = "FeedbackOk", Text = "OK", Dock = DockStyle.Right, Width = 110 };
        Theme.StylePrimary(ok);
        Theme.Round(ok, 8);
        ok.Click += (_, _) => DialogResult = DialogResult.OK;

        footer.Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = ok;

        // Docking order: bottom first, then fill, then top.
        Controls.Add(footer);
        Controls.Add(body);
        Controls.Add(heading);
    }

    /// <summary>Shows a notice and waits for OK. Pass a null owner when no window is open yet (startup, crash).</summary>
    public static void Show(IWin32Window? owner, string title, string message, bool isError)
    {
        using FeedbackDialog dialog = new(title, message, isError);
        dialog.ShowDialog(owner);
    }
}
