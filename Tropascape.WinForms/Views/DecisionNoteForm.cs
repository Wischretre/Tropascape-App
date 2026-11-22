using System.Drawing;
using System.Windows.Forms;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Confirmation popup for an approve or reject decision, with an optional note (web AdjustmentApprovals.js decision popup).
/// Closes with DialogResult.OK when confirmed. The caller reads <see cref="Note"/>.
/// </summary>
public sealed class DecisionNoteForm : Form
{
    private readonly TextBox _note = new();

    public DecisionNoteForm(bool approve)
    {
        Text = approve ? "Approve Request" : "Reject Request";
        Name = "DecisionNoteForm";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(460, 300);
        BackColor = Theme.White;
        Font = Theme.Body();

        Label heading = new()
        {
            Name = "DecisionHeading",
            Dock = DockStyle.Top,
            Height = 46,
            Text = approve ? "Approve Request" : "Reject Request",
            Font = Theme.Body(18f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(24, 14, 24, 0),
        };

        Label explain = new()
        {
            Name = "DecisionExplain",
            Dock = DockStyle.Top,
            Height = 52,
            Text = approve
                ? "Approving changes the stock now. This cannot be undone from this page."
                : "Rejecting closes the request. The stock stays the same.",
            ForeColor = Theme.Muted,
            Font = Theme.Body(9.5f),
            Padding = new Padding(24, 0, 24, 0),
        };

        Label noteLabel = new()
        {
            Name = "DecisionNoteLabel",
            Dock = DockStyle.Top,
            Height = 26,
            Text = "Note (Optional)",
            ForeColor = Theme.Ink,
            Font = Theme.Body(9.5f, FontStyle.Bold),
            Padding = new Padding(24, 6, 24, 0),
        };

        _note.Name = "DecisionNote";
        _note.AccessibleName = "Decision note";
        _note.Multiline = true;
        _note.PlaceholderText = "Why you decided this";
        _note.ScrollBars = ScrollBars.Vertical;
        _note.Dock = DockStyle.Top;
        _note.Height = 76;
        _note.Margin = new Padding(24, 0, 24, 0);
        _note.Font = Theme.Body(10f);

        Label message = new()
        {
            Name = "DecisionMessage",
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

        Button cancel = new() { Name = "DecisionCancel", Text = "Cancel", Dock = DockStyle.Right, Width = 110 };
        Theme.StyleSecondary(cancel);
        Theme.Round(cancel, 8);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;

        Button confirm = new() { Name = "DecisionConfirm", Text = approve ? "Approve" : "Reject", Dock = DockStyle.Right, Width = 130, Margin = new Padding(0, 0, 10, 0) };
        if (approve)
        {
            Theme.StylePrimary(confirm);
        }
        else
        {
            Theme.StyleSolid(confirm, Theme.Danger);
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
        AcceptButton = null;

        // Docking order: fill-less layout. Bottom items first, then top items.
        Controls.Add(message);
        Controls.Add(footer);
        Controls.Add(_note);
        Controls.Add(noteLabel);
        Controls.Add(explain);
        Controls.Add(heading);
    }

    /// <summary>The note the user typed, trimmed. Empty when none.</summary>
    public string Note => _note.Text.Trim();
}
