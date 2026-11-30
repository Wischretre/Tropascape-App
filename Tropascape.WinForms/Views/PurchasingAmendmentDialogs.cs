using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Supplier Scores for one draft (web Supplier Scores popup). Each line item lists its current suppliers ranked by score.
/// The lowest price scores 100; rank 1 is the default supplier.
/// </summary>
public sealed class DraftScoresDialog : Form
{
    private readonly PurchasingService _service;
    private readonly DraftOrderRow _draft;
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        BackgroundColor = Theme.White,
    };
    private readonly Label _message = PurchasingUi.Message();

    public DraftScoresDialog(PurchasingService service, DraftOrderRow draft)
    {
        _service = service;
        _draft = draft;

        Text = "Supplier Scores · " + draft.Code;
        ClientSize = new Size(680, 460);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Theme.White;

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Item", HeaderText = "Item", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rank", HeaderText = "Rank", Width = 90 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Supplier", HeaderText = "Supplier", Width = 180 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Price", HeaderText = "Price", Width = 110 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Score", HeaderText = "Score", Width = 90 });

        TableLayoutPanel layout = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(22, 18, 22, 16) };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(_grid, 0, 0);
        layout.Controls.Add(_message, 0, 1);

        FlowLayoutPanel buttons = new() { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        System.Windows.Forms.Button close = PurchasingUi.Button("Close", primary: false);
        close.Click += (_, _) => DialogResult = DialogResult.OK;
        buttons.Controls.Add(close);
        layout.Controls.Add(buttons, 0, 2);

        Controls.Add(layout);
        Shown += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            foreach (DraftLineRow line in _draft.Lines)
            {
                IReadOnlyList<SupplierScore> scores = await _service.GetScoresAsync(line.ItemId);
                if (IsDisposed)
                {
                    return;
                }

                string item = $"{line.ItemName}  ·  {line.ItemCode}";

                if (scores.Count == 0)
                {
                    _grid.Rows.Add(item, "-", "No active supplier has a current price", "-", "-");
                    continue;
                }

                foreach (SupplierScore score in scores)
                {
                    _grid.Rows.Add(
                        item,
                        score.Rank == 1 ? "1 (default)" : score.Rank.ToString(CultureInfo.InvariantCulture),
                        score.Name,
                        ViewText.Money(score.Price),
                        score.Score.ToString("0", CultureInfo.InvariantCulture) + " / 100");
                }
            }
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not load supplier scores. Try again.", error: true);
        }
    }
}

/// <summary>
/// Apply an approved amendment to an issued order (web Apply the Approved Amendment). Finance approves the request first;
/// then the quantity and unit price of each line are set here. A quantity cannot go below what was already accepted (service rule).
/// </summary>
public sealed class ApplyAmendmentDialog : Form
{
    private readonly PurchasingService _service;
    private readonly Guid _requestId;
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        RowHeadersVisible = false,
        BackgroundColor = Theme.White,
    };
    private readonly Label _message = PurchasingUi.Message();
    private readonly System.Windows.Forms.Button _apply = PurchasingUi.Button("Apply Amendment", primary: true);

    public ApplyAmendmentDialog(PurchasingService service, Guid requestId, IReadOnlyList<OrderLineRow> lines)
    {
        _service = service;
        _requestId = requestId;

        Text = "Apply Amendment";
        ClientSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Theme.White;

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Item", HeaderText = "Item", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Qty", HeaderText = "Quantity (base unit)", Width = 150 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Price", HeaderText = "Unit price (PHP)", Width = 130 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "LineId", Visible = false });

        foreach (OrderLineRow line in lines)
        {
            _grid.Rows.Add(
                $"{line.ItemName}  ·  {line.ItemCode}",
                line.Qty.ToString("0.####", CultureInfo.InvariantCulture),
                line.Price.ToString("0.####", CultureInfo.InvariantCulture),
                line.Id.ToString());
        }

        TableLayoutPanel layout = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(22, 18, 22, 16) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(new Label
        {
            AutoSize = true,
            Font = Theme.Body(9.5f),
            ForeColor = Theme.Ink,
            Text = "Finance approved this amendment. Set the new quantity and unit price for each line, then apply it.",
        }, 0, 0);
        layout.Controls.Add(_grid, 0, 1);
        layout.Controls.Add(_message, 0, 2);

        FlowLayoutPanel buttons = new() { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        System.Windows.Forms.Button cancel = PurchasingUi.Button("Cancel", primary: false);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_apply);
        layout.Controls.Add(buttons, 0, 3);

        Controls.Add(layout);
        _apply.Click += async (_, _) => await ApplyAsync();
    }

    private async Task ApplyAsync()
    {
        var lines = new List<(Guid LineId, decimal Qty, decimal Price)>();

        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (!PurchasingUi.TryDecimal(row.Cells["Qty"].Value, out decimal qty) || qty <= 0)
            {
                PurchasingUi.Show(_message, "Each quantity must be greater than zero.", error: true);
                return;
            }

            if (!PurchasingUi.TryDecimal(row.Cells["Price"].Value, out decimal price) || price < 0)
            {
                PurchasingUi.Show(_message, "Each unit price must be zero or more.", error: true);
                return;
            }

            lines.Add((Guid.Parse(row.Cells["LineId"].Value!.ToString()!), qty, price));
        }

        _apply.Enabled = false;
        try
        {
            await _service.ApplyAmendmentAsync(_requestId, lines);
            DialogResult = DialogResult.OK;
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
            _apply.Enabled = true;
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not apply the amendment. Try again.", error: true);
            _apply.Enabled = true;
        }
    }
}
