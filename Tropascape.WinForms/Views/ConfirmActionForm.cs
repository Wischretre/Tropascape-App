using System.Drawing;
using System.Windows.Forms;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Yes or no confirmation popup with a heading and an explanation (web confirm popups).
/// Closes with DialogResult.OK when the user confirms.
/// </summary>
public sealed class ConfirmActionForm : Form
{
    public ConfirmActionForm(string title, string body, string confirmText, bool danger)
    {
        Name = "ConfirmActionForm";
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(460, 260);
        BackColor = Theme.White;
        Font = Theme.Body();

        Label heading = new()
        {
            Name = "ConfirmHeading",
            Dock = DockStyle.Top,
            Height = 52,
            Text = title,
            Font = Theme.Body(18f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(24, 16, 24, 0),
        };

        Label explain = new()
        {
            Name = "ConfirmBody",
            Dock = DockStyle.Top,
            Height = 100,
            Text = body,
            Font = Theme.Body(Theme.TextSm),
            ForeColor = Theme.Muted,
            Padding = new Padding(24, 8, 24, 0),
        };

        Label message = new()
        {
            Name = "ConfirmMessage",
            Dock = DockStyle.Bottom,
            Height = 28,
            ForeColor = Theme.Danger,
            Padding = new Padding(24, 0, 24, 0),
            TextAlign = ContentAlignment.MiddleLeft,
        };

        Panel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            Padding = new Padding(24, 12, 24, 12),
            BackColor = Theme.White,
        };

        Button cancel = new() { Name = "ConfirmCancel", Text = "Cancel", Dock = DockStyle.Right, Width = 110 };
        Theme.StyleSecondary(cancel);
        Theme.Round(cancel, 8);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;

        Button confirm = new() { Name = "ConfirmYes", Text = confirmText, Dock = DockStyle.Right, Width = 150, Margin = new Padding(0, 0, 10, 0) };
        if (danger)
        {
            Theme.StyleSolid(confirm, Theme.Danger);
        }
        else
        {
            Theme.StylePrimary(confirm);
        }

        Theme.Round(confirm, 8);
        confirm.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };

        footer.Controls.Add(confirm);
        footer.Controls.Add(cancel);

        CancelButton = cancel;

        // Docking order: bottom items first, then top items.
        Controls.Add(message);
        Controls.Add(footer);
        Controls.Add(explain);
        Controls.Add(heading);
    }

    /// <summary>The confirmation for activating or deactivating an item, with the web wording.</summary>
    public static ConfirmActionForm ForItemState(bool activate)
    {
        return activate
            ? new ConfirmActionForm(
                "Reactivate Item",
                "This item will show again in the Item List and can be used in new requests and orders.",
                "Reactivate",
                danger: false)
            : new ConfirmActionForm(
                "Deactivate Item",
                "This item will be hidden from the Item List and cannot be used in new requests or orders. Its history is kept.",
                "Deactivate",
                danger: true);
    }
}
