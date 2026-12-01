using System.Data;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Delivery screen, laid out like the web page (Delivery.js):
///   title; a notice line; four stat cards (Delivery Events, Receiving, Open Discrepancies, Finalized);
///   one rounded white card holding the tabs (with live counts), a search row on the Deliveries tab,
///   the table, and a footer bar with the actions for the current tab.
/// Tabs: Deliveries (every delivery), Waiting Queue (orders waiting for goods; Start Receiving),
/// Discrepancies (resolve open ones; the recorder cannot resolve their own), and Corrections (approve or reject; the requester cannot).
/// ReloadAsync loads all four lists at once, so the KPI cards and every tab count are current. Switching tabs only shows
/// the rows already loaded. A list that fails shows its error on its own tab, and the notice line names the failure.
/// Services check the database permission again on every call.
/// </summary>
public sealed class DeliveryView : UserControl, IReloadableView
{
    private const string DeliveriesKey = "deliveries";
    private const string WaitingKey = "waiting";
    private const string DiscrepancyKey = "discrepancies";
    private const string CorrectionsKey = "corrections";
    private const string LoadError = "Could not load deliveries. Try again.";
    private const string NoSearchMatch = "No deliveries match this search.";

    private sealed record PageSpec(string Key, string Name, GridHost Host);

    private readonly DeliveryService _service;
    private readonly IReadOnlyDictionary<string, bool> _permissions;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Guid _me;
    private readonly List<PageSpec> _pages = new();
    private List<DeliveryRow> _deliveries = new();
    private List<WaitingOrderRow> _waiting = new();
    private List<DiscrepancyRow> _discrepancies = new();
    private List<DeliveryCorrectionRow> _corrections = new();
    private readonly TabStripBar _tabs = new() { Dock = DockStyle.Top };
    private readonly FlowLayoutPanel _toolbar = new();
    private readonly FlowLayoutPanel _filters = new();
    private readonly Label _notice = new();

    private readonly KpiCard _statEvents = new("Delivery Events", "-", Icons.Delivery);
    private readonly KpiCard _statReceiving = new("Receiving", "-", Icons.Inventory);
    private readonly KpiCard _statOpenIssues = new("Open Discrepancies", "-", Icons.Warning);
    private readonly KpiCard _statFinalized = new("Finalized", "-", Icons.Requisition);

    private readonly TextBox _search = new();

    private readonly Button _startReceiving;
    private readonly Button _viewDelivery;
    private readonly Button _resolve;
    private readonly Button _approve;
    private readonly Button _reject;

    public DeliveryView(DeliveryService service, IReadOnlyDictionary<string, bool> permissions)
    {
        _service = service;
        _permissions = permissions;
        _me = service.CurrentUserId();

        Dock = DockStyle.Fill;
        BackColor = Theme.Cream;
        AutoScaleMode = AutoScaleMode.None;

        _startReceiving = HeaderButton("Start Receiving", Icons.Plus, (_, _) => StartReceiving());
        _viewDelivery = ToolButton("View Delivery", primary: true, (_, _) => OpenSelectedDelivery());
        _resolve = ToolButton("Resolve Discrepancy", primary: true, (_, _) => Resolve());
        _approve = ToolButton("Approve Correction", primary: true, (_, _) => DecideCorrection(approve: true));
        _reject = ToolButton("Reject Correction", primary: true, (_, _) => DecideCorrection(approve: false));

        AddPage(DeliveriesKey, "Delivery Records");
        AddPage(WaitingKey, "Waiting Queue");
        AddPage(DiscrepancyKey, "Discrepancies");
        AddPage(CorrectionsKey, "Corrections");

        BuildLayout();

        _tabs.SetTabs(_pages.Select(p => p.Name).ToArray());

        // Tabs only show rows that ReloadAsync already loaded: no database work on a tab click.
        _tabs.SelectionChanged += (_, _) => ShowSelectedPage();

        ShowSelectedPage();
    }

    /// <summary>
    /// Loads every list (deliveries, waiting orders, discrepancies, corrections), then fills the KPI cards and all tab counts.
    /// Each list loads separately, so one failure does not hide the others. Called at login, after a write, and on refresh.
    /// </summary>
    public async Task ReloadAsync()
    {
        try
        {
            var deliveries = await FetchAsync(() => _service.GetDeliveriesAsync(_cancellation.Token));
            var waiting = await FetchAsync(() => _service.GetWaitingOrdersAsync(_cancellation.Token));
            var discrepancies = await FetchAsync(() => _service.GetDiscrepanciesAsync(_cancellation.Token));
            var corrections = await FetchAsync(() => _service.GetCorrectionsAsync(_cancellation.Token));

            if (IsDisposed)
            {
                return;
            }

            if (deliveries.Rows is { } d)
            {
                _deliveries = d.ToList();
            }

            if (waiting.Rows is { } w)
            {
                _waiting = w.ToList();
            }

            if (discrepancies.Rows is { } disc)
            {
                _discrepancies = disc.ToList();
            }

            if (corrections.Rows is { } c)
            {
                _corrections = c.ToList();
            }

            RenderStats(deliveries.Error is null, discrepancies.Error is null);
            RenderDeliveries(deliveries.Error);
            RenderWaiting(waiting.Error);
            RenderDiscrepancies(discrepancies.Error);
            RenderCorrections(corrections.Error);

            string? firstError = deliveries.Error ?? waiting.Error ?? discrepancies.Error ?? corrections.Error;
            if (firstError is not null)
            {
                SetNotice(firstError, isError: true);
            }

            UpdateToolbar();
        }
        catch (OperationCanceledException)
        {
            // The view was closed while loading.
        }
    }

    /// <summary>
    /// Opens one delivery from a notification (web notificationLink). Selects the Deliveries tab, clears the search
    /// so the delivery is not hidden by a filter, loads the lists, then opens the delivery's detail dialog.
    /// </summary>
    public async Task OpenFromNotificationAsync(Guid deliveryId)
    {
        int deliveriesIndex = _pages.FindIndex(p => p.Key == DeliveriesKey);
        if (deliveriesIndex >= 0)
        {
            _tabs.SelectIndex(deliveriesIndex);
        }

        _search.Text = string.Empty;
        await ReloadAsync();
        if (IsDisposed)
        {
            return;
        }

        await OpenDeliveryAsync(deliveryId);
    }

    private bool Has(string code) => _permissions.TryGetValue(code, out bool granted) && granted;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cancellation.Cancel();
            _cancellation.Dispose();
        }

        base.Dispose(disposing);
    }

    // ---------- layout ----------

    private void BuildLayout()
    {
        Label title = new()
        {
            Dock = DockStyle.Fill,
            Text = "Delivery",
            Font = Theme.Body(26f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.Cream,
        };

        Panel header = new() { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Cream };
        header.Controls.Add(title);

        // Header action (web Delivery.js): Start Receiving, always visible to users with receive_delivery
        _startReceiving.Visible = Has(PermissionCodes.ReceiveDelivery);
        FlowLayoutPanel headerActions = new()
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Cream,
            Padding = new Padding(0, 9, 0, 9),
        };
        headerActions.Controls.Add(_startReceiving);
        header.Controls.Add(headerActions);

        _notice.AutoSize = true;
        _notice.Font = Theme.Body(9.5f);
        _notice.ForeColor = Theme.Muted;
        _notice.Margin = new Padding(0, 0, 0, 8);

        // Stat row: four equal cards with 16px gaps (web grid gap-4)
        TableLayoutPanel statRow = new()
        {
            Dock = DockStyle.Top,
            Height = 76,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = Theme.Cream,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        for (int i = 0; i < 4; i++)
        {
            statRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        }

        statRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        KpiCard[] stats = { _statEvents, _statReceiving, _statOpenIssues, _statFinalized };
        for (int i = 0; i < stats.Length; i++)
        {
            stats[i].Dock = DockStyle.Fill;
            stats[i].Margin = i < stats.Length - 1 ? new Padding(0, 0, 16, 0) : new Padding(0);
            statRow.Controls.Add(stats[i], i, 0);
        }

        // Search row (Deliveries tab only)
        _search.Width = 360;
        _search.Name = "DeliverySearchBox";
        _search.Height = 30;
        _search.Font = Theme.Body(10f);
        _search.PlaceholderText = "Search delivery, PO, or supplier...";
        _search.TextChanged += (_, _) => ApplyDeliveryFilter();

        _filters.Dock = DockStyle.Top;
        _filters.Height = 56;
        _filters.Padding = new Padding(0, 16, 0, 10);
        _filters.BackColor = Theme.White;
        _filters.WrapContents = false;
        _filters.Controls.Add(_search);

        // Card: tabs at the top, the search row, the table; footer actions at the bottom
        Card card = new() { Dock = DockStyle.Fill, Radius = 12, Padding = Padding.Empty };
        Panel inner = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(20, 0, 20, 0) };

        Panel hostPanel = new() { Dock = DockStyle.Fill, BackColor = Theme.White };
        foreach (PageSpec page in _pages)
        {
            page.Host.Dock = DockStyle.Fill;
            hostPanel.Controls.Add(page.Host);
        }

        _toolbar.Dock = DockStyle.Fill;
        _toolbar.FlowDirection = FlowDirection.LeftToRight;
        _toolbar.WrapContents = false;
        _toolbar.BackColor = Theme.White;
        foreach (Button b in new[] { _viewDelivery, _resolve, _approve, _reject })
        {
            _toolbar.Controls.Add(b);
        }

        Panel footer = new() { Dock = DockStyle.Bottom, Height = 64, BackColor = Theme.White, Padding = new Padding(0, 12, 0, 12) };
        footer.Controls.Add(_toolbar);

        // Docking order: host fills the rest; filters and tabs dock at the top; footer at the bottom.
        inner.Controls.Add(hostPanel);
        inner.Controls.Add(_filters);
        inner.Controls.Add(_tabs);
        inner.Controls.Add(footer);
        card.Controls.Add(inner);

        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            BackColor = Theme.Cream,
            Padding = Padding.Empty,
        };

        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));   // 0 header
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // 1 notice
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 14));   // 2 gap
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));   // 3 stat row
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));   // 4 gap
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // 5 card

        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(_notice, 0, 1);
        layout.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Cream }, 0, 2);
        layout.Controls.Add(statRow, 0, 3);
        layout.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Cream }, 0, 4);
        layout.Controls.Add(card, 0, 5);

        Controls.Add(layout);
    }

    private void AddPage(string key, string name)
    {
        GridHost host = new() { Dock = DockStyle.Fill };

        switch (key)
        {
            case DeliveriesKey:
                host.Grid.MarkTwoLineColumn("DELIVERY / PO");
                host.Grid.MarkStatusColumn("STATUS");
                host.Grid.HideColumn("DeliveryId");
                break;

            case WaitingKey:
                host.Grid.MarkTwoLineColumn("PO / SUPPLIER");
                host.Grid.MarkStatusColumn("STATUS");
                host.Grid.HideColumn("PoId");
                break;

            case DiscrepancyKey:
                host.Grid.MarkTwoLineColumn("DELIVERY / ITEM");
                host.Grid.MarkStatusColumn("STATUS");
                host.Grid.HideColumn("DiscrepancyId");
                host.Grid.HideColumn("RecordedBy");
                break;

            case CorrectionsKey:
                host.Grid.MarkTwoLineColumn("DELIVERY / REQUESTER");
                host.Grid.MarkStatusColumn("DECISION");
                host.Grid.HideColumn("CorrectionId");
                host.Grid.HideColumn("RequestedBy");
                break;
        }

        host.Grid.SelectionChanged += (_, _) => UpdateToolbar();
        host.Grid.RowActivated += (_, _) => OnRowActivated();

        _pages.Add(new PageSpec(key, name, host));
    }

    private static Button ToolButton(string text, bool primary, EventHandler onClick)
    {
        Button button = new()
        {
            Text = text,
            Height = 38,
            AutoSize = true,
            Margin = new Padding(0, 0, 10, 0),
            Visible = false,
        };

        if (primary)
        {
            Theme.StylePrimary(button);
        }
        else
        {
            Theme.StyleSecondary(button);
        }

        // Set after the theme style, which pads 12px: the full label must not truncate.
        button.Padding = new Padding(16, 0, 16, 0);
        button.MinimumSize = new Size(0, 38);
        Theme.Round(button, 8);
        button.Click += onClick;
        return button;
    }

    private void ShowSelectedPage()
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            _pages[i].Host.Visible = i == _tabs.SelectedIndex;
        }

        // The search row belongs to the Deliveries tab only
        _filters.Visible = CurrentPage()?.Key == DeliveriesKey;

        UpdateToolbar();
    }

    private PageSpec? CurrentPage() => _pages.Count == 0 ? null : _pages[_tabs.SelectedIndex];

    private DataRow? SelectedRow() => CurrentPage()?.Host.Grid.SelectedRow;

    private void UpdateToolbar()
    {
        PageSpec? page = CurrentPage();
        if (page is null)
        {
            return;
        }

        DataRow? row = page.Host.Grid.SelectedRow;
        bool hasRow = row is not null;
        string key = page.Key;

        _viewDelivery.Visible = key == DeliveriesKey;
        _viewDelivery.Enabled = hasRow;

        // Column reads are guarded by tab: each tab has only its own columns.
        _resolve.Visible = key == DiscrepancyKey && Has(PermissionCodes.ResolveDiscrepancy);
        bool openIssue = key == DiscrepancyKey && hasRow && row!["STATUS"].ToString() == "Open";
        bool notMine = openIssue && row!["RecordedBy"].ToString() != _me.ToString();
        _resolve.Enabled = openIssue && notMine;

        bool canDecide = key == CorrectionsKey && Has(PermissionCodes.ApproveCorrection);
        bool pendingCorrection = canDecide && hasRow && row!["DECISION"].ToString() == "Waiting";
        bool notOwnCorrection = pendingCorrection && row!["RequestedBy"].ToString() != _me.ToString();
        _approve.Visible = canDecide;
        _reject.Visible = canDecide;
        _approve.Enabled = pendingCorrection && notOwnCorrection;
        _reject.Enabled = pendingCorrection && notOwnCorrection;
    }

    /// <summary>Adds the count to a tab label, e.g. "Waiting Queue (3)". Zero shows the plain name.</summary>
    private void SetPageCount(string key, int count)
    {
        int index = _pages.FindIndex(p => p.Key == key);
        if (index < 0)
        {
            return;
        }

        string name = _pages[index].Name;
        _tabs.SetTabText(index, count > 0 ? $"{name} ({count})" : name);
    }

    // ---------- loading ----------

    /// <summary>Runs one list load. Returns the rows, or the message to show on that tab.</summary>
    private static async Task<(IReadOnlyList<T>? Rows, string? Error)> FetchAsync<T>(Func<Task<IReadOnlyList<T>>> load)
    {
        try
        {
            return (await load(), null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ServiceException ex)
        {
            return (null, ex.Message);
        }
        catch (Exception)
        {
            return (null, LoadError);
        }
    }

    /// <summary>The four KPI cards and the discrepancy count. A list that failed shows a dash instead of a false zero.</summary>
    private void RenderStats(bool deliveriesOk, bool discrepanciesOk)
    {
        if (deliveriesOk)
        {
            _statEvents.SetValue(_deliveries.Count.ToString(CultureInfo.InvariantCulture));
            _statReceiving.SetValue(_deliveries.Count(d => d.Status is "receiving" or "inspection").ToString(CultureInfo.InvariantCulture));
            _statFinalized.SetValue(_deliveries.Count(d => d.Status == "finalized").ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            _statEvents.SetValue("-");
            _statReceiving.SetValue("-");
            _statFinalized.SetValue("-");
        }

        if (discrepanciesOk)
        {
            int open = _discrepancies.Count(d => d.Status == "open");
            _statOpenIssues.SetValue(open.ToString(CultureInfo.InvariantCulture), alert: open > 0);
        }
        else
        {
            _statOpenIssues.SetValue("-");
        }
    }

    private void RenderDeliveries(string? error)
    {
        PageSpec? page = _pages.FirstOrDefault(p => p.Key == DeliveriesKey);
        if (page is null)
        {
            return;
        }

        if (error is not null)
        {
            page.Host.ShowMessage(error, isError: true);
            SetPageCount(DeliveriesKey, 0);
            return;
        }

        ApplyDeliveryFilter();
    }

    private void RenderWaiting(string? error)
    {
        PageSpec? page = _pages.FirstOrDefault(p => p.Key == WaitingKey);
        if (page is null)
        {
            return;
        }

        if (error is not null)
        {
            page.Host.ShowMessage(error, isError: true);
            return;
        }

        page.Host.ShowRows(WaitingTable(_waiting), "No orders are waiting for goods.");
        SetPageCount(WaitingKey, _waiting.Count);
    }

    private void RenderDiscrepancies(string? error)
    {
        PageSpec? page = _pages.FirstOrDefault(p => p.Key == DiscrepancyKey);
        if (page is null)
        {
            return;
        }

        if (error is not null)
        {
            page.Host.ShowMessage(error, isError: true);
            return;
        }

        page.Host.ShowRows(DiscrepancyTable(_discrepancies), "No discrepancies recorded.");
        SetPageCount(DiscrepancyKey, _discrepancies.Count(d => d.Status == "open"));
    }

    private void RenderCorrections(string? error)
    {
        PageSpec? page = _pages.FirstOrDefault(p => p.Key == CorrectionsKey);
        if (page is null)
        {
            return;
        }

        if (error is not null)
        {
            page.Host.ShowMessage(error, isError: true);
            return;
        }

        page.Host.ShowRows(CorrectionTable(_corrections), "No correction requests.");
        SetPageCount(CorrectionsKey, _corrections.Count(c => c.Decision is null));
    }

    /// <summary>Applies the search text to the loaded deliveries and shows the result on the Deliveries tab.</summary>
    private void ApplyDeliveryFilter()
    {
        PageSpec? page = _pages.FirstOrDefault(p => p.Key == DeliveriesKey);
        if (page is null)
        {
            return;
        }

        string query = _search.Text.Trim();
        List<DeliveryRow> visible = _deliveries.Where(d =>
            query.Length == 0
            || d.Code.Contains(query, StringComparison.OrdinalIgnoreCase)
            || d.PoCode.Contains(query, StringComparison.OrdinalIgnoreCase)
            || d.Supplier.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();

        string empty = _deliveries.Count > 0 && visible.Count == 0 ? NoSearchMatch : "No deliveries yet.";
        page.Host.ShowRows(DeliveryTable(visible), empty);
        SetPageCount(DeliveriesKey, _deliveries.Count);
        UpdateToolbar();
    }

    private async Task RefreshAsync(string? notice)
    {
        await ReloadAsync();
        DataChanges.Raise();
        if (notice is not null)
        {
            SetNotice(notice, isError: false);
        }
    }

    private void SetNotice(string text, bool isError)
    {
        _notice.Text = text;
        _notice.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    // ---------- tables ----------

    private static DataTable DeliveryTable(IEnumerable<DeliveryRow> rows)
    {
        DataTable table = NewTable("DELIVERY / PO", "STATUS", "RECEIVED", "RECEIVED BY", "LINES", "PHOTOS", "OPEN ISSUES", "DeliveryId");
        foreach (DeliveryRow d in rows)
        {
            table.Rows.Add(
                $"{d.Code}\n{d.PoCode} · {d.Supplier}",
                Humanize(d.Status),
                Stamp(d.ReceivedAt),
                d.ReceivedBy,
                d.LineCount.ToString(CultureInfo.InvariantCulture),
                d.PhotoCount.ToString(CultureInfo.InvariantCulture),
                d.OpenDiscrepancies.ToString(CultureInfo.InvariantCulture),
                d.Id.ToString());
        }

        return table;
    }

    private static DataTable WaitingTable(IEnumerable<WaitingOrderRow> rows)
    {
        DataTable table = NewTable("PO / SUPPLIER", "STATUS", "EXPECTED", "OUTSTANDING LINES", "PoId");
        foreach (WaitingOrderRow o in rows)
        {
            table.Rows.Add(
                $"{o.PoCode}\n{o.Supplier}",
                Humanize(o.Status),
                o.ExpectedAt is { } e ? e.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : "Not set",
                o.OutstandingLines.ToString(CultureInfo.InvariantCulture),
                o.PoId.ToString());
        }

        return table;
    }

    private static DataTable DiscrepancyTable(IEnumerable<DiscrepancyRow> rows)
    {
        DataTable table = NewTable("DELIVERY / ITEM", "TYPE", "QUANTITY", "STATUS", "RESOLUTION", "DiscrepancyId", "RecordedBy");
        foreach (DiscrepancyRow d in rows)
        {
            table.Rows.Add(
                $"{d.DeliveryCode} · {d.PoCode}\n{d.ItemName}",
                Humanize(d.Type),
                $"{d.Qty.ToString("#,##0.####", CultureInfo.InvariantCulture)} {d.UnitName}",
                d.Status == "open" ? "Open" : "Resolved",
                d.ResolutionType is null ? "—" : Humanize(d.ResolutionType),
                d.Id.ToString(),
                d.RecordedBy?.ToString() ?? string.Empty);
        }

        return table;
    }

    private static DataTable CorrectionTable(IEnumerable<DeliveryCorrectionRow> rows)
    {
        DataTable table = NewTable("DELIVERY / REQUESTER", "REASON", "DECISION", "DECIDED", "CorrectionId", "RequestedBy");
        foreach (DeliveryCorrectionRow c in rows)
        {
            table.Rows.Add(
                $"{c.DeliveryCode}\n{c.RequestedByName}",
                c.Reason,
                c.Decision is null ? "Waiting" : Humanize(c.Decision),
                c.DecidedAt is { } d ? Stamp(d) : "—",
                c.Id.ToString(),
                c.RequestedBy.ToString());
        }

        return table;
    }

    // ---------- actions ----------

    private void OnRowActivated()
    {
        if (CurrentPage()?.Key == DeliveriesKey)
        {
            OpenSelectedDelivery();
        }
    }

    private async void OpenSelectedDelivery()
    {
        if (SelectedRow() is not { } row || !Guid.TryParse(row["DeliveryId"].ToString(), out Guid id))
        {
            return;
        }

        await OpenDeliveryAsync(id);
    }

    private async Task OpenDeliveryAsync(Guid deliveryId)
    {
        await RunAsync(async () =>
        {
            using DeliveryDetailDialog dialog = new(_service, deliveryId, _permissions);
            dialog.ShowDialog(FindForm());
            if (dialog.Changed)
            {
                await RefreshAsync("Delivery updated.");
            }
        });
    }

    private async void StartReceiving()
    {
        await RunAsync(async () =>
        {
            if (_waiting.Count == 0)
            {
                SetNotice("No purchase orders are waiting for a delivery.", isError: true);
                return;
            }

            using StartReceivingDialog dialog = new(_waiting);
            if (dialog.ShowDialog(FindForm()) != DialogResult.OK || dialog.SelectedPoId is not { } poId)
            {
                return;
            }

            (Guid id, string code) = await _service.StartReceivingAsync(poId);
            SetNotice($"Receiving started for {code}.", isError: false);
            await OpenDeliveryAsync(id);
        });
    }

    private async void Resolve()
    {
        if (SelectedRow() is not { } row || !Guid.TryParse(row["DiscrepancyId"].ToString(), out Guid id))
        {
            return;
        }

        string? message = null;
        bool changed = false;

        await RunAsync(async () =>
        {
            using ResolveDiscrepancyDialog dialog = new(_service, id);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                changed = true;
                message = dialog.ResultMessage;
            }
        });

        if (changed)
        {
            await RefreshAsync(message ?? "Discrepancy resolved.");
        }
    }

    private async void DecideCorrection(bool approve)
    {
        if (SelectedRow() is not { } row || !Guid.TryParse(row["CorrectionId"].ToString(), out Guid id))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await _service.DecideCorrectionAsync(id, approve);
            await RefreshAsync(approve
                ? "Correction approved. Pending adjustments were created for Adjustment Approvals."
                : "Correction rejected.");
        });
    }

    /// <summary>Runs an action and shows any failure in the notice line, so no exception escapes an event handler.</summary>
    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            // The view was closed while the action ran.
        }
        catch (ServiceException ex)
        {
            SetNotice(ex.Message, isError: true);
        }
        catch (Exception)
        {
            SetNotice("Something went wrong. Try again.", isError: true);
        }
    }

    // ---------- helpers ----------

    /// <summary>Header action button: 38 px, rounded, primary with an icon (web btnPrimary with icon).</summary>
    private static Button HeaderButton(string text, Action<Graphics, Rectangle, Color> icon, EventHandler onClick)
    {
        IconButton button = new()
        {
            Text = text,
            Height = 38,
            AutoSize = true,
            Padding = new Padding(16, 0, 16, 0),
            Margin = new Padding(0),
            Visible = false,
        };

        Theme.StylePrimary(button);
        Theme.Round(button, 8);
        button.SetIcon(icon);
        button.Click += onClick;
        return button;
    }

    /// <summary>Start Receiving (web Delivery.js popup): choose a purchase order from the waiting queue, then start.</summary>
    private sealed class StartReceivingDialog : Form
    {
        private sealed record OrderChoice(WaitingOrderRow Order)
        {
            public override string ToString() => $"{Order.PoCode} · {Order.Supplier}";
        }

        private readonly ComboBox _orders = new();

        public StartReceivingDialog(IReadOnlyList<WaitingOrderRow> orders)
        {
            Name = "StartReceivingDialog";
            Text = "Start Receiving";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(464, 260);
            BackColor = Theme.White;
            Font = Theme.Body();

            _orders.DropDownStyle = ComboBoxStyle.DropDownList;
            _orders.Width = 380;
            _orders.Font = Theme.Body(Theme.TextSm);
            foreach (WaitingOrderRow order in orders)
            {
                _orders.Items.Add(new OrderChoice(order));
            }

            _orders.SelectedIndex = 0;

            Label heading = new()
            {
                Dock = DockStyle.Top,
                Height = 60,
                Text = "Start Receiving",
                Font = Theme.Body(18f, FontStyle.Bold),
                ForeColor = Theme.Ink,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(24, 20, 24, 0),
            };

            Label caption = new()
            {
                AutoSize = true,
                Text = "Purchase Order *",
                ForeColor = Theme.Ink,
                Font = Theme.Body(Theme.TextSm, FontStyle.Bold),
                Margin = new Padding(0, 10, 0, 6),
            };

            FlowLayoutPanel fields = new()
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(24, 4, 24, 0),
                BackColor = Theme.White,
            };
            fields.Controls.Add(caption);
            fields.Controls.Add(_orders);

            // Right-docked: the first added is the rightmost. Cancel's right margin is the gap before Start Receiving.
            Button start = new() { Text = "Start Receiving", DialogResult = DialogResult.OK, Dock = DockStyle.Right, Width = 150, Margin = new Padding(0) };
            Theme.StylePrimary(start);
            Theme.Round(start, 8);

            Button cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel, Dock = DockStyle.Right, Width = 110, Margin = new Padding(0, 0, 12, 0) };
            Theme.StyleSecondary(cancel);
            Theme.Round(cancel, 8);

            Panel footer = new()
            {
                Dock = DockStyle.Bottom,
                Height = 68,
                Padding = new Padding(24, 14, 24, 14),
                BackColor = Theme.White,
            };
            footer.Controls.Add(start);
            footer.Controls.Add(cancel);

            Controls.Add(fields);
            Controls.Add(footer);
            Controls.Add(heading);
            AcceptButton = start;
            CancelButton = cancel;
        }

        public Guid? SelectedPoId => (_orders.SelectedItem as OrderChoice)?.Order.PoId;
    }

    // ---------- helpers (table builders) ----------

    private static DataTable NewTable(params string[] columns)
    {
        DataTable table = new();
        foreach (string column in columns)
        {
            table.Columns.Add(column);
        }

        return table;
    }

    private static string Humanize(string text)
    {
        return string.Join(" ", text.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }

    private static string Stamp(DateTimeOffset at)
    {
        return at.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture);
    }
}
