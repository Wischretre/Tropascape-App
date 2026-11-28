using System.Data;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Requisition History (web RequisitionActions.js). Two tabs: Cancellation Requests (approvers approve or reject) and
/// Waiting for Collection (the requester confirms receipt; fulfillers record a follow-up). Lists are newest first.
/// Goods waiting 24 hours or more are marked Overdue, the same rule as the web.
/// </summary>
public sealed class RequisitionHistoryView : UserControl
{
    private const string CancelTab = "Cancellation Requests";
    private const string CollectTab = "Waiting for Collection";
    private const string LoadError = "Could not load requisition history. Try again.";
    private const string NoAccess = "Requisitions are not available for your role.";

    private readonly RequisitionService _service;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Guid _me;
    private readonly bool _any;
    private readonly bool _canDecide;
    private readonly bool _canFollowUp;
    private readonly List<string> _tabNames = new();

    private readonly Label _notice = new();
    private readonly TabStripBar _tabs = new();
    private readonly GridHost _cancelHost = new();
    private readonly GridHost _collectHost = new();
    private readonly FlowLayoutPanel _actionBar = new();
    private readonly Button _approve = ActionButton("Approve", primary: true);
    private readonly Button _reject = ActionButton("Reject", primary: true);
    private readonly Button _confirm = ActionButton("Confirm Receipt", primary: true);
    private readonly Button _followUp = ActionButton("Record Follow-up", primary: true);
    private Panel _card = new();

    /// <summary>Raised when Back to Requisitions is clicked.</summary>
    public event EventHandler? BackRequested;

    public RequisitionHistoryView(RequisitionService service, IReadOnlyDictionary<string, bool> permissions)
    {
        _service = service;
        _me = service.CurrentUserId();

        Name = "RequisitionHistoryView";
        Dock = DockStyle.Fill;
        BackColor = Theme.Cream;

        _canDecide = Has(permissions, PermissionCodes.ApproveRequisition);
        _canFollowUp = Has(permissions, PermissionCodes.FulfillRequisition);
        _any = _canDecide || _canFollowUp
            || Has(permissions, PermissionCodes.SubmitRequisition)
            || Has(permissions, PermissionCodes.RequestRequisitionCancel)
            || Has(permissions, PermissionCodes.ViewRequisitions);

        BuildLayout();
        WireEvents();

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

    private static bool Has(IReadOnlyDictionary<string, bool> permissions, string code) =>
        permissions.TryGetValue(code, out bool granted) && granted;

    // ---------- layout ----------

    private void BuildLayout()
    {
        Label title = new()
        {
            Dock = DockStyle.Fill,
            Text = "Requisition History",
            Font = Theme.Body(26f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.Cream,
        };

        FlowLayoutPanel right = new()
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Cream,
            Padding = new Padding(0, 8, 0, 8),
        };
        Panel header = new() { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Cream };
        header.Controls.Add(title);
        header.Controls.Add(right);

        _notice.AutoSize = true;
        _notice.Font = Theme.Body(9.5f);
        _notice.ForeColor = Theme.Muted;
        _notice.Margin = new Padding(0, 0, 0, 8);

        // Tabs and their panes. Approvers see the cancellation tab first; everyone with access sees collection.
        if (_canDecide)
        {
            _tabNames.Add(CancelTab);
        }

        _tabNames.Add(CollectTab);
        _tabs.SetTabs(_tabNames.ToArray());

        _cancelHost.Dock = DockStyle.Fill;
        _cancelHost.Grid.MarkTwoLineColumn("REQUEST / REQUESTER");
        _cancelHost.Grid.HideColumn("CancellationId");
        _cancelHost.Grid.HideColumn("RequisitionId");
        _cancelHost.Grid.HideColumn("RequesterId");
        _cancelHost.Grid.SelectionChanged += (_, _) => UpdateActions();

        _collectHost.Dock = DockStyle.Fill;
        _collectHost.Grid.MarkTwoLineColumn("REQUEST / REQUESTER");
        _collectHost.Grid.HideColumn("RequisitionId");
        _collectHost.Grid.HideColumn("RequesterId");
        _collectHost.Grid.SelectionChanged += (_, _) => UpdateActions();

        Panel paneHost = new() { Dock = DockStyle.Fill, BackColor = Theme.White };
        paneHost.Controls.Add(_cancelHost);
        paneHost.Controls.Add(_collectHost);

        _tabs.Dock = DockStyle.Top;

        _actionBar.Dock = DockStyle.Bottom;
        _actionBar.Height = 64;
        _actionBar.FlowDirection = FlowDirection.LeftToRight;
        _actionBar.WrapContents = false;
        _actionBar.BackColor = Theme.White;
        _actionBar.Padding = new Padding(0, 12, 0, 12);
        _actionBar.Controls.Add(_approve);
        _actionBar.Controls.Add(_reject);
        _actionBar.Controls.Add(_confirm);
        _actionBar.Controls.Add(_followUp);

        Panel card = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(20, 0, 20, 0) };
        card.Controls.Add(paneHost);
        card.Controls.Add(_tabs);
        card.Controls.Add(_actionBar);
        _card = card;

        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Theme.Cream,
            Padding = new Padding(28, 22, 28, 22),
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(_notice, 0, 1);
        layout.Controls.Add(card, 0, 2);
        Controls.Add(layout);
    }

    private void WireEvents()
    {
        _tabs.SelectionChanged += (_, _) =>
        {
            _cancelHost.Visible = CurrentTab == CancelTab;
            _collectHost.Visible = CurrentTab == CollectTab;
            UpdateActions();
        };

        _approve.Click += async (_, _) =>
        {
            if (SelectedCancellationId() is { } id)
            {
                await RunAsync(() => _service.DecideCancellationAsync(id, approve: true), () => "Cancellation approved. Reserved stock released.");
            }
        };

        _reject.Click += async (_, _) => await RejectAsync();

        _confirm.Click += async (_, _) => await ConfirmReceiptAsync();

        _followUp.Click += async (_, _) =>
        {
            if (SelectedCollection() is { } c)
            {
                await RunAsync(() => _service.RecordFollowUpAsync(c.RequisitionId), () => "Follow-up recorded.");
            }
        };
    }

    private string CurrentTab => _tabNames.Count == 0 ? string.Empty : _tabNames[_tabs.SelectedIndex];

    // ---------- loading ----------

    private async Task LoadAsync()
    {
        if (!_any)
        {
            ShowNotice(NoAccess, isError: true);
            return;
        }

        try
        {
            if (_canDecide)
            {
                IReadOnlyList<RequisitionCancellationRow> cancels = await _service.GetCancellationRequestsAsync(_cancellation.Token);
                if (IsDisposed)
                {
                    return;
                }

                _cancelHost.ShowRows(CancelTable(cancels), "No cancellation requests waiting.");
                SetTabText(CancelTab, cancels.Count);
            }

            IReadOnlyList<RequisitionCollectionRow> waiting = await _service.GetCollectionsWaitingAsync(_cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            _collectHost.ShowRows(CollectTable(waiting), "Nothing is waiting for collection.");
            SetTabText(CollectTab, waiting.Count);
            UpdateActions();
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

    private void SetTabText(string name, int count)
    {
        int index = _tabNames.IndexOf(name);
        if (index < 0)
        {
            return;
        }

        _tabs.SetTabText(index, count > 0 ? $"{name} ({count})" : name);
    }

    private static DataTable CancelTable(IEnumerable<RequisitionCancellationRow> cancels)
    {
        DataTable table = NewTable("REQUEST / REQUESTER", "REASON", "CancellationId", "RequisitionId", "RequesterId");
        foreach (RequisitionCancellationRow c in cancels)
        {
            table.Rows.Add(
                $"{c.Code}\nRequested by {c.RequestedByName}",
                c.Reason,
                c.Id.ToString(),
                c.RequisitionId.ToString(),
                c.RequestedBy.ToString());
        }

        return table;
    }

    private static DataTable CollectTable(IEnumerable<RequisitionCollectionRow> waiting)
    {
        DataTable table = NewTable("REQUEST / REQUESTER", "ISSUED", "WAITING", "RequisitionId", "RequesterId");
        foreach (RequisitionCollectionRow c in waiting)
        {
            TimeSpan age = DateTimeOffset.UtcNow - c.IssuedAt;
            int days = (int)age.TotalDays;
            string waitingText = days == 0 ? "Less than a day" : $"{days} {(days == 1 ? "day" : "days")}";
            if (age.TotalHours >= 24)
            {
                waitingText += " · Overdue";
            }

            table.Rows.Add(
                $"{c.Code}\n{c.Requester}",
                Stamp(c.IssuedAt),
                waitingText,
                c.RequisitionId.ToString(),
                c.RequesterId.ToString());
        }

        return table;
    }

    // ---------- selection and actions ----------

    private Guid? SelectedCancellationId()
    {
        DataRow? row = _cancelHost.Grid.SelectedRow;
        return row is not null && Guid.TryParse(row["CancellationId"].ToString(), out Guid id) ? id : (Guid?)null;
    }

    private (Guid RequisitionId, Guid RequesterId)? SelectedCollection()
    {
        DataRow? row = _collectHost.Grid.SelectedRow;
        if (row is null
            || !Guid.TryParse(row["RequisitionId"].ToString(), out Guid requisitionId)
            || !Guid.TryParse(row["RequesterId"].ToString(), out Guid requesterId))
        {
            return null;
        }

        return (requisitionId, requesterId);
    }

    /// <summary>Shows the actions for the current tab; Confirm Receipt only for the requester's own request.</summary>
    private void UpdateActions()
    {
        bool onCancel = CurrentTab == CancelTab;
        bool onCollect = CurrentTab == CollectTab;
        bool hasCancel = SelectedCancellationId() is not null;
        (Guid RequisitionId, Guid RequesterId)? collection = SelectedCollection();

        _approve.Visible = onCancel;
        _reject.Visible = onCancel;
        _approve.Enabled = hasCancel;
        _reject.Enabled = hasCancel;

        _confirm.Visible = onCollect;
        _confirm.Enabled = collection is { } c && c.RequesterId == _me;
        _followUp.Visible = onCollect && _canFollowUp;
        _followUp.Enabled = collection is not null;
    }

    private async Task RejectAsync()
    {
        if (SelectedCancellationId() is not { } id)
        {
            return;
        }

        using ConfirmActionForm confirm = new(
            "Reject Cancellation Request?",
            "The request stays open for the requester. Nothing is cancelled and no stock changes.",
            "Reject",
            danger: true);

        if (confirm.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        await RunAsync(() => _service.DecideCancellationAsync(id, approve: false), () => "Cancellation rejected.");
    }

    private async Task ConfirmReceiptAsync()
    {
        if (SelectedCollection() is not { } c)
        {
            return;
        }

        string? code = null;
        await RunAsync(
            async () => { code = await _service.ConfirmReceiptAsync(c.RequisitionId); },
            () => code is null
                ? "Collection confirmed. The Requisition Form remains open until all items are issued and signed for."
                : $"Collection confirmed. IS/AR {code} was saved and queued for email. The Requisition Form is done.");
    }

    /// <summary>Runs one action, then reloads both lists and shows the result. Failures appear in the notice line.</summary>
    private async Task RunAsync(Func<Task> action, Func<string> success)
    {
        SetBusy(true);
        try
        {
            await action();
            ShowNotice(success(), isError: false);
            await LoadAsync();
        }
        catch (OperationCanceledException)
        {
            // The view was closed while the action ran.
        }
        catch (Exception ex) when (!IsDisposed)
        {
            ShowNotice(ex is ServiceException ? ex.Message : "Something went wrong. Try again.", isError: true);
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

    private void ShowNotice(string text, bool isError)
    {
        _notice.Text = text;
        _notice.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    // ---------- helpers ----------

    private static Button ActionButton(string text, bool primary)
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

        button.Padding = new Padding(14, 0, 14, 0);
        button.MinimumSize = new Size(0, 38);
        Theme.Round(button, Theme.RadiusControl);
        return button;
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

    private static string Stamp(DateTimeOffset? at)
    {
        return at is { } t
            ? t.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture)
            : "Not recorded";
    }
}
