using System.Data;
using System.Drawing;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Batch breakdown for one item, opened by double-clicking a row in the Inventory list.
/// Web style: heading, an item summary line (code, category, unit), a card with the batch table, and a Close button.
/// A batch is "Usable" only when it is available and not expired (Philippine date).
/// </summary>
public sealed class BatchBreakdownForm : Form
{
    private readonly InventoryService _service;
    private readonly Guid _itemId;
    private readonly GridHost _host = new();

    public BatchBreakdownForm(InventoryService service, Guid itemId, string itemName, string summary = "")
    {
        _service = service;
        _itemId = itemId;

        Name = "BatchBreakdownForm";
        Text = "Batches";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(820, 520);
        MinimumSize = new Size(640, 400);
        BackColor = Theme.White;
        ShowInTaskbar = false;
        Font = Theme.Body();

        _host.Grid.MarkTwoLineColumn("BATCH / EXPIRY");
        _host.Grid.MarkStatusColumn("STATUS", BatchStatusColors);

        Label heading = new()
        {
            Name = "BatchHeading",
            Dock = DockStyle.Top,
            Height = 60,
            Text = $"Batches for {itemName}",
            Font = Theme.Body(18f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            BackColor = Theme.White,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(24, 20, 24, 0),
        };

        Label summaryLine = new()
        {
            Name = "BatchSummary",
            Dock = DockStyle.Top,
            Height = 36,
            Text = summary,
            ForeColor = Theme.Muted,
            Font = Theme.Body(Theme.TextSm),
            BackColor = Theme.White,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(24, 0, 24, 0),
            Visible = summary.Length > 0,
        };

        // Footer: 68 px, 24 px padding, Close on the right (web modal footer).
        Panel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 68,
            Padding = new Padding(24, 14, 24, 14),
            BackColor = Theme.White,
        };

        Button close = new() { Name = "BatchClose", Text = "Close", Dock = DockStyle.Right, Width = 110 };
        Theme.StyleSecondary(close);
        Theme.Round(close, 8);
        close.Click += (_, _) => Close();
        CancelButton = close;
        footer.Controls.Add(close);

        // Card (web rounded-xl border white) holds the paged batch table with 24 px side margins.
        Card card = new()
        {
            Dock = DockStyle.Fill,
            Radius = 12,
            BackColor = Theme.White,
            BorderColor = Theme.Border,
            Padding = Padding.Empty,
            Margin = new Padding(24, 12, 24, 16),
        };
        card.Controls.Add(_host);

        Controls.Add(card);
        Controls.Add(footer);
        Controls.Add(summaryLine);
        Controls.Add(heading);

        Shown += async (_, _) => await LoadAsync();
    }

    /// <summary>Web status badges: Usable teal at 10%, Expired danger at 10%, anything else gray-200 with muted text.</summary>
    private static (Color Fore, Color Back) BatchStatusColors(string text) => text switch
    {
        "Usable" => (Theme.Teal, Theme.Tint(Theme.Teal, 0.10f)),
        "Expired" => (Theme.Danger, Theme.Tint(Theme.Danger, 0.10f)),
        _ => (Theme.Muted, Theme.Border),
    };

    private async Task LoadAsync()
    {
        try
        {
            IReadOnlyList<BatchStockRow> rows = await _service.GetBatchBreakdownAsync(_itemId);

            if (!IsDisposed)
            {
                _host.ShowRows(BatchTable(rows), "This item has no batches yet.");
            }
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            _host.ShowMessage(ex.Message, isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            _host.ShowMessage("Could not load batches. Try again.", isError: true);
        }
    }

    private static DataTable BatchTable(IEnumerable<BatchStockRow> rows)
    {
        DateOnly today = PhilippineClock.Today();
        DataTable table = ViewText.NewTable("BATCH / EXPIRY", "ON HAND", "RESERVED", "STATUS");

        foreach (BatchStockRow row in rows)
        {
            string expiry = row.ExpiryDate is { } date
                ? $"Expires {ViewText.DateText(date)}"
                : "No expiry date";

            string status = row.Usable
                ? "Usable"
                : row.ExpiryDate is { } expired && expired < today
                    ? "Expired"
                    : ViewText.Title(row.Status);

            table.Rows.Add(
                $"{row.BatchNumber}\n{expiry}",
                ViewText.Number(row.QtyOnHand),
                ViewText.Number(row.ReservedQty),
                status);
        }

        return table;
    }
}
