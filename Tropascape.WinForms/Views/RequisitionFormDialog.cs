using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// New Request (or Edit Draft). Save Draft keeps it in Drafts; Submit for Approval sends it.
/// A draft is submitted from the Drafts tab, so editing a draft offers only Save Draft.
/// Quantity is in the item's base unit. Notes are optional, up to 500 characters.
/// </summary>
public sealed class RequisitionFormDialog : Form
{
    private readonly RequisitionService _service;
    private readonly RequisitionDraftRow? _draft;
    private readonly ComboBox _item = new();
    private readonly TextBox _qty = new();
    private readonly TextBox _notes = new();
    private readonly Button _saveDraft = new();
    private readonly Button _submit = new();
    private readonly Label _message = new();

    /// <summary>Text to show on the Requisition screen after the dialog closes with OK.</summary>
    public string? ResultMessage { get; private set; }

    /// <summary>One item in the drop-down.</summary>
    public sealed record ItemChoice(Guid Id, string Label);

    public RequisitionFormDialog(RequisitionService service, RequisitionDraftRow? draft)
    {
        _service = service;
        _draft = draft;

        Text = draft is null ? "New Request" : "Edit Draft";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.White;
        ClientSize = new Size(520, 470);

        BuildLayout();
        ConfigureInputs();

        Shown += async (_, _) => await LoadItemsAsync();
    }

    private void BuildLayout()
    {
        Label title = new()
        {
            Text = _draft is null ? "New Request" : "Edit Draft",
            Font = Theme.Body(18f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 12),
        };

        Label itemLabel = FieldLabel("Item *");
        Label qtyLabel = FieldLabel("Quantity (base unit) *");
        Label notesLabel = FieldLabel("Notes (optional, up to 500 characters)");

        _message.Name = "RequisitionMessage";
        _message.AutoSize = true;
        _message.Font = Theme.Body(9.5f);
        _message.ForeColor = Theme.Muted;
        _message.Margin = new Padding(0, 6, 0, 0);

        FlowLayoutPanel buttons = new()
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 12, 0, 0),
        };

        Button cancel = new() { Text = "Cancel", Width = 110, Height = 38, Margin = new Padding(8, 0, 0, 0) };
        Theme.StyleSecondary(cancel);
        Theme.Round(cancel, 8);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;

        _submit.Name = "RequisitionSubmitButton";
        _submit.Text = "Submit for Approval";
        _submit.AutoSize = true;
        _submit.Height = 38;
        _submit.Padding = new Padding(14, 0, 14, 0);
        Theme.StylePrimary(_submit);
        Theme.Round(_submit, 8);
        _submit.Click += async (_, _) => await SubmitAsync();
        _submit.Visible = _draft is null;

        _saveDraft.Name = "RequisitionSaveDraftButton";
        _saveDraft.Text = "Save Draft";
        _saveDraft.AutoSize = true;
        _saveDraft.Height = 38;
        _saveDraft.Padding = new Padding(14, 0, 14, 0);
        Theme.StyleSecondary(_saveDraft);
        Theme.Round(_saveDraft, 8);
        _saveDraft.Click += async (_, _) => await SaveAsync();

        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_submit);
        buttons.Controls.Add(_saveDraft);

        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 9,
            Padding = new Padding(28, 24, 28, 20),
            BackColor = Theme.White,
        };

        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 0 title
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 1 item label
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 2 item
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 3 qty label
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 4 qty
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 5 notes label
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 120)); // 6 notes
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 7 message
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 8 buttons

        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(itemLabel, 0, 1);
        layout.Controls.Add(_item, 0, 2);
        layout.Controls.Add(qtyLabel, 0, 3);
        layout.Controls.Add(_qty, 0, 4);
        layout.Controls.Add(notesLabel, 0, 5);
        layout.Controls.Add(_notes, 0, 6);
        layout.Controls.Add(_message, 0, 7);
        layout.Controls.Add(buttons, 0, 8);

        Controls.Add(layout);
    }

    private void ConfigureInputs()
    {
        _item.Name = "RequisitionItemBox";
        _item.DropDownStyle = ComboBoxStyle.DropDownList;
        _item.DisplayMember = nameof(ItemChoice.Label);
        _item.Dock = DockStyle.Fill;
        _item.Font = Theme.Body(10f);

        _qty.Name = "RequisitionQtyBox";
        // Text box, not NumericUpDown: a NumericUpDown always shows 4 decimals (0.0000). Zero shows as 0; decimals are still typed.
        _qty.Dock = DockStyle.Fill;
        _qty.Font = Theme.Body(10f);
        _qty.PlaceholderText = "0";
        _qty.Text = _draft is null ? string.Empty : _draft.Qty.ToString("0.####", CultureInfo.InvariantCulture);

        _notes.Name = "RequisitionNotesBox";
        _notes.Multiline = true;
        _notes.MaxLength = 500;
        _notes.ScrollBars = ScrollBars.Vertical;
        _notes.Dock = DockStyle.Fill;
        _notes.Font = Theme.Body(10f);
        _notes.Text = _draft?.Notes ?? string.Empty;
    }

    private static Label FieldLabel(string text)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            Font = Theme.Body(9.5f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            Margin = new Padding(0, 8, 0, 4),
        };
    }

    private async Task LoadItemsAsync()
    {
        try
        {
            IReadOnlyList<RequisitionItemOption> items = await _service.GetItemOptionsAsync();

            if (IsDisposed)
            {
                return;
            }

            List<ItemChoice> choices = items
                .Select(i => new ItemChoice(i.Id, $"{i.Name} · {i.ItemCode} ({i.UnitName})"))
                .ToList();

            _item.DataSource = choices;

            if (_draft is not null && choices.FirstOrDefault(c => c.Id == _draft.ItemId) is { } match)
            {
                _item.SelectedItem = match;
            }
        }
        catch (ServiceException ex)
        {
            ShowMessage(ex.Message, isError: true);
        }
        catch (Exception)
        {
            ShowMessage("Could not load items. Try again.", isError: true);
        }
    }

    private bool TryReadInput(out Guid itemId, out decimal qty, out string? notes)
    {
        itemId = Guid.Empty;
        notes = null;
        if (!decimal.TryParse(_qty.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out qty))
        {
            ShowMessage("Enter a number for the quantity.", isError: true);
            return false;
        }
        notes = string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim();

        if (_item.SelectedItem is not ItemChoice choice)
        {
            ShowMessage("Choose an item.", isError: true);
            return false;
        }

        if (qty <= 0)
        {
            ShowMessage("Quantity must be greater than zero.", isError: true);
            return false;
        }

        itemId = choice.Id;
        return true;
    }

    private async Task SaveAsync()
    {
        if (!TryReadInput(out Guid itemId, out decimal qty, out string? notes))
        {
            return;
        }

        SetBusy(true);

        try
        {
            _ = await _service.SaveDraftAsync(_draft?.Id, itemId, qty, notes);
            ResultMessage = "Draft saved. You can submit it later from the Drafts tab.";
            DialogResult = DialogResult.OK;
        }
        catch (ServiceException ex)
        {
            ShowMessage(ex.Message, isError: true);
            SetBusy(false);
        }
        catch (Exception)
        {
            ShowMessage("Could not save. Try again.", isError: true);
            SetBusy(false);
        }
    }

    private async Task SubmitAsync()
    {
        if (!TryReadInput(out Guid itemId, out decimal qty, out string? notes))
        {
            return;
        }

        SetBusy(true);

        try
        {
            RequisitionSubmitResult sent = await _service.SubmitAsync(itemId, qty, notes);
            ResultMessage = SentMessage(sent);
            DialogResult = DialogResult.OK;
        }
        catch (ServiceException ex)
        {
            ShowMessage(ex.Message, isError: true);
            SetBusy(false);
        }
        catch (Exception)
        {
            ShowMessage("Could not submit. Your draft was kept. Try again from the Drafts tab.", isError: true);
            SetBusy(false);
        }
    }

    /// <summary>Confirmation text for a submitted request. Shared with the Drafts tab.</summary>
    public static string SentMessage(RequisitionSubmitResult sent)
    {
        string outcome = sent.Status == "approved" ? "Approved automatically." : "Waiting for approval.";
        return $"Request {sent.Code} submitted. {outcome}";
    }

    private void ShowMessage(string text, bool isError)
    {
        _message.Text = text;
        _message.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    private void SetBusy(bool busy)
    {
        _saveDraft.Enabled = !busy;
        _submit.Enabled = !busy;
        _item.Enabled = !busy;
        _qty.Enabled = !busy;
        _notes.Enabled = !busy;
    }
}
