using System.Data;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Full requisition page (web RequisitionDetails.js). Header: the code with the Status and Type pills underneath, and
/// Requisition History at the top right; the main window supplies Back. A banner card below the header shows the status or shortage
/// message with Revise and Resubmit and Close Request on the right (requester only, when the service allows them).
/// Tabs: Request and Lines (Request Overview, Line Fulfillment with Available and Short by, Reserved Batches), History,
/// and Collection and Cancellation. Approving cancellations and confirming collection are on the History page, as on the web.
/// </summary>
public sealed class RequisitionFullDetailsView : UserControl
{
    private const string TabLines = "Request and Lines";
    private const string TabHistory = "History";
    private const string TabCollection = "Collection and Cancellation";
    private const string LoadError = "Could not load this request. Try again.";

    private static readonly string[] FulfillableStatuses = { "approved", "partially_fulfilled" };

    private readonly RequisitionService _service;
    private readonly InventoryService _inventory;
    private readonly Guid _requisitionId;
    private readonly bool _isBulk;
    private readonly bool _canFulfill;
    private readonly CancellationTokenSource _cancellation = new();
    private RequisitionDetail? _detail;
    private Dictionary<Guid, decimal> _available = new();

    // Header
    private readonly Label _code = new();
    private readonly Label _status = NewPill();
    private readonly Label _type = NewPill();
    private readonly Button _historyButton = ActionButton("Requisition History", primary: false);
    private readonly Label _notice = new();

    // Banner card (web endHtml)
    private readonly Card _banner = new();
    private readonly Label _bannerText = new();
    private readonly Button _revise = ActionButton("Revise and Resubmit", primary: true);
    private readonly Button _closeRequest = ActionButton("Close Request", primary: false);

    // Tabs and panes
    private Panel _card = new();
    private readonly TabStripBar _tabs = new();
    private readonly Panel _linesPane = new();
    private readonly Panel _historyPane = new();
    private readonly Panel _collectionPane = new();
    private readonly GridHost _lineHost = new();
    private readonly GridHost _reservedHost = new();
    private readonly GridHost _historyHost = new();
    private readonly TableLayoutPanel _overview = new();

    // Line action bar (buttons cannot sit inside a grid cell, so they sit below it for the selected line)
    private readonly FlowLayoutPanel _actionBar = new();
    private readonly Label _lineHint = new();
    private readonly TextBox _comment = new();
    private readonly Button _approve = ActionButton("Approve", primary: true);
    private readonly Button _reject = ActionButton("Reject", primary: false);
    private readonly Button _reserve = ActionButton("Reserve Stock", primary: false);
    private readonly Button _release = ActionButton("Release Reservation", primary: false);
    // Text box, not NumericUpDown (which always shows 4 decimals). Zero shows as 0; decimals are still typed.
    private readonly TextBox _issueQty = new();
    private readonly Button _issue = ActionButton("Issue", primary: true);

    // Collection and cancellation
    private readonly Label _collectionText = new();
    private readonly Button _openHistory = ActionButton("Open History", primary: false);
    private readonly Button _printReceipt = ActionButton("View Collection Receipt", primary: false);
    private readonly Label _cancelText = new();
    private readonly TextBox _cancelReason = new();
    private readonly Button _sendCancel = ActionButton("Send to Manager", primary: false);

    /// <summary>Raised when the Requisition History button is clicked.</summary>
    public event EventHandler? HistoryRequested;

    /// <summary>Raised after Revise and Resubmit creates a draft. The caller shows the Requisition queue.</summary>
    public event EventHandler? ReviseRequested;

    /// <summary>Raised when Back to Requests is clicked.</summary>
    public event EventHandler? BackRequested;

    public RequisitionFullDetailsView(
        RequisitionService service,
        InventoryService inventory,
        IReadOnlyDictionary<string, bool> permissions,
        Guid requisitionId,
        bool isBulk)
    {
        _service = service;
        _inventory = inventory;
        _requisitionId = requisitionId;
        _isBulk = isBulk;
        _canFulfill = permissions.TryGetValue(PermissionCodes.FulfillRequisition, out bool fulfill) && fulfill;

        Name = "RequisitionFullDetailsView";
        Dock = DockStyle.Fill;
        BackColor = Theme.Cream;

        BuildLayout();
        WireEvents();
        ShowTab(0);

        Load += async (_, _) => await LoadAsync();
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

    // ---------- layout ----------

    private void BuildLayout()
    {
        _historyButton.Click += (_, _) => HistoryRequested?.Invoke(this, EventArgs.Empty);

        // Header: the code, with the status and type pills stacked underneath (web header)
        _code.AutoSize = true;
        _code.Font = Theme.Body(20f, FontStyle.Bold);
        _code.ForeColor = Theme.Ink;

        FlowLayoutPanel pills = new()
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Cream,
        };
        pills.Controls.Add(_status);
        pills.Controls.Add(_type);

        FlowLayoutPanel titleStack = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.Cream,
        };
        titleStack.Controls.Add(_code);
        titleStack.Controls.Add(pills);

        FlowLayoutPanel right = new()
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Cream,
            Padding = new Padding(0, 8, 0, 8),
        };
        right.Controls.Add(_historyButton);

        Panel header = new() { Dock = DockStyle.Fill, BackColor = Theme.Cream };
        header.Controls.Add(titleStack);
        header.Controls.Add(right);

        _notice.AutoSize = true;
        _notice.Font = Theme.Body(9.5f);
        _notice.ForeColor = Theme.Muted;
        _notice.Margin = new Padding(0, 0, 0, 8);

        // Banner card: message on the left, actions on the right
        _banner.Dock = DockStyle.Fill;
        _banner.BackColor = Theme.White;
        _banner.Radius = 12;
        _banner.Padding = new Padding(18, 12, 18, 12);
        _banner.Margin = new Padding(0, 0, 0, 12);
        _banner.Visible = false;

        _bannerText.AutoSize = true;
        _bannerText.Font = Theme.Body(10.5f, FontStyle.Bold);
        _bannerText.ForeColor = Theme.Ink;
        _bannerText.Anchor = AnchorStyles.Left;

        FlowLayoutPanel bannerActions = new()
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.White,
            Anchor = AnchorStyles.Right,
        };
        bannerActions.Controls.Add(_revise);
        bannerActions.Controls.Add(_closeRequest);

        TableLayoutPanel bannerRow = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true,
            BackColor = Theme.White,
        };
        bannerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        bannerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bannerRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bannerRow.Controls.Add(_bannerText, 0, 0);
        bannerRow.Controls.Add(bannerActions, 1, 0);
        _banner.Controls.Add(bannerRow);

        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Theme.Cream,
            Padding = new Padding(28, 22, 28, 22),
        };
        // 88px: the 20pt code label (about 35px) plus the stacked status and type pills (about 26px each with margins) need this height, or the pills are cut off.
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(_notice, 0, 1);
        layout.Controls.Add(_banner, 0, 2);
        layout.Controls.Add(BuildCard(), 0, 3);
        Controls.Add(layout);

        _tabs.SetTabs(new[] { TabLines, TabHistory, TabCollection });
    }

    private Panel BuildCard()
    {
        // Request and Lines: overview, Line Fulfillment, Reserved Batches
        _linesPane.Dock = DockStyle.Fill;
        _linesPane.BackColor = Theme.White;
        _linesPane.Controls.Add(BuildLinesContent());

        // History
        _historyHost.Dock = DockStyle.Fill;
        _historyPane.Dock = DockStyle.Fill;
        _historyPane.BackColor = Theme.White;
        _historyPane.Controls.Add(_historyHost);

        // Collection and Cancellation: two columns, as on the web
        TableLayoutPanel columns = new() { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.White, Padding = new Padding(0, 16, 0, 0) };
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _collectionText.AutoSize = true;
        _collectionText.MaximumSize = new Size(480, 0);
        _collectionText.Font = Theme.Body(10f);
        _collectionText.ForeColor = Theme.Ink;

        _cancelText.AutoSize = true;
        _cancelText.MaximumSize = new Size(480, 0);
        _cancelText.Font = Theme.Body(10f);
        _cancelText.ForeColor = Theme.Ink;

        _cancelReason.Multiline = true;
        _cancelReason.Height = 72;
        _cancelReason.Width = 360;
        _cancelReason.MaxLength = 500;
        _cancelReason.Font = Theme.Body(10f);

        columns.Controls.Add(Column(SectionTitle("Collection Acknowledgement"), _collectionText, _printReceipt, _openHistory), 0, 0);
        columns.Controls.Add(Column(SectionTitle("Request Cancellation"), _cancelText, _cancelReason, _sendCancel), 1, 0);

        _collectionPane.Dock = DockStyle.Fill;
        _collectionPane.BackColor = Theme.White;
        _collectionPane.Controls.Add(columns);

        Panel paneHost = new() { Dock = DockStyle.Fill, BackColor = Theme.White };
        paneHost.Controls.Add(_linesPane);
        paneHost.Controls.Add(_historyPane);
        paneHost.Controls.Add(_collectionPane);

        _tabs.Dock = DockStyle.Top;
        _tabs.SelectionChanged += (_, _) => ShowTab(_tabs.SelectedIndex);

        _actionBar.Dock = DockStyle.Bottom;
        _actionBar.Height = 64;
        _actionBar.FlowDirection = FlowDirection.LeftToRight;
        _actionBar.WrapContents = false;
        _actionBar.BackColor = Theme.White;
        _actionBar.Padding = new Padding(0, 12, 0, 12);

        _lineHint.AutoSize = true;
        _lineHint.Font = Theme.Body(9.5f);
        _lineHint.ForeColor = Theme.Muted;
        _lineHint.Margin = new Padding(0, 8, 12, 0);
        _lineHint.Text = "Select a line to act on it.";

        _comment.Width = 220;
        _comment.MaxLength = 500;
        _comment.Font = Theme.Body(10f);
        _comment.Margin = new Padding(0, 6, 10, 0);
        _comment.PlaceholderText = "Comment (optional)";

        _issueQty.PlaceholderText = "0";
        _issueQty.Width = 110;
        _issueQty.Margin = new Padding(0, 6, 10, 0);

        _actionBar.Controls.Add(_lineHint);
        _actionBar.Controls.Add(_comment);
        _actionBar.Controls.Add(_approve);
        _actionBar.Controls.Add(_reject);
        _actionBar.Controls.Add(_reserve);
        _actionBar.Controls.Add(_release);
        _actionBar.Controls.Add(_issueQty);
        _actionBar.Controls.Add(_issue);

        Panel card = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(20, 0, 20, 0) };
        card.Controls.Add(paneHost);
        card.Controls.Add(_tabs);
        card.Controls.Add(_actionBar);
        _card = card;
        return card;
    }

    /// <summary>The Request and Lines tab: overview, the line table, then the reserved batches (web layout).</summary>
    private Control BuildLinesContent()
    {
        _lineHost.Dock = DockStyle.Fill;
        _lineHost.Grid.MarkTwoLineColumn("ITEM / CODE");
        _lineHost.Grid.MarkTwoLineColumn("REMAINING");
        _lineHost.Grid.MarkStatusColumn("LINE STATE", LinePill);
        _lineHost.Grid.HideColumn("LineId");
        _lineHost.Grid.SelectionChanged += (_, _) => UpdateLineActions();

        _reservedHost.Dock = DockStyle.Fill;
        _reservedHost.Grid.MarkStatusColumn("RESERVATION", ReservationPill);

        _overview.ColumnCount = 4;
        _overview.RowCount = 1;
        _overview.AutoSize = true;
        _overview.Dock = DockStyle.Top;
        _overview.BackColor = Theme.White;
        for (int i = 0; i < 4; i++)
        {
            _overview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        }

        _overview.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        TableLayoutPanel content = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            BackColor = Theme.White,
        };
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 0 Request Overview heading
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 1 overview grid
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 2 Line Fulfillment heading
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 60F)); // 3 lines
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 4 Reserved Batches heading
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 40F)); // 5 reserved batches

        content.Controls.Add(SectionTitle("Request Overview"), 0, 0);
        content.Controls.Add(_overview, 0, 1);
        content.Controls.Add(SectionTitle("Line Fulfillment"), 0, 2);
        content.Controls.Add(_lineHost, 0, 3);
        content.Controls.Add(SectionTitle("Reserved Batches"), 0, 4);
        content.Controls.Add(_reservedHost, 0, 5);
        return content;
    }

    private void WireEvents()
    {
        _approve.Click += async (_, _) => await DecideSelectedAsync(approve: true);
        _reject.Click += async (_, _) => await DecideSelectedAsync(approve: false);
        _reserve.Click += async (_, _) => await OnSelectedLineAsync(id => _service.ReserveAsync(id), "Stock reserved for this line.");
        _release.Click += async (_, _) => await OnSelectedLineAsync(id => _service.ReleaseAsync(id), "Reservation released.");
        _issue.Click += async (_, _) => await OnSelectedLineAsync(
            id => _service.IssueAsync(id, ReadIssueQty()),
            "Goods issued. Waiting for the requester to confirm collection.");

        _revise.Click += async (_, _) => await ReviseAsync();
        _closeRequest.Click += async (_, _) => await RunAsync(() => _service.CloseAsync(_requisitionId), "Request closed and recorded as canceled.");
        _sendCancel.Click += async (_, _) => await RunAsync(
            () => _service.RequestCancellationAsync(_requisitionId, _cancelReason.Text),
            "Cancellation request sent to the manager.");
        _openHistory.Click += (_, _) => HistoryRequested?.Invoke(this, EventArgs.Empty);
        _printReceipt.Click += (_, _) => PrintReceipt();
    }

    private void ShowTab(int index)
    {
        _linesPane.Visible = index == 0;
        _historyPane.Visible = index == 1;
        _collectionPane.Visible = index == 2;
        _actionBar.Visible = index == 0;
    }

    // ---------- loading ----------

    private async Task LoadAsync()
    {
        try
        {
            RequisitionDetail? detail = await _service.GetDetailAsync(_requisitionId, _cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            _detail = detail;
            if (detail is null)
            {
                ShowNotice("Request not found, or your role cannot see it.", isError: true);
                return;
            }

            IReadOnlyList<RequisitionReservationRow> reservations =
                await _service.GetReservationsAsync(_requisitionId, _cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            _available = await LoadAvailableAsync();
            Render(detail, reservations);
        }
        catch (OperationCanceledException)
        {
            // The view was closed while loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            ShowNotice(ex.Message, isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            ShowNotice(LoadError, isError: true);
        }
    }

    /// <summary>Current available stock per item (web getStockSummary). Empty when the user cannot read stock, as on the web.</summary>
    private async Task<Dictionary<Guid, decimal>> LoadAvailableAsync()
    {
        Dictionary<Guid, decimal> map = new();
        if (!_canFulfill)
        {
            return map;
        }

        try
        {
            IReadOnlyList<StockItemRow> stock = await _inventory.GetItemsAsync(InventoryListFilter.Active, _cancellation.Token);
            foreach (StockItemRow item in stock)
            {
                map[item.ItemId] = item.AvailableQty;
            }
        }
        catch (Exception) when (!_cancellation.IsCancellationRequested)
        {
            // Stock is optional here: the page still shows the request without the availability hints.
        }

        return map;
    }

    private void Render(RequisitionDetail d, IReadOnlyList<RequisitionReservationRow> reservations)
    {
        string status = StatusText(d);
        _code.Text = d.Code;
        StylePill(_status, status, Tone(status));
        StylePill(_type, _isBulk ? "Bulk" : "Non-Bulk", "muted");

        RenderOverview(d);
        RenderLines(d);
        RenderReserved(reservations);
        RenderHistory(d);
        RenderBanner(d);
        RenderCollection(d);
        _printReceipt.Visible = d.Receipts.Count > 0;
        RenderCancellation(d);
        UpdateLineActions();
    }

    /// <summary>Request Overview: four columns, each a muted label above a bold value.</summary>
    private void RenderOverview(RequisitionDetail d)
    {
        _overview.Controls.Clear();
        _overview.Controls.Add(Fact("Requester", d.Requester), 0, 0);
        _overview.Controls.Add(Fact("Submitted", Stamp(d.SubmittedAt)), 1, 0);
        _overview.Controls.Add(Fact("Lines", d.Lines.Count.ToString(CultureInfo.InvariantCulture)), 2, 0);
        _overview.Controls.Add(Fact("Notes", string.IsNullOrWhiteSpace(d.Notes) ? "—" : d.Notes), 3, 0);
    }

    /// <summary>
    /// Line Fulfillment. REMAINING shows the remaining quantity on line 1 and Available (and Short by, when short) on line 2,
    /// using the same shortage rule as the web: what is still needed after this line's own hold, minus free stock.
    /// </summary>
    private void RenderLines(RequisitionDetail d)
    {
        DataTable table = NewTable("ITEM / CODE", "REQUESTED", "FULFILLED", "REMAINING", "RESERVED", "LINE STATE", "ACTION", "LineId");

        foreach (RequisitionDetailLine l in d.Lines)
        {
            string remaining = Qty(l.Remaining, l.UnitName);
            if (l.Remaining > 0 && _available.TryGetValue(l.ItemId, out decimal available))
            {
                decimal stillNeeded = l.Remaining - l.Reserved;
                decimal shortBy = FulfillableStatuses.Contains(l.LineStatus) && stillNeeded > available
                    ? stillNeeded - Math.Max(available, 0m)
                    : 0m;

                remaining += "\n" + (shortBy > 0
                    ? $"Available: {Qty(available, l.UnitName)} · Short by: {Qty(shortBy, l.UnitName)}"
                    : $"Available: {Qty(available, l.UnitName)}");
            }

            table.Rows.Add(
                $"{l.ItemName}\n{l.ItemCode}",
                Qty(l.Requested, l.UnitName),
                Qty(l.Fulfilled, l.UnitName),
                remaining,
                Qty(l.Reserved, l.UnitName),
                l.StateLabel,
                ActionText(l),
                l.LineId.ToString());
        }

        _lineHost.ShowRows(table, "This request has no lines.");
    }

    /// <summary>Reserved Batches: batch number, quantity, expiry, and reservation status.</summary>
    private void RenderReserved(IReadOnlyList<RequisitionReservationRow> reservations)
    {
        DataTable table = NewTable("BATCH", "QUANTITY", "EXPIRY", "RESERVATION");
        foreach (RequisitionReservationRow r in reservations)
        {
            table.Rows.Add(
                r.BatchNumber,
                r.Qty.ToString("#,##0.####", CultureInfo.InvariantCulture),
                r.Expiry is { } expiry ? expiry.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : "—",
                Humanize(r.Status));
        }

        _reservedHost.ShowRows(table, "No stock is reserved for this request.");
    }

    /// <summary>History: newest first; entries without a time go last.</summary>
    private void RenderHistory(RequisitionDetail d)
    {
        DataTable history = NewTable("WHEN", "EVENT", "BY");
        foreach (RequisitionHistoryEntry h in d.History.OrderByDescending(h => h.At ?? DateTimeOffset.MinValue))
        {
            history.Rows.Add(Stamp(h.At), h.Event, h.Who);
        }

        _historyHost.ShowRows(history, "No history yet.");
    }

    /// <summary>The banner: the status or shortage message on the left, the requester's actions on the right.</summary>
    private void RenderBanner(RequisitionDetail d)
    {
        bool show = d.CanRevise || d.CanClose;
        _banner.Visible = show;
        _bannerText.Text = d.Lines.Count > 0 && d.Lines.All(l => l.LineStatus == "rejected")
            ? "This request was rejected."
            : "Stock for this request is short.";
        _revise.Visible = d.CanRevise;
        _closeRequest.Visible = d.CanClose;
    }

    private void RenderCollection(RequisitionDetail d)
    {
        _collectionText.Text = d.Receipts.Count == 0
            ? "Nothing has been issued yet."
            : string.Join("\n", d.Receipts.Select(r =>
                $"{r.ItemName} · {Qty(r.Qty, r.UnitName)} · issued {Stamp(r.IssuedAt)} · "
                + (r.ConfirmedAt is { } confirmed ? "Confirmed " + Stamp(confirmed) : "Waiting for confirmation")));
    }

    /// <summary>Cancellation, in the same order as the web.</summary>
    private void RenderCancellation(RequisitionDetail d)
    {
        string text;
        if (d.OpenCancellationId is not null)
        {
            text = "Cancellation requested\n" + (d.OpenCancellationReason ?? string.Empty);
        }
        else if (d.CancelApproved)
        {
            text = "This request was cancelled.";
        }
        else if (d.Ended)
        {
            text = d.Status == "revised"
                ? "This request was revised into a new draft."
                : "This request was closed by the requester.";
        }
        else if (d.AnyIssued)
        {
            text = "Goods were already issued, so this request can no longer be cancelled.";
        }
        else if (d.CanRequestCancellation)
        {
            text = "Enter a reason for the manager, then send the request.";
        }
        else
        {
            text = "No cancellation request.";
        }

        _cancelText.Text = text;
        _cancelReason.Visible = d.CanRequestCancellation;
        _sendCancel.Visible = d.CanRequestCancellation;
    }

    /// <summary>Opens the collection receipt (web View Collection Receipt): the issue slip, printed from the browser.</summary>
    private void PrintReceipt()
    {
        if (_detail is null)
        {
            return;
        }

        try
        {
            CollectionReceiptPrinter.Open(_detail);
        }
        catch (Exception ex) when (!IsDisposed)
        {
            ShowFailure(ex);
        }
    }

    // ---------- line actions ----------

    private Guid? SelectedLineId()
    {
        DataRow? row = _lineHost.Grid.SelectedRow;
        return row is not null && Guid.TryParse(row["LineId"].ToString(), out Guid id) ? id : (Guid?)null;
    }

    private RequisitionDetailLine? SelectedLine()
    {
        Guid? id = SelectedLineId();
        return id is { } lineId && _detail is not null
            ? _detail.Lines.FirstOrDefault(l => l.LineId == lineId)
            : null;
    }

    /// <summary>Shows only the actions allowed for the selected line (web line actions).</summary>
    private void UpdateLineActions()
    {
        RequisitionDetailLine? line = SelectedLine();
        _lineHint.Visible = line is null;

        bool approve = line?.CanApprove == true;
        _comment.Visible = approve;
        _approve.Visible = approve;
        _reject.Visible = approve;

        _reserve.Visible = line?.CanReserve == true;
        _release.Visible = line?.CanRelease == true;

        bool issue = line?.CanIssue == true;
        _issueQty.Visible = issue;
        _issue.Visible = issue;
        if (line is not null && issue)
        {
            _issueQty.Text = line.Remaining.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>The quantity typed for Issue. Blank or not a number reads as 0, which the service rejects.</summary>
    private decimal ReadIssueQty() =>
        decimal.TryParse(_issueQty.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value) ? value : 0m;

    private async Task DecideSelectedAsync(bool approve)
    {
        if (SelectedLineId() is not { } lineId)
        {
            return;
        }

        string comment = _comment.Text;
        await RunAsync(
            () => _service.DecideLineAsync(lineId, approve, comment),
            approve ? "Line approved." : "Line rejected.");
    }

    private async Task OnSelectedLineAsync(Func<Guid, Task> action, string success)
    {
        if (SelectedLineId() is not { } lineId)
        {
            return;
        }

        await RunAsync(() => action(lineId), success);
    }

    private async Task ReviseAsync()
    {
        SetBusy(true);
        try
        {
            _ = await _service.ReviseAsync(_requisitionId);
            ReviseRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            // The view was closed while the action ran.
        }
        catch (Exception ex) when (!IsDisposed)
        {
            ShowFailure(ex);
            SetBusy(false);
        }
    }

    /// <summary>Runs one action, shows the result, then reloads the request. Failures appear in the notice line.</summary>
    private async Task RunAsync(Func<Task> action, string success)
    {
        SetBusy(true);
        try
        {
            await action();
            ShowNotice(success, isError: false);
            await LoadAsync();
        }
        catch (OperationCanceledException)
        {
            // The view was closed while the action ran.
        }
        catch (Exception ex) when (!IsDisposed)
        {
            ShowFailure(ex);
        }
        finally
        {
            if (!IsDisposed)
            {
                SetBusy(false);
            }
        }
    }

    private void SetBusy(bool busy)
    {
        if (!IsDisposed)
        {
            _card.Enabled = !busy;
        }
    }

    // ---------- helpers ----------

    private void ShowNotice(string text, bool isError)
    {
        _notice.Text = text;
        _notice.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    private void ShowFailure(Exception ex)
    {
        ShowNotice(ex is ServiceException ? ex.Message : "Something went wrong. Try again.", isError: true);
    }

    private static Button ActionButton(string text, bool primary)
    {
        Button button = new()
        {
            Text = text,
            Height = 38,
            AutoSize = true,
            Margin = new Padding(0, 6, 10, 0),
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

        // Set after the theme style, which pads 12px: the full label needs room and must not truncate.
        button.Padding = new Padding(14, 0, 14, 0);
        button.MinimumSize = new Size(0, 38);
        Theme.Round(button, Theme.RadiusControl);
        return button;
    }

    private static Label NewPill() => new()
    {
        AutoSize = true,
        Font = Theme.Body(9f, FontStyle.Bold),
        Padding = new Padding(10, 4, 10, 4),
        Margin = new Padding(0, 6, 10, 0),
    };

    private static void StylePill(Label label, string text, string tone)
    {
        (Color fore, Color back) = Theme.PillColors(tone);
        label.Text = text;
        label.ForeColor = fore;
        label.BackColor = back;
    }

    private static (Color Fore, Color Back) LinePill(string text) => Theme.PillColors(Tone(text));

    private static (Color Fore, Color Back) ReservationPill(string text) =>
        Theme.PillColors(text == "Active" ? "sage" : "muted");

    /// <summary>Maps a status or line state to a pill tone (web badge colors).</summary>
    private static string Tone(string text) => text.ToLowerInvariant() switch
    {
        "pending" or "waiting for approval" or "partially fulfilled" => "sun",
        "approved" or "ready for collection" or "fulfilled" or "done" => "sage",
        "rejected" or "cancelled" or "canceled" => "danger",
        _ => "muted",
    };

    private static string StatusText(RequisitionDetail d)
    {
        if (d.CancelApproved)
        {
            return "Cancelled";
        }

        return d.Status switch
        {
            "submitted" => "Submitted",
            "revised" => "Revised",
            "canceled" => "Cancelled",
            "done" => "Done",
            _ => d.Status,
        };
    }

    private static string Humanize(string text) =>
        string.Join(" ", text.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    /// <summary>The actions for one line, as text in the ACTION column. Shows the role-appropriate actions only.</summary>
    private static string ActionText(RequisitionDetailLine l)
    {
        List<string> actions = new();
        if (l.CanApprove)
        {
            actions.Add("Approve / Reject");
        }

        if (l.CanReserve)
        {
            actions.Add("Reserve Stock");
        }

        if (l.CanRelease)
        {
            actions.Add("Release Reservation");
        }

        if (l.CanIssue)
        {
            actions.Add("Issue");
        }

        return actions.Count == 0 ? "No action for your role" : string.Join(" · ", actions);
    }

    private static Label SectionTitle(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = Theme.Body(11f, FontStyle.Bold),
        ForeColor = Theme.Ink,
        Margin = new Padding(0, 10, 0, 6),
    };

    /// <summary>A muted caption above a bold value (web kv block).</summary>
    private static Control Fact(string caption, string value)
    {
        FlowLayoutPanel stack = new()
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Theme.White,
            Margin = new Padding(0, 0, 16, 8),
        };
        stack.Controls.Add(new Label { Text = caption, AutoSize = true, Font = Theme.Body(9.5f), ForeColor = Theme.Muted });
        stack.Controls.Add(new Label
        {
            Text = value,
            AutoSize = true,
            MaximumSize = new Size(260, 0),
            Font = Theme.Body(10.5f, FontStyle.Bold),
            ForeColor = Theme.Ink,
        });
        return stack;
    }

    private static FlowLayoutPanel Column(params Control[] items)
    {
        FlowLayoutPanel column = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.White,
            Padding = new Padding(0, 0, 16, 0),
        };
        column.Controls.AddRange(items);
        return column;
    }

    private static string Qty(decimal value, string unit) => $"{value.ToString("#,##0.####", CultureInfo.InvariantCulture)} {unit}";

    private static string Stamp(DateTimeOffset? at)
    {
        return at is { } t
            ? t.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture)
            : "Not recorded";
    }

    private static DataTable NewTable(params string[] columns)
    {
        DataTable table = new();
        foreach (string column in columns)
        {
            table.Columns.Add(column);
        }

        return table;
    }
}
