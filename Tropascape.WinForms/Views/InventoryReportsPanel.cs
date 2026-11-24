using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Reports tab of the Inventory screen, laid out like Inventory.js (Reports pane):
/// a left "Inventory Reports" card (three tiles: Items, Low Stock, Out of Stock, then "What is in the files"),
/// and a right "Date Range" card (From and To dates in Philippine time, defaulting to the start of this month through today,
/// then Export PDF (red, with download icon) and Export Excel (green)). The file is built by InventoryService.ExportReportAsync.
/// </summary>
public sealed class InventoryReportsPanel : UserControl
{
    private readonly InventoryService _service;
    private readonly string _preparedBy;
    private readonly CancellationTokenSource _cancellation = new();

    private readonly Label _itemsValue = ValueLabel("ReportItemsValue", Theme.Ink);
    private readonly Label _lowValue = ValueLabel("ReportLowValue", Theme.ClayLink);
    private readonly Label _outValue = ValueLabel("ReportOutValue", Theme.Danger);

    private readonly DateTimePicker _from = new()
    {
        Name = "ReportFromPicker",
        AccessibleName = "Report from date",
        Format = DateTimePickerFormat.Short,
        Dock = DockStyle.Fill,
    };

    private readonly DateTimePicker _to = new()
    {
        Name = "ReportToPicker",
        AccessibleName = "Report to date",
        Format = DateTimePickerFormat.Short,
        Dock = DockStyle.Fill,
    };

    private readonly Label _range = new() { Name = "ReportRange", Dock = DockStyle.Fill, Font = Theme.Body(10f), ForeColor = Theme.Ink, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _message = new() { Name = "ReportMessage", Dock = DockStyle.Fill, Font = Theme.Body(9.5f), TextAlign = ContentAlignment.MiddleLeft };
    private readonly IconButton _pdf;
    private readonly IconButton _excel;

    public InventoryReportsPanel(InventoryService service, string preparedBy)
    {
        _service = service;
        // Profile display name, or the email when no name is on file. Never blank.
        _preparedBy = preparedBy;

        Name = "InventoryReportsPanel";
        Dock = DockStyle.Fill;
        BackColor = Theme.Cream;

        // Web: Export PDF has a download icon; Export Excel has none. Icons are set after the colors, so they match the text.
        _pdf = ExportButton("Export PDF");
        _pdf.Name = "ReportExportPdf";
        Theme.StyleSolid(_pdf, Theme.PdfRed);
        _pdf.SetIcon(Icons.Export);
        _pdf.Click += ExportPdf_Click;

        _excel = ExportButton("Export Excel");
        _excel.Name = "ReportExportExcel";
        Theme.StyleSolid(_excel, Theme.ExcelGreen);
        _excel.Click += ExportExcel_Click;

        DateOnly today = PhilippineClock.Today();
        _from.Value = new DateTime(today.Year, today.Month, 1);
        _to.Value = today.ToDateTime(TimeOnly.MinValue);
        _from.ValueChanged += (_, _) => UpdateRange();
        _to.ValueChanged += (_, _) => UpdateRange();
        UpdateRange();

        BuildLayout();
        Load += async (_, _) => await LoadSummaryAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cancellation.Cancel();
            _cancellation.Dispose();
        }

        base.Dispose(disposing);
    }

    private void BuildLayout()
    {
        // Web grid: lg:grid-cols-5, the report card spans 3 columns, the date card spans 2, with a 24 px gap (gap-6)
        TableLayoutPanel body = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.Cream,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60F));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        body.Controls.Add(BuildReportCard(), 0, 0);
        body.Controls.Add(BuildDateRangeCard(), 1, 0);
        Controls.Add(body);
    }

    /// <summary>Web "Inventory Reports" card: title, three tiles, and "What is in the files".</summary>
    private Card BuildReportCard()
    {
        Card card = new() { Dock = DockStyle.Fill, Radius = 12, Padding = Padding.Empty, Margin = new Padding(0, 0, 12, 0) };

        // Rows: title, gap, tiles, gap, heading, three description lines, spare
        TableLayoutPanel inner = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 9,
            BackColor = Theme.White,
            Margin = new Padding(0),
            Padding = new Padding(24),
        };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));     // 0 title
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));     // 1 gap
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));     // 2 tiles
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));     // 3 gap
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));     // 4 "What is in the files"
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));     // 5 Current Stock
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));     // 6 Low Stock
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));     // 7 Stock Changes
        inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));    // 8 spare

        Label title = new()
        {
            Dock = DockStyle.Fill,
            Text = "Inventory Reports",
            Font = Theme.Body(18f, FontStyle.Bold), // web text-2xl
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        inner.Controls.Add(title, 0, 0);

        TableLayoutPanel tiles = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Theme.White,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        for (int i = 0; i < 3; i++)
        {
            tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / 3));
        }

        tiles.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        tiles.Controls.Add(Tile("Items", _itemsValue, lastInRow: false), 0, 0);
        tiles.Controls.Add(Tile("Low Stock", _lowValue, lastInRow: false), 1, 0);
        tiles.Controls.Add(Tile("Out of Stock", _outValue, lastInRow: true), 2, 0);
        inner.Controls.Add(tiles, 0, 2);

        Label heading = new()
        {
            Dock = DockStyle.Fill,
            Text = "What is in the files",
            Font = Theme.Body(10.5f, FontStyle.Bold), // web text-sm font-semibold
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        inner.Controls.Add(heading, 0, 4);

        inner.Controls.Add(DescriptionLine("Current Stock: stock levels for every item, including inactive items."), 0, 5);
        inner.Controls.Add(DescriptionLine("Low Stock: items at or below their Low Stock Level, and items that are out of stock."), 0, 6);
        inner.Controls.Add(DescriptionLine("Stock Changes: every stock movement in the date range you choose."), 0, 7);

        Panel panel = new() { Dock = DockStyle.Fill, BackColor = Theme.White };
        panel.Controls.Add(inner);
        card.Controls.Add(panel);
        return card;
    }

    /// <summary>Web "Date Range" card: From and To, the range text, then the two export buttons.</summary>
    private Card BuildDateRangeCard()
    {
        Card card = new() { Dock = DockStyle.Fill, Radius = 12, Padding = Padding.Empty, Margin = new Padding(12, 0, 0, 0) };

        // Rows: title, gap, captions, pickers, gap, range, gap, buttons, message, spare
        TableLayoutPanel inner = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 10,
            BackColor = Theme.White,
            Margin = new Padding(0),
            Padding = new Padding(24),
        };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));    // 0 title
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));    // 1 gap
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));    // 2 captions
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));    // 3 date pickers
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 12));    // 4 gap
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));    // 5 range text
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));    // 6 gap
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));    // 7 export buttons
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));    // 8 message
        inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // 9 spare

        Label title = new()
        {
            Dock = DockStyle.Fill,
            Text = "Date Range",
            Font = Theme.Body(13.5f, FontStyle.Bold), // web text-lg
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        inner.Controls.Add(title, 0, 0);
        inner.SetColumnSpan(title, 2);

        inner.Controls.Add(Caption("From"), 0, 2);
        inner.Controls.Add(Caption("To"), 1, 2);
        inner.Controls.Add(_from, 0, 3);
        _to.Margin = new Padding(12, 0, 0, 0);
        inner.Controls.Add(_to, 1, 3);

        inner.Controls.Add(_range, 0, 5);
        inner.SetColumnSpan(_range, 2);

        _pdf.Margin = new Padding(0);
        _excel.Margin = new Padding(12, 0, 0, 0);
        inner.Controls.Add(_pdf, 0, 7);
        inner.Controls.Add(_excel, 1, 7);

        inner.Controls.Add(_message, 0, 8);
        inner.SetColumnSpan(_message, 2);

        Panel panel = new() { Dock = DockStyle.Fill, BackColor = Theme.White };
        panel.Controls.Add(inner);
        card.Controls.Add(panel);
        return card;
    }

    /// <summary>A web stat tile: a sand box with a small muted caption on top and a large bold number.</summary>
    private static Panel Tile(string caption, Label value, bool lastInRow)
    {
        Panel tile = new()
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Sand,
            Margin = lastInRow ? new Padding(0) : new Padding(0, 0, 12, 0),
            Padding = new Padding(12),
        };

        // Fill first, then the caption at the top (the last-added control docks first)
        tile.Controls.Add(value);
        tile.Controls.Add(new Label
        {
            Dock = DockStyle.Top,
            Height = 22,
            Text = caption,
            Font = Theme.Body(Theme.TextXs),
            ForeColor = Theme.Muted,
            TextAlign = ContentAlignment.MiddleCenter,
        });
        return tile;
    }

    private static Label ValueLabel(string name, Color color) => new()
    {
        Name = name,
        Dock = DockStyle.Fill,
        Text = "-",
        TextAlign = ContentAlignment.MiddleCenter,
        Font = Theme.Body(Theme.Text3xl, FontStyle.Bold),
        ForeColor = color,
        BackColor = Theme.Sand,
    };

    private static Label DescriptionLine(string text) => new()
    {
        Dock = DockStyle.Fill,
        Text = text,
        Font = Theme.Body(10f),
        ForeColor = Theme.Muted,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    private static Label Caption(string text) => new()
    {
        Dock = DockStyle.Fill,
        Text = text,
        Font = Theme.Body(9.5f, FontStyle.Bold),
        ForeColor = Theme.Ink,
        TextAlign = ContentAlignment.MiddleLeft,
    };

    /// <summary>Export button: web rounded-md, px-5 py-3, filled with a brand color (the caller sets the color).</summary>
    private static IconButton ExportButton(string text)
    {
        IconButton button = new()
        {
            Text = text,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
        };

        Theme.Round(button, Theme.RadiusControl);
        return button;
    }

    private void UpdateRange()
    {
        DateOnly from = DateOnly.FromDateTime(_from.Value);
        DateOnly to = DateOnly.FromDateTime(_to.Value);
        _range.Text = from > to
            ? "The From date is after the To date."
            : $"{from.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)} to {to.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
    }

    private void ShowMessage(string text, bool isError)
    {
        _message.Text = text;
        _message.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    private async Task LoadSummaryAsync()
    {
        try
        {
            ReportSummary summary = await _service.GetReportSummaryAsync(_cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            _itemsValue.Text = summary.Items.ToString(CultureInfo.InvariantCulture);
            _lowValue.Text = summary.LowStock.ToString(CultureInfo.InvariantCulture);
            _outValue.Text = summary.OutOfStock.ToString(CultureInfo.InvariantCulture);
        }
        catch (OperationCanceledException)
        {
            // The panel closed while loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            ShowMessage(ex.Message, isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            ShowMessage("Could not load the report summary.", isError: true);
        }
    }

    private async void ExportPdf_Click(object? sender, EventArgs e)
    {
        await ExportAsync("pdf", "PDF file (*.pdf)|*.pdf", "pdf");
    }

    private async void ExportExcel_Click(object? sender, EventArgs e)
    {
        await ExportAsync("excel", "Excel workbook (*.xlsx)|*.xlsx", "xlsx");
    }

    private async Task ExportAsync(string format, string filter, string extension)
    {
        DateOnly from = DateOnly.FromDateTime(_from.Value);
        DateOnly to = DateOnly.FromDateTime(_to.Value);

        if (from > to)
        {
            ShowMessage("Check the From and To dates.", isError: true);
            return;
        }

        using SaveFileDialog dialog = new()
        {
            Title = "Save Inventory Report",
            Filter = filter,
            FileName = $"inventory-reports-{PhilippineClock.Today():yyyy-MM-dd}.{extension}",
        };

        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        _pdf.Enabled = false;
        _excel.Enabled = false;

        try
        {
            await _service.ExportReportAsync(format, from, to, dialog.FileName, _preparedBy, _cancellation.Token);
            ShowMessage($"Saved {Path.GetFileName(dialog.FileName)}.", isError: false);
        }
        catch (OperationCanceledException)
        {
            // The panel closed while the file was being written.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            ShowMessage(ex.Message, isError: true);
        }
        catch (IOException) when (!IsDisposed)
        {
            ShowMessage("Could not save the file. Check the folder and try again.", isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            ShowMessage("Could not create the report. Try again.", isError: true);
        }
        finally
        {
            if (!IsDisposed)
            {
                _pdf.Enabled = true;
                _excel.Enabled = true;
            }
        }
    }
}
