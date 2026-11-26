using System.Data;
using System.Drawing;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Adjustment Approvals page (web AdjustmentApprovals.js, route #inventory-approvals), opened from the Inventory header.
/// Two tabs: Adjustments (status filter, type filter, and search) and Disposal Requests (search only). Approve and Reject
/// open the decision popup (<see cref="DecisionNoteForm"/>) with an optional note. Shown only to users with adjust_stock.
/// Adjustments show their real status and type from the database. Approve and Reject are enabled only while a request is
/// waiting for approval. Limits of the current service data: disposals have no status or type filter, no expiry date, and no
/// requester id, so the expiry line and the "same person" notes are not shown.
/// </summary>
public sealed class AdjustmentApprovalsView : UserControl
{
    private const string AdjustmentsTab = "Adjustments";
    private const string DisposalsTab = "Disposal Requests";
    private const string WaitingText = "Waiting for Approval";
    private const string ApprovedText = "Approved";
    private const string RejectedText = "Rejected";
    private const string AllStatuses = "All";
    private const string AllTypes = "All Types";
    private const string ManualType = "Manual Adjustment";
    private const string DeliveryType = "Delivery Correction";
    private const string WrittenOffType = "Written Off";
    private const string StockCountType = "Stock Count";

    private readonly InventoryService _service;
    private readonly GridHost _adjustments = new();
    private readonly GridHost _disposals = new();
    private readonly TabStripBar _tabs = new() { Dock = DockStyle.Top };
    private readonly TextBox _adjSearch = new() { Name = "ApprovalsSearch", PlaceholderText = "Search item or reason..." };
    private readonly TextBox _dispSearch = new() { Name = "DisposalSearch", PlaceholderText = "Search item or reason..." };
    private readonly ComboBox _adjStatus = new() { Name = "ApprovalsStatusBox", DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _adjType = new() { Name = "ApprovalsTypeBox", DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly InputFrame _adjSearchFrame;
    private readonly InputFrame _dispSearchFrame;
    private readonly Button _approve;
    private readonly Button _reject;
    private readonly Label _notice = new();
    private readonly Panel _adjPane = new();
    private readonly Panel _dispPane = new();
    private IReadOnlyList<PendingAdjustmentRow> _allAdjustments = Array.Empty<PendingAdjustmentRow>();
    private IReadOnlyList<PendingDisposalRow> _pendingDisposals = Array.Empty<PendingDisposalRow>();

    /// <summary>Raised when the user clicks Back to Inventory.</summary>
    public event EventHandler? BackRequested;

    public AdjustmentApprovalsView(InventoryService service)
    {
        _service = service;

        Name = "AdjustmentApprovalsView";
        Dock = DockStyle.Fill;
        BackColor = Theme.Cream;
        Font = Theme.Body();
        Padding = new Padding(28, 22, 28, 22);

        _adjustments.Grid.MarkTwoLineColumn("ITEM");
        _adjustments.Grid.HideColumn("Id");
        _adjustments.Grid.MarkToneColumn("CHANGE (UNIT)", ChangeTone);
        _adjustments.Grid.MarkStatusColumn("STATUS", StatusPill);
        _adjustments.Grid.SelectionChanged += (_, _) => UpdateButtons();

        _disposals.Grid.MarkTwoLineColumn("ITEM");
        _disposals.Grid.HideColumn("Id");
        _disposals.Grid.MarkToneColumn("QUANTITY", _ => Theme.Danger);
        _disposals.Grid.MarkStatusColumn("STATUS", StatusPill);
        _disposals.Grid.SelectionChanged += (_, _) => UpdateButtons();

        // Web order: Waiting for Approval first (the default), then All, Approved, Rejected.
        _adjStatus.Items.AddRange(new object[] { WaitingText, AllStatuses, ApprovedText, RejectedText });
        _adjStatus.SelectedIndex = 0;
        _adjStatus.Font = Theme.Body(Theme.TextSm);
        _adjStatus.Width = 200;
        _adjStatus.SelectedIndexChanged += (_, _) => ApplyAdjustments();

        _adjType.Items.AddRange(new object[] { AllTypes, ManualType, DeliveryType, WrittenOffType, StockCountType });
        _adjType.SelectedIndex = 0;
        _adjType.Font = Theme.Body(Theme.TextSm);
        _adjType.Width = 200;
        _adjType.SelectedIndexChanged += (_, _) => ApplyAdjustments();

        _adjSearchFrame = new InputFrame(_adjSearch) { Width = 360 };
        _dispSearchFrame = new InputFrame(_dispSearch) { Width = 360 };
        _adjSearch.TextChanged += (_, _) => ApplyAdjustments();
        _dispSearch.TextChanged += (_, _) => ApplyDisposals();

        _tabs.Name = "ApprovalsTabs";
        _tabs.SetTabs(AdjustmentsTab, DisposalsTab);
        _tabs.SelectionChanged += (_, _) => ShowTab();

        _approve = FooterButton("Approve");
        _approve.Name = "ApprovalsApprove";
        Theme.StylePrimary(_approve);
        _reject = FooterButton("Reject");
        _reject.Name = "ApprovalsReject";
        Theme.StylePrimary(_reject);
        _approve.Click += async (_, _) => await DecideAsync(approve: true);
        _reject.Click += async (_, _) => await DecideAsync(approve: false);

        _notice.Name = "ApprovalsNotice";
        _notice.Dock = DockStyle.Top;
        _notice.Height = 28;
        _notice.Font = Theme.Body(Theme.TextSm);
        _notice.ForeColor = Theme.Muted;
        _notice.TextAlign = ContentAlignment.MiddleLeft;

        BuildPane(_adjPane, _adjustments, _adjSearchFrame, _adjStatus, _adjType);
        BuildPane(_dispPane, _disposals, _dispSearchFrame);

        // Web: Approve and Reject sit under the table. There is no Close button; Back to Inventory is at the top.
        Panel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            BackColor = Theme.White,
            Padding = new Padding(0, 12, 0, 12),
        };
        FlowLayoutPanel buttons = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.White,
        };
        buttons.Controls.Add(_approve);
        buttons.Controls.Add(_reject);
        footer.Controls.Add(buttons);

        // Card: tabs at the top, footer at the bottom, the active pane fills the middle.
        Panel card = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(20, 0, 20, 0) };
        card.Controls.Add(_adjPane);
        card.Controls.Add(_dispPane);
        card.Controls.Add(footer);
        card.Controls.Add(_tabs);

        Label title = new()
        {
            Dock = DockStyle.Fill,
            Text = "Adjustment Approvals",
            Font = Theme.Body(Theme.Text3xl, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.Cream,
        };

        Panel header = new() { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Cream };
        header.Controls.Add(title);

        // Add order: card fills, then the notice, then the header at the top.
        Controls.Add(card);
        Controls.Add(_notice);
        Controls.Add(header);

        ShowTab();
        Load += async (_, _) => await LoadAsync();
    }

    /// <summary>One tab's content: the grid fills the pane, and the filter row sits at its top.</summary>
    private static void BuildPane(Panel pane, GridHost host, Control search, params Control[] filters)
    {
        pane.Dock = DockStyle.Fill;
        pane.BackColor = Theme.White;

        FlowLayoutPanel row = new()
        {
            Dock = DockStyle.Top,
            Height = 56,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.White,
            Padding = new Padding(0, 10, 0, 10),
        };
        row.Controls.Add(search);
        foreach (Control filter in filters)
        {
            filter.Margin = new Padding(12, 0, 0, 0);
            row.Controls.Add(filter);
        }

        host.Dock = DockStyle.Fill;
        pane.Controls.Add(host);
        pane.Controls.Add(row);
    }

    private static Button FooterButton(string text)
    {
        Button button = new()
        {
            Text = text,
            AutoSize = true,
            Height = 38,
            Padding = new Padding(20, 0, 20, 0),
            Margin = new Padding(0, 0, 12, 0),
        };
        Theme.Round(button, Theme.RadiusControl);
        return button;
    }

    /// <summary>Web change colors: a negative change is red, anything else is teal.</summary>
    private static Color ChangeTone(string text) => text.StartsWith('-') ? Theme.Danger : Theme.Teal;

    /// <summary>Status badges: waiting is sun at 20%, approved is sage at 20%, rejected is danger at 12%.</summary>
    private static (Color Fore, Color Back) StatusPill(string text) => text switch
    {
        ApprovedText => (Theme.Teal, Theme.Tint(Theme.Sage, 0.20f)),
        RejectedText => (Theme.Danger, Theme.Tint(Theme.Danger, 0.12f)),
        _ => (Theme.Ink, Theme.Tint(Theme.Sun, 0.20f)),
    };

    /// <summary>Display name for a stored adjustment type (migrations 059 and 060).</summary>
    private static string TypeLabel(string code) => code switch
    {
        "delivery_correction" => DeliveryType,
        "written_off" => WrittenOffType,
        "stock_count" => StockCountType,
        _ => ManualType,
    };

    /// <summary>Display text for a stored adjustment status.</summary>
    private static string StatusText(string code) => code switch
    {
        "pending" => WaitingText,
        "approved" => ApprovedText,
        "rejected" => RejectedText,
        _ => code,
    };

    /// <summary>Whether a row's stored status matches the status filter choice.</summary>
    private static bool StatusMatches(string choice, string code) => choice switch
    {
        WaitingText => code == "pending",
        ApprovedText => code == "approved",
        RejectedText => code == "rejected",
        _ => true,
    };

    /// <summary>Web text match: the search box checks the item name and the reason.</summary>
    private static bool Matches(string query, string? first, string? second) =>
        query.Length == 0
        || (first?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
        || (second?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

    /// <summary>Web signed change: a plus sign for positive amounts, a minus sign for negative amounts.</summary>
    private static string SignedDelta(decimal value) =>
        value > 0 ? "+" + ViewText.Number(value) : ViewText.Number(value);

    private GridHost CurrentHost() => _tabs.SelectedIndex == 0 ? _adjustments : _disposals;

    private void ShowTab()
    {
        bool adjustments = _tabs.SelectedIndex == 0;
        _adjPane.Visible = adjustments;
        _dispPane.Visible = !adjustments;
        UpdateButtons();
    }

    /// <summary>
    /// Approve and Reject need a selected row that is still waiting. Approved and rejected adjustments show no decision buttons.
    /// Disposals are only ever listed while waiting, so any selected disposal can be decided.
    /// </summary>
    private void UpdateButtons()
    {
        DataRow? row = CurrentHost().Grid.SelectedRow;
        bool canDecide = row is not null && (_tabs.SelectedIndex == 1 || row["STATUS"].ToString() == WaitingText);
        _approve.Enabled = canDecide;
        _reject.Enabled = canDecide;
    }

    private void ShowNotice(string text, bool isError = false)
    {
        _notice.Text = text;
        _notice.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    private async Task LoadAsync()
    {
        try
        {
            _allAdjustments = await _service.GetAdjustmentsAsync();
            _pendingDisposals = await _service.GetPendingDisposalsAsync();

            int waiting = _allAdjustments.Count(a => a.Status == "pending");
            _tabs.SetTabText(0, $"{AdjustmentsTab} ({waiting} waiting)");
            _tabs.SetTabText(1, $"{DisposalsTab} ({_pendingDisposals.Count} waiting)");
            ApplyAdjustments();
            ApplyDisposals();
        }
        catch (ServiceException ex)
        {
            ShowNotice(ex.Message, isError: true);
        }
    }

    private void ApplyAdjustments()
    {
        string query = _adjSearch.Text.Trim();
        string status = _adjStatus.SelectedItem as string ?? WaitingText;
        string type = _adjType.SelectedItem as string ?? AllTypes;

        DataTable table = ViewText.NewTable("TYPE", "ITEM", "CHANGE (UNIT)", "BATCH", "REASON", "REQUESTED BY", "STATUS", "Id");

        foreach (PendingAdjustmentRow row in _allAdjustments)
        {
            if (!StatusMatches(status, row.Status))
            {
                continue;
            }

            string rowType = TypeLabel(row.AdjustmentType);
            if (type != AllTypes && rowType != type)
            {
                continue;
            }

            if (!Matches(query, row.ItemName, row.Reason))
            {
                continue;
            }

            table.Rows.Add(
                rowType,
                $"{row.ItemName}\n{row.ItemCode}",
                $"{SignedDelta(row.QtyDelta)} {row.UnitName}",
                row.BatchNumber ?? "No specific batch",
                row.Reason,
                row.RequesterName,
                StatusText(row.Status),
                row.Id.ToString());
        }

        _adjustments.ShowRows(table, _allAdjustments.Count == 0
            ? "No stock adjustments yet."
            : "No adjustments match these filters.");
        UpdateButtons();
    }

    private void ApplyDisposals()
    {
        string query = _dispSearch.Text.Trim();

        DataTable table = ViewText.NewTable("ITEM", "BATCH", "QUANTITY", "REASON", "EVIDENCE", "REQUESTED BY", "REQUESTED AT", "STATUS", "Id");

        foreach (PendingDisposalRow row in _pendingDisposals)
        {
            if (!Matches(query, row.ItemName, row.Reason))
            {
                continue;
            }

            table.Rows.Add(
                $"{row.ItemName}\n{row.ItemCode}",
                row.BatchNumber,
                $"\u2212{ViewText.Number(row.Qty)} {row.UnitName}",
                row.Reason,
                row.EvidenceRef ?? "\u2014",
                row.RequesterName,
                ViewText.DateTimeText(row.RequestedAt),
                WaitingText,
                row.Id.ToString());
        }

        _disposals.ShowRows(table, query.Length == 0
            ? "No disposal requests waiting for approval."
            : "No disposal requests match these filters.");
        UpdateButtons();
    }

    private async Task DecideAsync(bool approve)
    {
        bool disposal = _tabs.SelectedIndex == 1;
        System.Data.DataRow? row = CurrentHost().Grid.SelectedRow;

        if (row is null || !Guid.TryParse(row["Id"].ToString(), out Guid id))
        {
            return;
        }

        using DecisionNoteForm dialog = new(approve);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        string? note = string.IsNullOrWhiteSpace(dialog.Note) ? null : dialog.Note;

        try
        {
            if (disposal)
            {
                await _service.DecideDisposalAsync(id, approve, note);
            }
            else
            {
                await _service.DecideAdjustmentAsync(id, approve, note);
            }

            ShowNotice(ResultMessage(disposal, approve));
            await LoadAsync();
        }
        catch (ServiceException ex)
        {
            ShowNotice(ex.Message, isError: true);
        }
    }

    /// <summary>Web wording for each result (AdjustmentApprovals.js).</summary>
    private static string ResultMessage(bool disposal, bool approve) => (disposal, approve) switch
    {
        (false, true) => "Request approved. Stock has been updated.",
        (false, false) => "Request rejected.",
        (true, true) => "Disposal approved. Stock has been reduced.",
        _ => "Disposal request rejected.",
    };
}
