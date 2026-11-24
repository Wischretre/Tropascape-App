using System.Drawing;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// View Item Details (web Inventory.js viewItem popup): code, name, category and status pill in the header,
/// Stock Now cards (usable, reserved, available), Limits cards (Low Stock Level, Bulk Limit), then Close and
/// Edit Item. Edit Item is shown only with manage_settings and opens <see cref="ItemEditorForm"/> for this item.
/// The web popup has no batch table; batches stay in the double-click dialog.
/// </summary>
public sealed class ItemDetailsForm : Form
{
    private const string NotSet = "Not set yet";

    private readonly InventoryService _service;
    private readonly StockItemRow _row;
    private readonly IReadOnlyList<string> _categories;
    private readonly Label _minimumValue = new();
    private readonly Label _bulkValue = new();
    private readonly Label _message = new();
    private readonly Button? _edit;
    private ItemEditModel? _model;

    /// <summary>True when the item was saved from the Item Editor, so the caller can refresh.</summary>
    public bool Changed { get; private set; }

    public ItemDetailsForm(InventoryService service, StockItemRow row, IReadOnlyList<string> categories, bool canEdit)
    {
        _service = service;
        _row = row;
        _categories = categories;

        Name = "ItemDetailsForm";
        Text = "Item Details";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(768, 500);
        BackColor = Theme.White;
        Font = Theme.Body();

        _minimumValue.Text = "Loading...";
        _minimumValue.ForeColor = Theme.Muted;
        _bulkValue.Text = "Loading...";
        _bulkValue.ForeColor = Theme.Muted;

        // Footer: web order is Close, then Edit Item on the right. Right-docked controls stack from the first added.
        Panel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 68,
            Padding = new Padding(28, 14, 28, 14),
            BackColor = Theme.White,
        };

        if (canEdit)
        {
            _edit = new Button { Name = "ItemDetailsEdit", Text = "Edit Item", Dock = DockStyle.Right, Width = 130 };
            Theme.StylePrimary(_edit);
            Theme.Round(_edit, 8);
            _edit.Click += Edit_Click;
            footer.Controls.Add(_edit);
        }

        Button close = new() { Name = "ItemDetailsClose", Text = "Close", Dock = DockStyle.Right, Width = 110, Margin = new Padding(0, 0, 12, 0) };
        Theme.StyleSecondary(close);
        Theme.Round(close, 8);
        close.Click += (_, _) => DialogResult = DialogResult.Cancel;
        CancelButton = close;
        footer.Controls.Add(close);

        _message.Dock = DockStyle.Fill;
        _message.ForeColor = Theme.Danger;
        _message.TextAlign = ContentAlignment.MiddleLeft;
        _message.Font = Theme.Body(Theme.TextSm);
        footer.Controls.Add(_message);

        // Body: fixed rows, so nothing overlaps.
        TableLayoutPanel body = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 8,
            BackColor = Theme.White,
            Padding = new Padding(28, 24, 28, 0),
            Margin = new Padding(0),
        };
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        body.Controls.Add(BuildHeader(), 0, 0);
        body.Controls.Add(Section("Stock Now"), 0, 2);
        body.Controls.Add(BuildStockCards(), 0, 3);
        body.Controls.Add(Section("Limits"), 0, 5);
        body.Controls.Add(BuildLimitCards(), 0, 6);

        // Add order: body fills first, then the footer at the bottom.
        Controls.Add(body);
        Controls.Add(footer);

        Shown += async (_, _) => await LoadLimitsAsync();
    }

    private Panel BuildHeader()
    {
        Panel header = new() { Dock = DockStyle.Fill, BackColor = Theme.White };

        Label code = new()
        {
            Location = new Point(0, 0),
            AutoSize = true,
            Text = _row.ItemCode,
            Font = Theme.Body(Theme.TextXs, FontStyle.Bold),
            ForeColor = Theme.Muted,
        };

        StatusPill pill = StatusFor(_row);
        pill.Location = new Point(712 - pill.Width, 14);
        pill.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        Label name = new()
        {
            Location = new Point(0, 18),
            Size = new Size(Math.Max(120, 712 - pill.Width - 16), 32),
            Text = _row.Name,
            Font = Theme.Body(18f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            AutoEllipsis = true,
        };

        Label category = new()
        {
            Location = new Point(0, 46),
            AutoSize = true,
            Text = string.IsNullOrWhiteSpace(_row.Category) ? "No category" : _row.Category,
            Font = Theme.Body(Theme.TextSm),
            ForeColor = Theme.Muted,
        };

        Panel divider = new() { Dock = DockStyle.Bottom, Height = 1, BackColor = Theme.Border };

        header.Controls.Add(divider);
        header.Controls.Add(code);
        header.Controls.Add(name);
        header.Controls.Add(category);
        header.Controls.Add(pill);
        return header;
    }

    /// <summary>Status pill with the same colors as the list (web badge classes): 10% and 20% tints, gray for inactive.</summary>
    private static StatusPill StatusFor(StockItemRow row)
    {
        if (!row.Active)
        {
            return new StatusPill("Inactive", Theme.Muted, Theme.Border);
        }

        return row.Level switch
        {
            StockLevel.Available => new StatusPill("Available", Theme.Teal, Theme.Tint(Theme.Teal, 0.10f)),
            StockLevel.LowStock => new StatusPill("Low Stock", Theme.Ink, Theme.Tint(Theme.Sun, 0.20f)),
            _ => new StatusPill("Out of Stock", Theme.Danger, Theme.Tint(Theme.Danger, 0.10f)),
        };
    }

    private Label Section(string text) => new()
    {
        Dock = DockStyle.Fill,
        Text = text,
        Font = Theme.Body(Theme.TextSm, FontStyle.Bold),
        ForeColor = Theme.Ink,
        TextAlign = ContentAlignment.BottomLeft,
    };

    private TableLayoutPanel BuildStockCards()
    {
        string unit = _row.UnitName;
        Color availableTone = !_row.Active ? Theme.Muted
            : _row.Level == StockLevel.OutOfStock ? Theme.Danger
            : _row.Level == StockLevel.LowStock ? Theme.ClayLink
            : Theme.Teal;

        TableLayoutPanel grid = CardGrid(3);
        grid.Controls.Add(StockCard("Usable Stock", ViewText.Number(_row.UsableQty), Theme.Ink, unit, rightGap: true), 0, 0);
        grid.Controls.Add(StockCard("Reserved", ViewText.Number(_row.ReservedQty), Theme.ClayLink, unit, rightGap: true), 1, 0);
        grid.Controls.Add(StockCard("Available", ViewText.Number(_row.AvailableQty), availableTone, unit, rightGap: false), 2, 0);
        return grid;
    }

    private TableLayoutPanel BuildLimitCards()
    {
        TableLayoutPanel grid = CardGrid(2);
        grid.Controls.Add(LimitCard("Low Stock Level", _minimumValue, rightGap: true), 0, 0);
        grid.Controls.Add(LimitCard("Bulk Limit", _bulkValue, rightGap: false), 1, 0);
        return grid;
    }

    private static TableLayoutPanel CardGrid(int columns)
    {
        TableLayoutPanel grid = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = columns,
            RowCount = 1,
            BackColor = Theme.White,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };

        for (int i = 0; i < columns; i++)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / columns));
        }

        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        return grid;
    }

    /// <summary>Web Stock Now card: sand background, centered label, large count, unit.</summary>
    private static Card StockCard(string label, string value, Color tone, string unit, bool rightGap)
    {
        Card card = new()
        {
            Dock = DockStyle.Fill,
            Radius = 12,
            BackColor = Theme.Sand,
            BorderColor = Theme.Sand,
            Margin = new Padding(0, 0, rightGap ? 12 : 0, 0),
            Padding = Padding.Empty,
        };

        TableLayoutPanel inner = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Theme.Sand,
            Padding = new Padding(8, 10, 8, 10),
        };
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));

        inner.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = label,
            Font = Theme.Body(Theme.TextSm),
            ForeColor = Theme.Muted,
            BackColor = Theme.Sand,
            TextAlign = ContentAlignment.MiddleCenter,
        }, 0, 0);

        inner.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = value,
            Font = Theme.Body(Theme.Text3xl, FontStyle.Bold),
            ForeColor = tone,
            BackColor = Theme.Sand,
            TextAlign = ContentAlignment.MiddleCenter,
        }, 0, 1);

        inner.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = unit,
            Font = Theme.Body(Theme.TextXs),
            ForeColor = Theme.Muted,
            BackColor = Theme.Sand,
            TextAlign = ContentAlignment.MiddleCenter,
        }, 0, 2);

        card.Controls.Add(inner);
        return card;
    }

    /// <summary>Web Limits card: white with a gray border, label on top, value below.</summary>
    private static Card LimitCard(string label, Label value, bool rightGap)
    {
        Card card = new()
        {
            Dock = DockStyle.Fill,
            Radius = 12,
            Margin = new Padding(0, 0, rightGap ? 12 : 0, 0),
            Padding = Padding.Empty,
        };

        TableLayoutPanel inner = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Theme.White,
            Padding = new Padding(16, 12, 16, 12),
        };
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        inner.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = label,
            Font = Theme.Body(Theme.TextSm, FontStyle.Bold),
            ForeColor = Theme.Ink,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.MiddleLeft,
        }, 0, 0);

        value.Dock = DockStyle.Fill;
        value.Font = Theme.Body(18f, FontStyle.Bold);
        value.BackColor = Theme.White;
        value.TextAlign = ContentAlignment.MiddleLeft;
        inner.Controls.Add(value, 0, 1);

        card.Controls.Add(inner);
        return card;
    }

    private async Task LoadLimitsAsync()
    {
        try
        {
            _model = await _service.GetItemForEditAsync(_row.ItemId, CancellationToken.None);

            if (IsDisposed)
            {
                return;
            }

            _minimumValue.Text = _model is not null && _model.MinimumQty > 0
                ? $"{ViewText.Number(_model.MinimumQty)} {_row.UnitName}"
                : NotSet;
            _minimumValue.ForeColor = _model is not null && _model.MinimumQty > 0 ? Theme.Ink : Theme.Muted;

            bool hasBulk = _model?.BulkThreshold is { } bulk && bulk > 0;
            _bulkValue.Text = hasBulk
                ? $"{ViewText.Number(_model!.BulkThreshold!.Value)} {_row.UnitName}"
                : NotSet;
            _bulkValue.ForeColor = hasBulk ? Theme.Ink : Theme.Muted;
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            _message.Text = ex.Message;
            _minimumValue.Text = NotSet;
            _bulkValue.Text = NotSet;
        }
    }

    private async void Edit_Click(object? sender, EventArgs e)
    {
        if (_edit is null)
        {
            return;
        }

        _edit.Enabled = false;
        _message.Text = string.Empty;

        try
        {
            ItemEditModel? model = _model ?? await _service.GetItemForEditAsync(_row.ItemId, CancellationToken.None);
            if (model is null)
            {
                _message.Text = "This item no longer exists.";
                return;
            }

            IReadOnlyList<UnitOption> units = await _service.GetUnitsAsync(CancellationToken.None);
            using ItemEditorForm editor = new(_service, units, _categories, model);

            if (editor.ShowDialog(this) == DialogResult.OK)
            {
                Changed = true;
                DialogResult = DialogResult.OK;
                Close();
            }
        }
        catch (ServiceException ex)
        {
            _message.Text = ex.Message;
        }
        finally
        {
            if (!IsDisposed)
            {
                _edit.Enabled = true;
            }
        }
    }
}
