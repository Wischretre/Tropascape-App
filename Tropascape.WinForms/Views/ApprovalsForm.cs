using System.Data;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Adjustment Approvals (web AdjustmentApprovals.js): two tabs, Adjustments and Disposal Requests, each with a
/// search box, a "Waiting for Approval" status pill, and Approve and Reject buttons. Shown only to users with adjust_stock.
/// Approving posts the stock change; the service re-checks free stock, so a stale row cannot overdraw a batch.
/// The web's status and type filters need data the desktop service does not return yet; they are not shown.
/// </summary>
public sealed class ApprovalsForm : Form
{
    private const string AdjustmentsTab = "Adjustments";
    private const string DisposalsTab = "Disposal Requests";
    private const string WaitingText = "Waiting for Approval";

    private readonly InventoryService _service;
    private readonly GridHost _adjustments = new();
    private readonly GridHost _disposals = new();
    private readonly TabStripBar _tabs = new() { Dock = DockStyle.Top };
    private readonly TextBox _search = new() { Name = "ApprovalsSearch", PlaceholderText = "Search item or reason..." };
    private readonly InputFrame _searchFrame;
    private readonly Label _message = new();
    private readonly Button _approve;
    private readonly Button _reject;
    private IReadOnlyList<PendingAdjustmentRow> _pendingAdjustments = Array.Empty<PendingAdjustmentRow>();
    private IReadOnlyList<PendingDisposalRow> _pendingDisposals = Array.Empty<PendingDisposalRow>();

    /// <summary>True when at least one request was approved or rejected, so the caller can refresh.</summary>
    public bool Changed { get; private set; }

    public ApprovalsForm(InventoryService service)
    {
        _service = service;

        Text = "Adjustment Approvals";
        Name = "ApprovalsForm";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(980, 620);
        MinimumSize = new Size(760, 480);
        BackColor = Theme.White;
        Font = Theme.Body();

        _adjustments.Grid.MarkTwoLineColumn("ITEM / CODE");
        _adjustments.Grid.HideColumn("Id");
        _adjustments.Grid.MarkToneColumn("CHANGE", ChangeTone);
        _adjustments.Grid.MarkStatusColumn("STATUS", WaitingPill);
        _adjustments.Grid.SelectionChanged += (_, _) => UpdateButtons();

        _disposals.Grid.MarkTwoLineColumn("ITEM / CODE");
        _disposals.Grid.HideColumn("Id");
        _disposals.Grid.MarkToneColumn("QUANTITY", _ => Theme.Danger);
        _disposals.Grid.MarkStatusColumn("STATUS", WaitingPill);
        _disposals.Grid.SelectionChanged += (_, _) => UpdateButtons();
        _disposals.Visible = false;

        _searchFrame = new InputFrame(_search) { Width = 360 };
        _search.TextChanged += (_, _) => ApplyFilter();

        _tabs.Name = "ApprovalsTabs";
        _tabs.SetTabs(AdjustmentsTab, DisposalsTab);
        _tabs.SelectionChanged += (_, _) =>
        {
            _adjustments.Visible = _tabs.SelectedIndex == 0;
            _disposals.Visible = _tabs.SelectedIndex == 1;
            ApplyFilter();
        };

        _message.Padding = new Padding(24, 0, 0, 0);
        _message.TextAlign = ContentAlignment.MiddleLeft;
        _message.ForeColor = Theme.Muted;
        _message.Font = Theme.Body(Theme.TextSm);
        _message.Dock = DockStyle.Fill;

        // Web: Approve is teal, Reject is outlined red (REJECT_BTN), Close is secondary.
        _approve = FooterButton("Approve");
        _approve.Name = "ApprovalsApprove";
        Theme.StyleSolid(_approve, Theme.Teal);
        _reject = FooterButton("Reject");
        _reject.Name = "ApprovalsReject";
        Theme.StyleDanger(_reject);
        Button close = FooterButton("Close");
        close.Name = "ApprovalsClose";
        Theme.StyleSecondary(close);

        _approve.Click += async (_, _) => await DecideAsync(approve: true);
        _reject.Click += async (_, _) => await DecideAsync(approve: false);
        close.Click += (_, _) => Close();
        CancelButton = close;

        FlowLayoutPanel buttons = new()
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.White,
        };
        buttons.Controls.Add(close);
        buttons.Controls.Add(_reject);
        buttons.Controls.Add(_approve);

        Panel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            Padding = new Padding(24, 14, 24, 14),
            BackColor = Theme.White,
        };
        footer.Controls.Add(buttons);
        footer.Controls.Add(_message);

        // Filter row above the grids: search on the left, grids fill the rest.
        Panel filterRow = new()
        {
            Dock = DockStyle.Top,
            Height = 56,
            Padding = new Padding(0, 6, 0, 6),
            BackColor = Theme.White,
        };
        filterRow.Controls.Add(_searchFrame);

        Panel body = new() { Dock = DockStyle.Fill, Padding = new Padding(24, 0, 24, 0), BackColor = Theme.White };
        body.Controls.Add(_adjustments);
        body.Controls.Add(_disposals);
        body.Controls.Add(filterRow);

        // Add order: body (fills) first, then the footer, then the tabs at the top.
        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(_tabs);

        UpdateButtons();
        Shown += async (_, _) => await LoadAsync();
    }

    private static Button FooterButton(string text)
    {
        Button button = new() { Text = text, AutoSize = true, Height = 38, Padding = new Padding(16, 0, 16, 0), Margin = new Padding(10, 0, 0, 0) };
        Theme.Round(button, 8);
        return button;
    }

    /// <summary>Web change colors: a minus sign is red, anything else is teal.</summary>
    private static Color ChangeTone(string text) => text.StartsWith('-') ? Theme.Danger : Theme.Teal;

    /// <summary>Web "Waiting for Approval" badge: sun at 20% with ink text (bg-sun/20 text-ink).</summary>
    private static (Color Fore, Color Back) WaitingPill(string text) => (Theme.Ink, Theme.Tint(Theme.Sun, 0.20f));

    private GridHost CurrentHost() => _tabs.SelectedIndex == 0 ? _adjustments : _disposals;

    private void UpdateButtons()
    {
        bool hasSelection = CurrentHost().Grid.SelectedRow is not null;
        _approve.Enabled = hasSelection;
        _reject.Enabled = hasSelection;
    }

    private void ShowMessage(string text, bool isError = false)
    {
        _message.Text = text;
        _message.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    private async Task LoadAsync()
    {
        try
        {
            _pendingAdjustments = await _service.GetPendingAdjustmentsAsync();
            _pendingDisposals = await _service.GetPendingDisposalsAsync();

            _tabs.SetTabText(0, $"{AdjustmentsTab} ({_pendingAdjustments.Count} waiting)");
            _tabs.SetTabText(1, $"{DisposalsTab} ({_pendingDisposals.Count} waiting)");
            ApplyFilter();
        }
        catch (ServiceException ex)
        {
            ShowMessage(ex.Message, isError: true);
        }
    }

    /// <summary>Applies the search box to the current tab's pending rows.</summary>
    private void ApplyFilter()
    {
        string query = _search.Text.Trim();

        if (_tabs.SelectedIndex == 0)
        {
            _adjustments.ShowRows(AdjustmentTable(query), EmptyText("No adjustments are waiting for approval.", query));
        }
        else
        {
            _disposals.ShowRows(DisposalTable(query), EmptyText("No disposal requests are waiting for approval.", query));
        }

        UpdateButtons();
    }

    private static string EmptyText(string noRequests, string query) =>
        query.Length == 0 ? noRequests : "No requests match your search.";

    private static bool Matches(string query, params string?[] fields)
    {
        return query.Length == 0
            || fields.Any(field => field?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);
    }

    private DataTable AdjustmentTable(string query)
    {
        DataTable table = ViewText.NewTable("ITEM / CODE", "CHANGE", "BATCH", "REASON", "REQUESTED BY", "STATUS", "Id");

        foreach (PendingAdjustmentRow row in _pendingAdjustments)
        {
            if (!Matches(query, row.ItemName, row.ItemCode, row.Reason))
            {
                continue;
            }

            table.Rows.Add(
                $"{row.ItemName}\n{row.ItemCode}",
                $"{row.QtyDelta.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture)} {row.UnitName}",
                row.BatchNumber ?? "No specific batch",
                row.Reason,
                row.RequesterName,
                WaitingText,
                row.Id.ToString());
        }

        return table;
    }

    private DataTable DisposalTable(string query)
    {
        DataTable table = ViewText.NewTable("ITEM / CODE", "QUANTITY", "BATCH", "REASON", "REQUESTED BY", "STATUS", "Id");

        foreach (PendingDisposalRow row in _pendingDisposals)
        {
            if (!Matches(query, row.ItemName, row.ItemCode, row.Reason))
            {
                continue;
            }

            table.Rows.Add(
                $"{row.ItemName}\n{row.ItemCode}",
                $"{ViewText.Number(row.Qty)} {row.UnitName}",
                row.BatchNumber,
                row.Reason,
                row.RequesterName,
                WaitingText,
                row.Id.ToString());
        }

        return table;
    }

    private async Task DecideAsync(bool approve)
    {
        System.Data.DataRow? row = CurrentHost().Grid.SelectedRow;

        if (row is null || !Guid.TryParse(row["Id"].ToString(), out Guid id))
        {
            return;
        }

        using DecisionNoteForm dialog = new(approve);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        string? note = string.IsNullOrWhiteSpace(dialog.Note) ? null : dialog.Note;

        try
        {
            if (_tabs.SelectedIndex == 0)
            {
                await _service.DecideAdjustmentAsync(id, approve, note);
            }
            else
            {
                // The note is saved for both adjustments and disposals (web AdjustmentApprovals.js).
                await _service.DecideDisposalAsync(id, approve, note);
            }

            Changed = true;
            ShowMessage(approve ? "Request approved." : "Request rejected.");
            await LoadAsync();
        }
        catch (ServiceException ex)
        {
            ShowMessage(ex.Message, isError: true);
        }
    }
}
