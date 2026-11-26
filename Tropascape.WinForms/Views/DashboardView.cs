using System.Data;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Dashboard screen: a header with the Weekly Summary export, five KPI cards in the Requisition style, and four tabs in one card.
/// Each tab has a footer button that opens the related module. Loads asynchronously from DashboardService.
/// Loading and failures are shown inside each tab, so the layout never blocks.
/// </summary>
public sealed class DashboardView : UserControl, IReloadableView
{
    private const string RequisitionsTab = "Recent Requisitions";
    private const string AlertsTab = "Low Stock Alerts";
    private const string DeliveriesTab = "Delivery Overview";
    private const string ActivitiesTab = "Recent Activities";
    private const string LoadError = "Could not load the dashboard. Try again.";

    // Footer button per tab, in the same order as the tabs. A null module hides the button.
    private static readonly (string Text, string? Module)[] Footers =
    [
        ("All Requests ↗", "Requisition"),
        ("View Inventory ↗", "Inventory"),
        ("View All ↗", "Delivery"),
        ("", null),
    ];

    private readonly DashboardService _service;
    private readonly CancellationTokenSource _cancellation = new();
    private DashboardSnapshot? _snapshot;

    /// <summary>Raised with the module name ("Requisition", "Inventory", "Delivery") when a footer button is clicked.</summary>
    public event EventHandler<string>? NavigateRequested;

    private readonly KpiCard _totalInventory = new("Total Inventory", "0", Icons.Box);
    private readonly KpiCard _lowStock = new("Low Stock", "0", Icons.Alert);
    private readonly KpiCard _pendingRequisitions = new("Pending Requisitions", "0", Icons.Requisition);
    private readonly KpiCard _pendingPo = new("Pending PO", "0", Icons.Purchasing);
    private readonly KpiCard _ongoingDeliveries = new("Ongoing Deliveries", "0", Icons.Delivery);

    private readonly TabStripBar _tabs = new() { Dock = DockStyle.Top };
    private readonly GridHost _requisitions = new();
    private readonly GridHost _alerts = new();
    private readonly GridHost _deliveries = new();
    private readonly GridHost _activities = new();
    private readonly GridHost[] _hosts;

    private readonly Button _weeklySummary = MakeButton("↓ Weekly Summary", primary: true, width: 200);
    private readonly Button _footerAction = MakeButton("All Requests ↗", primary: false, width: 180);
    private readonly Panel _footer = new()
    {
        Dock = DockStyle.Bottom,
        Height = 64,
        BackColor = Theme.White,
        Padding = new Padding(16, 12, 16, 12),
    };

    public DashboardView(DashboardService service)
    {
        _service = service;
        _hosts = [_requisitions, _alerts, _deliveries, _activities];

        Dock = DockStyle.Fill;
        BackColor = Theme.Cream;
        AutoScaleMode = AutoScaleMode.None;

        _requisitions.Grid.MarkTwoLineColumn("REQUEST / REQUESTER");
        _requisitions.Grid.MarkStatusColumn("STATUS");
        _alerts.Grid.MarkTwoLineColumn("ITEM / CODE");
        _alerts.Grid.MarkStatusColumn("STATUS");
        _deliveries.Grid.MarkTwoLineColumn("DELIVERY / PO");
        _deliveries.Grid.MarkStatusColumn("STATE");

        _tabs.SetTabs(RequisitionsTab, AlertsTab, DeliveriesTab, ActivitiesTab);
        _tabs.SelectionChanged += (_, _) => ShowSelectedTab();

        _weeklySummary.Click += (_, _) => ExportWeeklySummary();
        _footerAction.Dock = DockStyle.Left;
        _footerAction.Click += (_, _) =>
        {
            if (_footerModule is { } module)
            {
                NavigateRequested?.Invoke(this, module);
            }
        };

        // Card body: tabs on top, footer at the bottom, grids fill the rest. Fill is added first.
        // Card border stays the default gray (web ui.js CLASSES.card: rounded-xl border-gray-200)
        Card body = PageLayout.CreateBody();

        foreach (GridHost host in _hosts)
        {
            host.Dock = DockStyle.Fill;
            body.Controls.Add(host);
        }

        _footer.Controls.Add(_footerAction);
        body.Controls.Add(_footer);
        body.Controls.Add(_tabs);

        Controls.Add(body);
        Controls.Add(BuildStats());
        Controls.Add(BuildHeader());

        ShowSelectedTab();
    }

    private string? _footerModule;

    /// <summary>Loads the dashboard figures. Called by MainForm on first show, at sign-in preload, and after a write.</summary>
    public Task ReloadAsync() => RefreshAsync();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cancellation.Cancel();
            _cancellation.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Five KPI cards in the Requisition style (title above a bold count), in one row under the header.</summary>
    private Control BuildStats()
    {
        TableLayoutPanel stats = PageLayout.KpiStrip(_totalInventory, _lowStock, _pendingRequisitions, _pendingPo, _ongoingDeliveries);

        // Same spacing as the Requisition KPI row: 14px above, 76px cards, 16px below
        Panel holder = new()
        {
            Dock = DockStyle.Top,
            Height = 106,
            BackColor = Theme.Cream,
            Padding = new Padding(0, 14, 0, 16),
        };
        holder.Controls.Add(stats);
        return holder;
    }

    private Panel BuildHeader()
    {
        Panel header = new() { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Cream };

        Label title = new()
        {
            Dock = DockStyle.Fill,
            Text = "Dashboard",
            Font = Theme.Body(26f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.Cream,
        };

        // Right panel keeps the button 38px tall, vertically centred in the 56px header.
        Panel right = new()
        {
            Dock = DockStyle.Right,
            Width = 200,
            BackColor = Theme.Cream,
            Padding = new Padding(0, 9, 0, 9),
        };

        _weeklySummary.Dock = DockStyle.Fill;
        right.Controls.Add(_weeklySummary);

        header.Controls.Add(title);
        header.Controls.Add(right);
        return header;
    }

    private void ShowSelectedTab()
    {
        for (int i = 0; i < _hosts.Length; i++)
        {
            _hosts[i].Visible = i == _tabs.SelectedIndex;
        }

        (string text, string? module) = Footers[_tabs.SelectedIndex];
        _footerModule = module;
        _footerAction.Text = text;
        _footer.Visible = module is not null;
    }

    private async Task RefreshAsync()
    {
        try
        {
            DashboardSnapshot snapshot = await _service.LoadAsync(_cancellation.Token);

            if (!IsDisposed)
            {
                ApplySnapshot(snapshot);
            }
        }
        catch (OperationCanceledException)
        {
            // The view was closed while loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            ShowFailure(ex.Message);
        }
        catch (Exception) when (!IsDisposed)
        {
            ShowFailure(LoadError);
        }
    }

    private void ApplySnapshot(DashboardSnapshot snapshot)
    {
        _snapshot = snapshot;
        DashboardKpis kpis = snapshot.Kpis;

        _totalInventory.SetValue(kpis.TotalItems.ToString(CultureInfo.InvariantCulture));
        _lowStock.SetValue(kpis.LowStockItems.ToString(CultureInfo.InvariantCulture), alert: kpis.LowStockItems > 0);
        _pendingRequisitions.SetValue(kpis.PendingRequisitions.ToString(CultureInfo.InvariantCulture));
        _pendingPo.SetValue(kpis.PendingPurchaseOrders.ToString(CultureInfo.InvariantCulture));
        _ongoingDeliveries.SetValue(kpis.OngoingDeliveries.ToString(CultureInfo.InvariantCulture));

        _requisitions.ShowRows(RequisitionTable(snapshot.RecentRequisitions), "No requisitions have been submitted yet.");
        _alerts.ShowRows(AlertTable(snapshot.LowStockAlerts), "No items are below their minimum stock.");
        _deliveries.ShowRows(DeliveryTable(snapshot.Deliveries), "No deliveries have been recorded yet.");
        _activities.ShowRows(ActivityTable(snapshot.Activities), "No activity recorded yet.");
    }

    private void ShowFailure(string message)
    {
        foreach (KpiCard value in new[] { _totalInventory, _lowStock, _pendingRequisitions, _pendingPo, _ongoingDeliveries })
        {
            value.SetValue("-");
        }

        foreach (GridHost host in _hosts)
        {
            host.ShowMessage(message, isError: true);
        }
    }

    // ---------- Weekly Summary export ----------

    /// <summary>
    /// Saves the Weekly Summary as a PDF with the same sections as the web app (Dashboard.js downloadWeeklySummary).
    /// Counts and records are read at the time of download.
    /// </summary>
    private async void ExportWeeklySummary()
    {
        if (_snapshot is null)
        {
            FeedbackDialog.Show(FindForm(), "Weekly Summary", "The summary is available after the dashboard finishes loading.", isError: false);
            return;
        }

        using SaveFileDialog dialog = new()
        {
            Title = "Save Weekly Summary",
            Filter = "PDF file (*.pdf)|*.pdf",
            FileName = "Weekly-Summary-" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".pdf",
        };

        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        try
        {
            WeeklySummaryData records = await _service.LoadWeeklySummaryAsync(_cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            InventoryReportWriter.WritePdf(BuildWeeklySummary(records, _snapshot.Kpis, _service.PreparedBy), dialog.FileName);
            FeedbackDialog.Show(FindForm(), "Weekly Summary", "Weekly summary saved.", isError: false);
        }
        catch (OperationCanceledException)
        {
            // The dashboard closed while the summary was being written.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            FeedbackDialog.Show(FindForm(), "Weekly Summary", ex.Message, isError: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FeedbackDialog.Show(FindForm(), "Weekly Summary", "Could not save the summary. Check the folder and try again.", isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            FeedbackDialog.Show(FindForm(), "Weekly Summary", "Could not create the summary. Try again.", isError: true);
        }
    }

    /// <summary>The PDF sections in the web's order and wording (Dashboard.js downloadWeeklySummary).</summary>
    private static InventoryReportWriter.Data BuildWeeklySummary(WeeklySummaryData d, DashboardKpis k, string preparedBy)
    {
        const string dash = "—";

        List<IReadOnlyList<object?>> summary =
        [
            new object?[] { "Inventory", "Active Inventory Items", k.TotalItems },
            new object?[] { "Inventory", "Low Stock Items (Low or Out of Stock)", d.Stock.Count },
            new object?[] { "Requisitions", "Waiting for Approval", d.PendingRequisitions.Count },
            new object?[] { "Purchasing", "Open Purchase Orders", d.OpenOrders.Count },
            new object?[] { "Purchasing", "Awaiting Supplier Confirmation", d.OpenOrders.Count(o => o.Issued) },
            new object?[] { "Delivery", "Deliveries in Progress", d.DeliveriesInProgress.Count },
            new object?[] { "Delivery", "Open Discrepancies", d.OpenDiscrepancies.Count },
        ];

        List<IReadOnlyList<object?>> stock = d.Stock.Select(s => (IReadOnlyList<object?>)new object?[]
        {
            $"{s.Item} ({s.ItemCode})",
            string.IsNullOrWhiteSpace(s.Category) ? dash : s.Category,
            Qty(s.Available, s.Unit),
            Qty(s.Minimum, s.Unit),
            string.IsNullOrWhiteSpace(s.Suppliers) ? "No supplier yet" : s.Suppliers,
            s.Out ? "Out of Stock" : "Low Stock",
        }).ToList();

        List<IReadOnlyList<object?>> pending = d.PendingRequisitions.Select(r => (IReadOnlyList<object?>)new object?[]
        {
            r.Code, r.Requester, r.Item, Qty(r.Qty, r.Unit), Stamp(r.SubmittedAt),
        }).ToList();

        List<IReadOnlyList<object?>> recent = d.RecentRequisitions.Select(r => (IReadOnlyList<object?>)new object?[]
        {
            r.Code, r.Requester, r.Item, Qty(r.Qty, r.Unit), ViewText.Title(r.Status), Stamp(r.SubmittedAt),
        }).ToList();

        List<IReadOnlyList<object?>> orders = d.OpenOrders.Select(o => (IReadOnlyList<object?>)new object?[]
        {
            o.PoCode,
            o.Supplier,
            ViewText.Title(o.Status) + (o.Urgent ? " · Urgent" : string.Empty),
            Day(o.IssuedAt),
            Day(o.PromisedAt),
            o.Items,
            "PHP " + o.Total.ToString("#,##0.00", CultureInfo.InvariantCulture),
        }).ToList();

        List<IReadOnlyList<object?>> inProgress = d.DeliveriesInProgress.Select(x => DeliveryRow(x)).ToList();
        List<IReadOnlyList<object?>> completed = d.DeliveriesCompleted.Select(x => DeliveryRow(x)).ToList();

        List<IReadOnlyList<object?>> discrepancies = d.OpenDiscrepancies.Select(x => (IReadOnlyList<object?>)new object?[]
        {
            x.DeliveryCode,
            x.PoCode,
            x.Item,
            ViewText.Title(x.Type),
            Qty(x.Qty, x.Unit),
            string.IsNullOrWhiteSpace(x.Description) ? dash : x.Description,
        }).ToList();

        string[] deliveryHeader = { "Delivery", "Purchase Order", "Supplier", "Status", "Received", "Received By" };
        float[] deliveryWidths = { 1.2f, 1.2f, 2f, 1.1f, 1.8f, 1.6f };

        List<InventoryReportWriter.Section> sections =
        [
            new("Summary", new[] { "Area", "Measure", "Count" }, new[] { 2f, 7f, 1.2f }, new[] { 2 }, summary, "No counts."),
            new("Low and Out of Stock Items", new[] { "Item", "Category", "Available", "Low Stock Level", "Supplier", "Status" },
                new[] { 2.6f, 1.2f, 1.1f, 1.1f, 2f, 1.1f }, Array.Empty<int>(), stock, "Nothing is low or out of stock."),
            new("Requisitions Waiting for Approval", new[] { "Request", "Requester", "Item", "Quantity", "Submitted" },
                new[] { 2f, 1.6f, 2.6f, 1f, 1.8f }, Array.Empty<int>(), pending, "No requisitions are waiting for approval."),
            new("Requisitions Submitted in the Last 7 Days", new[] { "Request", "Requester", "Item", "Quantity", "Status", "Submitted" },
                new[] { 2f, 1.5f, 2.4f, 1f, 1.4f, 1.8f }, Array.Empty<int>(), recent, "No requisitions were submitted in the last 7 days."),
            new("Open Purchase Orders", new[] { "Purchase Order", "Supplier", "Status", "Issued", "Expected", "Items", "Total" },
                new[] { 1.1f, 1.5f, 1.5f, 1.2f, 1.2f, 3.4f, 1.3f }, new[] { 6 }, orders, "No purchase orders are open."),
            new("Deliveries in Progress", deliveryHeader, deliveryWidths, Array.Empty<int>(), inProgress, "No deliveries are in progress."),
            new("Deliveries Completed in the Last 7 Days", deliveryHeader, deliveryWidths, Array.Empty<int>(), completed, "No deliveries were completed in the last 7 days."),
            new("Open Delivery Discrepancies", new[] { "Delivery", "Purchase Order", "Item", "Type", "Quantity", "Description" },
                new[] { 1.1f, 1.2f, 2.4f, 1.1f, 1f, 2.8f }, Array.Empty<int>(), discrepancies, "No discrepancies are open."),
        ];

        return new InventoryReportWriter.Data(
            Printed: ViewText.DateTimeText(DateTimeOffset.UtcNow),
            PreparedBy: preparedBy,
            Subtitle: "Counts and records at the time of download. \"Last 7 Days\" covers the seven days before the date printed. Only records you are allowed to see are included.",
            Sections: sections,
            Title: "Weekly Summary");
    }

    private static IReadOnlyList<object?> DeliveryRow(WeeklyDelivery x) => new object?[]
    {
        x.Code, x.PoCode, x.Supplier, ViewText.Title(x.Status),
        x.ReceivedAt is { } at ? ViewText.DateTimeText(at) : "Not received",
        string.IsNullOrWhiteSpace(x.ReceivedBy) ? "Not recorded" : x.ReceivedBy,
    };

    private static string Qty(decimal value, string unit) =>
        $"{value.ToString("#,##0.####", CultureInfo.InvariantCulture)} {unit}";

    private static string Day(DateTimeOffset? value) =>
        value is { } t ? t.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : "—";

    private static string Stamp(DateTimeOffset? value) =>
        value is { } t ? ViewText.DateTimeText(t) : "Not recorded";

    // ---------- tables ----------

    private static DataTable RequisitionTable(IEnumerable<RecentRequisition> rows)
    {
        DataTable table = ViewText.NewTable("REQUEST / REQUESTER", "SUBMITTED", "ITEMS", "STATUS");

        foreach (RecentRequisition row in rows)
        {
            string submitted = row.SubmittedAt is { } at ? ViewText.DateTimeText(at) : "Not submitted";
            table.Rows.Add(
                $"{row.RequisitionCode}\n{row.RequesterName}",
                submitted,
                row.ItemCount.ToString(CultureInfo.InvariantCulture),
                ViewText.Title(row.Status));
        }

        return table;
    }

    private static DataTable AlertTable(IEnumerable<LowStockAlert> rows)
    {
        DataTable table = ViewText.NewTable("ITEM / CODE", "AVAILABLE", "MINIMUM", "STATUS");

        foreach (LowStockAlert row in rows)
        {
            table.Rows.Add(
                $"{row.ItemName}\n{row.ItemCode}",
                $"{ViewText.Number(row.AvailableQty)} {row.UnitName}",
                ViewText.Minimum(row.MinimumQty),
                ViewText.StockLevelText(row.Level));
        }

        return table;
    }

    private static DataTable DeliveryTable(IEnumerable<DeliveryOverviewRow> rows)
    {
        DataTable table = ViewText.NewTable("DELIVERY / PO", "SUPPLIER", "RECEIVED", "STATE");

        foreach (DeliveryOverviewRow row in rows)
        {
            table.Rows.Add(
                $"{row.DeliveryCode}\n{row.PoCode}",
                row.SupplierName,
                ViewText.DateTimeText(row.ReceivedAt),
                ViewText.Title(row.Status.ToString()));
        }

        return table;
    }

    private static DataTable ActivityTable(IEnumerable<ActivityRow> rows)
    {
        DataTable table = ViewText.NewTable("ACTION", "RECORD TYPE", "DONE BY", "DATE AND TIME");

        foreach (ActivityRow row in rows)
        {
            table.Rows.Add(
                ViewText.Title(row.Action),
                ViewText.Title(row.EntityType),
                string.IsNullOrWhiteSpace(row.ActorName) ? "Not recorded" : row.ActorName,
                ViewText.DateTimeText(row.OccurredAt));
        }

        return table;
    }

    private static Button MakeButton(string text, bool primary, int width)
    {
        Button button = new() { Text = text, Width = width, Height = 38 };

        if (primary)
        {
            Theme.StylePrimary(button);
        }
        else
        {
            Theme.StyleSecondary(button);
        }

        Theme.Round(button, 8);
        return button;
    }
}
