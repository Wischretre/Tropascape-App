using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Request a stock adjustment or a disposal for one item (web Inventory.js openStockForm).
/// Nothing changes until an approver decides the request.
/// Disposals need a batch and a positive quantity. Adjustments may be negative (deduct) or positive (add).
/// </summary>
public sealed class StockRequestForm : Form
{
    private sealed record BatchChoice(Guid? Id, string Text)
    {
        public override string ToString() => Text;
    }

    private readonly InventoryService _service;
    private readonly StockItemRow _item;
    private readonly bool _isDisposal;
    private readonly ComboBox _batch = new();
    private readonly TextBox _qty = new();
    private readonly TextBox _reason = new();
    private readonly InputFrame _qtyFrame;
    private readonly InputFrame _reasonFrame;
    private readonly Label _message = new();
    private readonly Button _send = new();

    public StockRequestForm(InventoryService service, StockItemRow item, bool isDisposal)
    {
        _service = service;
        _item = item;
        _isDisposal = isDisposal;

        Name = isDisposal ? "StockDisposalForm" : "StockAdjustmentForm";
        Text = isDisposal ? "Request Disposal" : "Request Adjustment";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(460, 500);
        BackColor = Theme.White;
        Font = Theme.Body();

        string unit = item.UnitName;

        _batch.DropDownStyle = ComboBoxStyle.DropDownList;
        _batch.Width = 380;
        _batch.Font = Theme.Body(Theme.TextSm);
        _batch.Items.Add(new BatchChoice(null, isDisposal ? "Choose a batch" : "No Specific Batch"));
        _batch.SelectedIndex = 0;

        // Text box, not NumericUpDown: a NumericUpDown always shows 4 decimals (0.0000). Here zero shows as 0 and decimals are still typed.
        _qty.PlaceholderText = "0";
        Theme.StyleInput(_qty);
        _qtyFrame = new InputFrame(_qty) { Width = 380 };

        _reason.Multiline = true;
        _reason.PlaceholderText = "For example: broken bottle or expired stock";
        _reason.ScrollBars = ScrollBars.Vertical;
        _reasonFrame = new InputFrame(_reason) { Width = 380, Height = 92 };

        Label heading = new()
        {
            Name = "StockRequestHeading",
            Dock = DockStyle.Top,
            Height = 60,
            Text = isDisposal ? "Request Disposal" : "Request Adjustment",
            Font = Theme.Body(18f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(28, 20, 28, 0),
        };

        Label summary = new()
        {
            Dock = DockStyle.Top,
            Height = 36,
            ForeColor = Theme.Muted,
            Font = Theme.Body(Theme.TextSm),
            Padding = new Padding(28, 0, 28, 0),
            Text = $"{item.Name} · {item.ItemCode} · {ViewText.Number(item.AvailableQty)} {unit} available",
        };

        FlowLayoutPanel fields = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(28, 4, 28, 0),
            BackColor = Theme.White,
        };

        AddField(fields, isDisposal ? "Batch *" : "Batch (Optional)", _batch);
        AddField(fields, isDisposal ? $"Quantity to Remove ({unit}) *" : $"Add or Deduct ({unit}) *", _qtyFrame);
        AddField(fields, "Reason *", _reasonFrame);

        _message.Dock = DockStyle.Bottom;
        _message.Height = 40;
        _message.Padding = new Padding(28, 0, 28, 0);
        _message.Font = Theme.Body(Theme.TextSm);
        _message.ForeColor = Theme.Danger;
        _message.TextAlign = ContentAlignment.MiddleLeft;

        Panel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 68,
            Padding = new Padding(28, 14, 28, 14),
            BackColor = Theme.White,
        };

        // Right-docked controls stack from the first added: Send first puts it on the far right, Cancel to its left (web order).
        _send.Name = "StockRequestSend";
        _send.Text = "Send Request";
        _send.Dock = DockStyle.Right;
        _send.Width = 150;
        _send.Margin = new Padding(0, 0, 12, 0);
        Theme.StylePrimary(_send);
        Theme.Round(_send, 8);
        _send.Click += Send_Click;
        footer.Controls.Add(_send);

        Button cancel = new() { Name = "StockRequestCancel", Text = "Cancel", Dock = DockStyle.Right, Width = 110 };
        Theme.StyleSecondary(cancel);
        Theme.Round(cancel, 8);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
        footer.Controls.Add(cancel);

        CancelButton = cancel;

        // Docking order: fields fill first; message and footer at the bottom; summary and heading at the top.
        Controls.Add(fields);
        Controls.Add(_message);
        Controls.Add(footer);
        Controls.Add(summary);
        Controls.Add(heading);

        Shown += async (_, _) => await LoadBatchesAsync();
    }

    private static void AddField(FlowLayoutPanel parent, string label, Control input)
    {
        parent.Controls.Add(new Label
        {
            AutoSize = true,
            Text = label,
            ForeColor = Theme.Ink,
            Font = Theme.Body(Theme.TextSm, FontStyle.Bold),
            Margin = new Padding(0, 12, 0, 6),
        });
        input.Margin = new Padding(0, 0, 0, 4);
        parent.Controls.Add(input);
    }

    private async Task LoadBatchesAsync()
    {
        try
        {
            IReadOnlyList<BatchStockRow> batches = await _service.GetBatchBreakdownAsync(_item.ItemId);

            foreach (BatchStockRow batch in batches)
            {
                string expiry = batch.ExpiryDate is { } date ? $"Expires: {ViewText.DateText(date)}" : "Expires: no expiry date";
                string usable = batch.Usable ? string.Empty : " · not usable";
                _batch.Items.Add(new BatchChoice(batch.BatchId, $"{batch.BatchNumber} ({expiry}){usable}"));
            }
        }
        catch (ServiceException ex)
        {
            _message.Text = ex.Message;
        }
    }

    private async void Send_Click(object? sender, EventArgs e)
    {
        _message.Text = string.Empty;
        BatchChoice? batch = _batch.SelectedItem as BatchChoice;
        string reason = _reason.Text.Trim();

        // Web order: quantity, then reason, then batch
        if (!decimal.TryParse(_qty.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amount))
        {
            _message.Text = "Enter a number.";
            return;
        }

        if (amount == 0)
        {
            _message.Text = _isDisposal ? "Enter the quantity to remove." : "Enter the change amount. It cannot be zero.";
            return;
        }

        if (_isDisposal && amount < 0)
        {
            _message.Text = "The quantity to remove cannot be negative.";
            return;
        }

        if (reason.Length == 0)
        {
            _message.Text = "Enter a reason.";
            return;
        }

        if (_isDisposal && batch?.Id is null)
        {
            _message.Text = "Choose a batch for the disposal.";
            return;
        }

        _send.Enabled = false;

        try
        {
            if (_isDisposal)
            {
                await _service.RequestDisposalAsync(new DisposalRequestInput(_item.ItemId, batch!.Id!.Value, amount, reason, null));
            }
            else
            {
                await _service.RequestAdjustmentAsync(new AdjustmentRequest(_item.ItemId, batch?.Id, amount, reason));
            }

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (ServiceException ex)
        {
            _message.Text = ex.Message;
            _send.Enabled = true;
        }
    }
}
