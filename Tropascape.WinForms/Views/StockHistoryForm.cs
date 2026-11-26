using System.Data;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Stock history for one item: every movement, newest first. Read-only.
/// Source labels follow the web app's wording (Delivery, Customer Order, Stock Corrections, Disposal, Stock Count).
/// </summary>
public sealed class StockHistoryForm : Form
{
    private static readonly Dictionary<string, string> SourceLabels = new(StringComparer.Ordinal)
    {
        ["inventory_adjustment"] = "Stock Corrections",
        ["delivery_line"] = "Delivery",
        ["requisition_line"] = "Customer Order",
        ["disposal"] = "Disposal",
        ["stocktaking"] = "Stock Count",
    };

    private readonly InventoryService _service;
    private readonly Guid _itemId;
    private readonly string _unit;
    private readonly GridHost _host = new();

    public StockHistoryForm(InventoryService service, Guid itemId, string itemName, string unit)
    {
        _service = service;
        _itemId = itemId;
        _unit = unit;
        _host.Grid.MarkToneColumn("CHANGE", ChangeColor);

        Text = "Stock History";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Size = new Size(980, 560);
        MinimumSize = new Size(760, 420);
        BackColor = Theme.Cream;
        Font = Theme.Body();

        Label title = new()
        {
            Dock = DockStyle.Top,
            Height = 56,
            Text = $"{itemName} · Stock History",
            Font = Theme.Body(18f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            BackColor = Theme.Cream,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(24, 0, 0, 0),
        };

        Panel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            Padding = new Padding(24, 12, 24, 12),
            BackColor = Theme.Cream,
        };

        Button close = new() { Text = "Close", Dock = DockStyle.Right, Width = 120 };
        Theme.StyleSecondary(close);
        Theme.Round(close, 8);
        close.Click += (_, _) => Close();
        CancelButton = close;
        footer.Controls.Add(close);

        Card body = PageLayout.CreateBody();
        body.Margin = new Padding(24, 16, 24, 0);
        body.Controls.Add(_host);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(title);

        Shown += async (_, _) => await LoadAsync();
    }

    /// <summary>Web change colors: a positive change is teal (text-teal), anything else is red (text-danger).</summary>
    private static Color ChangeColor(string text) => text.StartsWith('+') ? Theme.Teal : Theme.Danger;

    /// <summary>Web change text: "+" for a positive change, "−" (minus sign) otherwise, then the amount and unit.</summary>
    private string SignedChange(decimal qty)
    {
        string sign = qty > 0 ? "+" : "−";
        string amount = Math.Abs(qty).ToString("#,##0.####", CultureInfo.InvariantCulture);
        return $"{sign}{amount} {_unit}";
    }

    private async Task LoadAsync()
    {
        try
        {
            IReadOnlyList<StockHistoryRow> rows = await _service.GetStockHistoryAsync(_itemId);

            if (IsDisposed)
            {
                return;
            }

            DataTable table = ViewText.NewTable("DATE AND TIME", "SOURCE", "DONE BY", "BATCH AND EXPIRY", "CHANGE");

            foreach (StockHistoryRow row in rows)
            {
                string source = SourceLabels.TryGetValue(row.SourceType, out string? label)
                    ? label
                    : ViewText.Title(row.SourceType);

                string batch = row.BatchNumber is null
                    ? "No specific batch"
                    : row.ExpiryDate is { } expiry
                        ? $"{row.BatchNumber} (expires {ViewText.DateText(expiry)})"
                        : row.BatchNumber;

                table.Rows.Add(
                    ViewText.DateTimeText(row.OccurredAt),
                    source,
                    string.IsNullOrWhiteSpace(row.ActorName) ? "Not recorded" : row.ActorName,
                    batch,
                    SignedChange(row.Qty));
            }

            _host.ShowRows(table, "No stock changes yet.");
        }
        catch (ServiceException ex)
        {
            _host.ShowMessage(ex.Message, isError: true);
        }
    }
}
