using System.Data;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>Sent when a request should open on its full details page (web #requisition-details).</summary>
public sealed class RequisitionOpenedEventArgs : EventArgs
{
    public RequisitionOpenedEventArgs(Guid requisitionId, bool isBulk)
    {
        RequisitionId = requisitionId;
        IsBulk = isBulk;
    }

    public Guid RequisitionId { get; }

    public bool IsBulk { get; }
}

/// <summary>
/// Requisition queue (web RequisitionQueue.js). Header: History (left) and + Create Requisition (right). Four KPI cards
/// (Open Requests, Pending Approval, Ready for Collection, Partially Fulfilled). Tabs follow the signed-in user's permissions:
/// All Requests, My Requests, and Drafts. Under the tabs, a filter bar (search, status, type, month) filters the table live.
/// View Details, or a double-click, opens the compact Request Details preview. Its Open Full Details raises FullDetailsRequested.
/// History raises HistoryRequested (cancellation decisions and collection live there, as on the web).
/// </summary>
public sealed class RequisitionView : UserControl, IReloadableView
{
    private const string AllKey = "all";
    private const string MineKey = "mine";
    private const string DraftsKey = "drafts";
    private const string LoadError = "Could not load requisitions. Try again.";
    private const string NoAccess = "Requisitions are not available for your role.";
    private const string NoData = "No requisitions yet.";
    private const string NoMatch = "No requisitions match these filters.";

    private sealed record PageSpec(string Key, string Name, GridHost Host);

    private sealed record FilterOption(string Key, string Text)
    {
        public override string ToString() => Text;
    }

    private readonly RequisitionService _service;
    private readonly IReadOnlyDictionary<string, bool> _permissions;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly bool _seesAll;
    private readonly bool _any;
    private readonly List<PageSpec> _pages = new();
    private readonly Dictionary<Guid, RequisitionDraftRow> _drafts = new();
    private readonly Dictionary<Guid, RequisitionLineRow> _lineRows = new();
    private List<RequisitionLineRow> _lineSet = new();
    private readonly TabStripBar _tabs = new();
    private readonly FlowLayoutPanel _toolbar = new();
    private readonly FlowLayoutPanel _filterBar = new();
    private readonly Label _notice = new();
    private readonly Button _newRequest;
    private readonly Button _history;
    private readonly Button _viewDetails;
    private readonly Button _editDraft;
    private readonly Button _submitDraft;
    private readonly Button _discardDraft;
    private readonly TextBox _search = new();
    private readonly ComboBox _stateFilter = new();
    private readonly ComboBox _typeFilter = new();
    private readonly ComboBox _monthFilter = new();
    private readonly KpiCard _openValue = new("Open Requests", "0", Icons.Folder);
    private readonly KpiCard _pendingValue = new("Pending Approval", "0", Icons.Clock);
    private readonly KpiCard _readyValue = new("Ready for Collection", "0", Icons.Box);
    private readonly KpiCard _partialValue = new("Partially Fulfilled", "0", Icons.HalfCircle);
    private bool _loadStarted;

    /// <summary>Raised when the History button is clicked. The host opens the Requisition History page.</summary>
    public event EventHandler? HistoryRequested;

    /// <summary>Raised when Open Full Details is chosen in the preview. The host opens the full details page.</summary>
    public event EventHandler<RequisitionOpenedEventArgs>? FullDetailsRequested;

    public RequisitionView(RequisitionService service, IReadOnlyDictionary<string, bool> permissions)
    {
        _service = service;
        _permissions = permissions;

        bool submit = Has(PermissionCodes.SubmitRequisition);
        bool approve = Has(PermissionCodes.ApproveRequisition);
        bool fulfill = Has(PermissionCodes.FulfillRequisition);
        bool view = Has(PermissionCodes.ViewRequisitions);
        bool cancel = Has(PermissionCodes.RequestRequisitionCancel);
        _seesAll = approve || fulfill || view;
        _any = submit || approve || fulfill || view || cancel;

        Dock = DockStyle.Fill;
        BackColor = Theme.Cream;
        AutoScaleMode = AutoScaleMode.None;

        // Header order as on the web: History on the left, + Create Requisition on the right
        _history = ToolButton("History", primary: false, (_, _) => HistoryRequested?.Invoke(this, EventArgs.Empty));
        _newRequest = ToolButton("+ Create Requisition", primary: true, (_, _) => NewRequest());
        _viewDetails = ToolButton("View Details", primary: true, (_, _) => OpenSelected());
        _editDraft = ToolButton("Edit Draft", primary: true, (_, _) => EditDraft());
        _submitDraft = ToolButton("Submit Draft", primary: true, (_, _) => SubmitDraft());
        _discardDraft = ToolButton("Discard Draft", primary: true, (_, _) => DiscardDraft());

        if (_any)
        {
            if (_seesAll)
            {
                AddPage(AllKey, "All Requests");
            }

            if (submit || !_seesAll)
            {
                AddPage(MineKey, "My Requests");
            }

            if (submit)
            {
                AddPage(DraftsKey, "Drafts");
            }
        }

        ConfigureFilters();
        BuildLayout();
        ShowSelectedPage();

        if (_any)
        {
            _tabs.SetTabs(_pages.Select(p => p.Name).ToArray());
            _tabs.SelectionChanged += async (_, _) =>
            {
                ShowSelectedPage();
                await LoadSelectedAsync();
            };
        }
        else
        {
            SetNotice(NoAccess, isError: true);
        }

        // The first load runs when the view is loaded or first becomes visible, whichever comes first.
        Load += async (_, _) => await LoadFirstTimeAsync();
        VisibleChanged += async (_, _) =>
        {
            if (Visible)
            {
                await LoadFirstTimeAsync();
            }
        };
    }

    /// <summary>Shows a notice above the queue, for example after a revise created a draft.</summary>
    public void ShowNotice(string text) => SetNotice(text, isError: false);

    private bool Has(string code) => _permissions.TryGetValue(code, out bool granted) && granted;

    /// <summary>Refreshes the visible tab's data. Used when the cached screen is shown again.</summary>
    public async Task ReloadAsync()
    {
        _loadStarted = true;
        await LoadTabCountsAsync();
        await LoadSelectedAsync();
    }

    /// <summary>Loads each request tab and Drafts once, so every tab count is current at load and reload.</summary>
    private async Task LoadTabCountsAsync()
    {
        foreach (PageSpec page in _pages)
        {
            try
            {
                int count = page.Key == DraftsKey
                    ? (await _service.GetDraftsAsync(_cancellation.Token)).Count
                    : (await _service.GetLinesAsync(page.Key == MineKey, _cancellation.Token)).Count;

                if (!IsDisposed)
                {
                    SetPageCount(page.Key, count);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // The selected tab shows its own error when it loads.
            }
        }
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

    private async Task LoadFirstTimeAsync()
    {
        if (_loadStarted)
        {
            return;
        }

        _loadStarted = true;
        await LoadSelectedAsync();
    }

    // ---------- layout ----------

    private void BuildLayout()
    {
        Label title = new()
        {
            Dock = DockStyle.Fill,
            Text = "Requisition",
            Font = Theme.Body(26f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.Cream,
        };

        FlowLayoutPanel headerActions = new()
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Cream,
            Padding = new Padding(0, 8, 0, 8),
        };
        headerActions.Controls.Add(_history);
        headerActions.Controls.Add(_newRequest);

        Panel header = new() { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Cream };
        header.Controls.Add(title);
        header.Controls.Add(headerActions);

        _notice.AutoSize = true;
        _notice.Font = Theme.Body(9.5f);
        _notice.ForeColor = Theme.Muted;
        _notice.Margin = new Padding(0, 0, 0, 8);

        // Four KPI cards (web STATS), 12 px gaps
        TableLayoutPanel stats = PageLayout.KpiStrip(_openValue, _pendingValue, _readyValue, _partialValue);

        Card card = new() { Dock = DockStyle.Fill, Radius = 12, Padding = Padding.Empty };
        Panel inner = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(20, 0, 20, 0) };

        Panel hostPanel = new() { Dock = DockStyle.Fill, BackColor = Theme.White };
        foreach (PageSpec page in _pages)
        {
            page.Host.Dock = DockStyle.Fill;
            hostPanel.Controls.Add(page.Host);
        }

        Panel footer = new() { Dock = DockStyle.Bottom, Height = 64, BackColor = Theme.White, Padding = new Padding(0, 12, 0, 12) };
        _toolbar.Dock = DockStyle.Fill;
        _toolbar.FlowDirection = FlowDirection.LeftToRight;
        _toolbar.WrapContents = false;
        _toolbar.BackColor = Theme.White;
        _toolbar.Controls.Add(_viewDetails);
        _toolbar.Controls.Add(_editDraft);
        _toolbar.Controls.Add(_submitDraft);
        _toolbar.Controls.Add(_discardDraft);
        footer.Controls.Add(_toolbar);

        _tabs.Dock = DockStyle.Top;

        // Filter bar sits under the tabs. Docking: the last added control docks first, so tabs go on top.
        _filterBar.Dock = DockStyle.Top;
        _filterBar.Height = 56;
        _filterBar.FlowDirection = FlowDirection.LeftToRight;
        _filterBar.WrapContents = false;
        _filterBar.BackColor = Theme.White;
        _filterBar.Padding = new Padding(0, 14, 0, 10);
        _filterBar.Controls.Add(_search);
        _filterBar.Controls.Add(_stateFilter);
        _filterBar.Controls.Add(_typeFilter);
        _filterBar.Controls.Add(_monthFilter);

        inner.Controls.Add(hostPanel);
        inner.Controls.Add(_filterBar);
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
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));   // 3 KPI row
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));   // 4 gap
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // 5 card

        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(_notice, 0, 1);
        layout.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Cream }, 0, 2);
        layout.Controls.Add(stats, 0, 3);
        layout.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Cream }, 0, 4);
        layout.Controls.Add(card, 0, 5);

        Controls.Add(layout);
    }

    private void ConfigureFilters()
    {
        _search.Width = 360;
        _search.Height = 30;
        _search.Font = Theme.Body(10f);
        _search.Margin = new Padding(0, 0, 10, 0);
        _search.PlaceholderText = _seesAll
            ? "Search request code, requester or item..."
            : "Search request code or item...";
        _search.TextChanged += (_, _) => ShowLines();

        // Same order as the web: All Types lists Bulk before Non-Bulk
        _typeFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        _typeFilter.Width = 160;
        _typeFilter.Font = Theme.Body(10f);
        _typeFilter.Margin = new Padding(0, 0, 10, 0);
        _typeFilter.Items.AddRange(new object[]
        {
            new FilterOption(string.Empty, "All Types"),
            new FilterOption("Bulk", "Bulk"),
            new FilterOption("Non-Bulk", "Non-Bulk"),
        });
        _typeFilter.SelectedIndex = 0;
        _typeFilter.SelectedIndexChanged += (_, _) => ShowLines();

        _stateFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        _stateFilter.Width = 180;
        _stateFilter.Font = Theme.Body(10f);
        _stateFilter.Margin = new Padding(0, 0, 10, 0);
        _stateFilter.Items.Add(new FilterOption(string.Empty, "All Statuses"));
        _stateFilter.SelectedIndex = 0;
        _stateFilter.SelectedIndexChanged += (_, _) => ShowLines();

        _monthFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        _monthFilter.Width = 180;
        _monthFilter.Font = Theme.Body(10f);
        _monthFilter.Margin = new Padding(0, 0, 10, 0);
        _monthFilter.Items.Add(new FilterOption(string.Empty, "All Months"));
        _monthFilter.SelectedIndex = 0;
        _monthFilter.SelectedIndexChanged += (_, _) => ShowLines();
    }

    private void AddPage(string key, string name)
    {
        GridHost host = new();
        host.Dock = DockStyle.Fill;

        switch (key)
        {
            case DraftsKey:
                host.Grid.MarkTwoLineColumn("ITEM / CODE");
                host.Grid.HideColumn("DraftId");
                host.Grid.HideColumn("ItemId");
                break;

            default:
                host.Grid.MarkTwoLineColumn("REQUEST / ITEM");
                host.Grid.MarkStatusColumn("STATUS");
                host.Grid.HideColumn("LineId");
                host.Grid.HideColumn("RequisitionId");
                if (!_seesAll)
                {
                    host.Grid.HideColumn("REQUESTER");
                }

                host.Grid.RowActivated += (_, _) => OpenSelected();
                break;
        }

        host.Grid.SelectionChanged += (_, _) => UpdateToolbar();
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

    private static Label KpiValue() => new()
    {
        AutoSize = true,
        Text = "0",
        Font = Theme.Body(20f, FontStyle.Bold),
        ForeColor = Theme.Ink,
    };

    /// <summary>One KPI card: the title in muted text, the count in bold below it.</summary>
    private static Card StatCard(string title, Label value)
    {
        FlowLayoutPanel stack = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.White,
        };
        stack.Controls.Add(new Label { Text = title, AutoSize = true, Font = Theme.Body(9.5f), ForeColor = Theme.Muted });
        stack.Controls.Add(value);

        Card card = new()
        {
            Dock = DockStyle.Fill,
            Radius = 12,
            Padding = new Padding(16, 12, 16, 12),
            Margin = new Padding(0, 0, 12, 0),
        };
        card.Controls.Add(stack);
        return card;
    }

    private void ShowSelectedPage()
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            _pages[i].Host.Visible = i == _tabs.SelectedIndex;
        }

        // The filter bar belongs to the request tabs, not to Drafts
        bool isDrafts = CurrentPage()?.Key == DraftsKey;
        _filterBar.Visible = _pages.Count > 0 && !isDrafts;

        UpdateToolbar();
    }

    private PageSpec? CurrentPage() => _pages.Count == 0 ? null : _pages[_tabs.SelectedIndex];

    private DataRow? SelectedRow() => CurrentPage()?.Host.Grid.SelectedRow;

    /// <summary>Shows the footer actions that fit the current tab, enabled when a row is selected.</summary>
    private void UpdateToolbar()
    {
        bool submit = Has(PermissionCodes.SubmitRequisition);
        _newRequest.Visible = submit;
        _history.Visible = _any;

        PageSpec? page = CurrentPage();
        bool hasRow = page?.Host.Grid.SelectedRow is not null;
        bool onDrafts = page?.Key == DraftsKey;

        _viewDetails.Visible = page is not null && !onDrafts;
        _viewDetails.Enabled = hasRow && !onDrafts;

        _editDraft.Visible = onDrafts;
        _submitDraft.Visible = onDrafts;
        _discardDraft.Visible = onDrafts;
        _editDraft.Enabled = hasRow && onDrafts;
        _submitDraft.Enabled = hasRow && onDrafts;
        _discardDraft.Enabled = hasRow && onDrafts;
    }

    /// <summary>Adds the count to a tab label, e.g. "Drafts (2)". Zero shows the plain name.</summary>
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

    private async Task LoadSelectedAsync()
    {
        PageSpec? page = CurrentPage();
        if (page is null)
        {
            return;
        }

        try
        {
            switch (page.Key)
            {
                case AllKey:
                case MineKey:
                {
                    IReadOnlyList<RequisitionLineRow> rows = await _service.GetLinesAsync(page.Key == MineKey, _cancellation.Token);
                    if (IsDisposed)
                    {
                        return;
                    }

                    _lineSet = rows.ToList();
                    _lineRows.Clear();
                    foreach (RequisitionLineRow r in rows)
                    {
                        _lineRows[r.LineId] = r;
                    }

                    UpdateStats(rows);
                    RefreshFilterChoices(rows);
                    ShowLines();
                    break;
                }

                case DraftsKey:
                {
                    IReadOnlyList<RequisitionDraftRow> drafts = await _service.GetDraftsAsync(_cancellation.Token);
                    if (IsDisposed)
                    {
                        return;
                    }

                    _drafts.Clear();
                    foreach (RequisitionDraftRow d in drafts)
                    {
                        _drafts[d.Id] = d;
                    }

                    page.Host.ShowRows(DraftTable(drafts), "No drafts saved.");
                    SetPageCount(DraftsKey, drafts.Count);
                    break;
                }
            }

            UpdateToolbar();
        }
        catch (OperationCanceledException)
        {
            // The view was closed while loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            page.Host.ShowMessage(ex.Message, isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            page.Host.ShowMessage(LoadError, isError: true);
        }
    }

    /// <summary>The four KPI counts (web STATS), from the lines loaded for the current request tab.</summary>
    private void UpdateStats(IReadOnlyList<RequisitionLineRow> rows)
    {
        int open = rows
            .Where(r => r.LineStatus is "pending" or "approved" or "partially_fulfilled")
            .Select(r => r.RequisitionId)
            .Distinct()
            .Count();

        _openValue.SetValue(open.ToString(CultureInfo.InvariantCulture));
        _pendingValue.SetValue(rows.Count(r => r.LineStatus == "pending").ToString(CultureInfo.InvariantCulture));
        _readyValue.SetValue(rows.Count(r => r.StateLabel == "Ready for Collection").ToString(CultureInfo.InvariantCulture));
        _partialValue.SetValue(rows.Count(r => r.LineStatus == "partially_fulfilled").ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Fills the status and month lists from the loaded lines. Each keeps the choice the user already made.</summary>
    private void RefreshFilterChoices(IReadOnlyList<RequisitionLineRow> rows)
    {
        List<FilterOption> states = new() { new FilterOption(string.Empty, "All Statuses") };
        states.AddRange(rows.Select(r => r.StateLabel).Distinct().OrderBy(s => s, StringComparer.Ordinal)
            .Select(s => new FilterOption(s, s)));
        SetOptions(_stateFilter, states);

        List<FilterOption> months = new() { new FilterOption(string.Empty, "All Months") };
        months.AddRange(rows.Select(r => MonthKey(r.SubmittedAt)).Where(k => k.Length > 0).Distinct()
            .OrderByDescending(k => k, StringComparer.Ordinal)
            .Select(k => new FilterOption(k, MonthText(k))));
        SetOptions(_monthFilter, months);
    }

    private static void SetOptions(ComboBox box, IReadOnlyList<FilterOption> options)
    {
        string? keep = (box.SelectedItem as FilterOption)?.Key;
        box.BeginUpdate();
        box.Items.Clear();
        box.Items.AddRange(options.Cast<object>().ToArray());
        box.EndUpdate();

        int index = keep is null ? -1 : options.ToList().FindIndex(o => o.Key == keep);
        box.SelectedIndex = index < 0 ? 0 : index;
    }

    /// <summary>Applies search, status, type, and month to the loaded lines (web filters), live as the user types or picks.</summary>
    private void ShowLines()
    {
        PageSpec? page = CurrentPage();
        if (page is null || page.Key == DraftsKey)
        {
            return;
        }

        string query = _search.Text.Trim();
        string state = (_stateFilter.SelectedItem as FilterOption)?.Key ?? string.Empty;
        string type = (_typeFilter.SelectedItem as FilterOption)?.Key ?? string.Empty;
        string month = (_monthFilter.SelectedItem as FilterOption)?.Key ?? string.Empty;

        List<RequisitionLineRow> list = _lineSet.Where(r =>
            (state.Length == 0 || r.StateLabel == state)
            && (type.Length == 0 || (r.IsBulk ? "Bulk" : "Non-Bulk") == type)
            && (month.Length == 0 || MonthKey(r.SubmittedAt) == month)
            && (query.Length == 0 || $"{r.Code} {r.Requester} {r.ItemName}".Contains(query, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        string empty = page.Key == MineKey && _lineSet.Count == 0 ? "You have no requests yet." : (_lineSet.Count == 0 ? NoData : NoMatch);
        page.Host.ShowRows(LineTable(list), empty);
        SetPageCount(page.Key, list.Count);
    }

    private static string MonthKey(DateTimeOffset? at) =>
        at is { } t ? t.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM", CultureInfo.InvariantCulture) : string.Empty;

    private static string MonthText(string key) =>
        DateTime.ParseExact(key + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    private async Task RefreshAsync(string? notice)
    {
        await LoadSelectedAsync();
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

    private DataTable LineTable(IEnumerable<RequisitionLineRow> rows)
    {
        DataTable table = NewTable("REQUEST / ITEM", "REQUESTER", "SUBMITTED", "QUANTITY", "TYPE", "STATUS", "LineId", "RequisitionId");

        foreach (RequisitionLineRow r in rows)
        {
            table.Rows.Add(
                $"{r.Code}\n{r.ItemName}",
                r.Requester,
                Stamp(r.SubmittedAt),
                $"{Num(r.Requested)} {r.UnitName}",
                r.IsBulk ? "Bulk" : "Non-Bulk",
                r.StateLabel,
                r.LineId.ToString(),
                r.RequisitionId.ToString());
        }

        return table;
    }

    private static DataTable DraftTable(IEnumerable<RequisitionDraftRow> drafts)
    {
        DataTable table = NewTable("ITEM / CODE", "QUANTITY", "NOTES", "LAST SAVED", "DraftId", "ItemId");

        foreach (RequisitionDraftRow d in drafts)
        {
            table.Rows.Add(
                $"{d.ItemName}\n{d.ItemCode}",
                $"{Num(d.Qty)} {d.UnitName}",
                string.IsNullOrWhiteSpace(d.Notes) ? "—" : d.Notes,
                Stamp(d.UpdatedAt),
                d.Id.ToString(),
                d.ItemId.ToString());
        }

        return table;
    }

    // ---------- actions ----------

    private async void NewRequest()
    {
        await RunAsync(async () =>
        {
            using RequisitionFormDialog dialog = new(_service, null);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                await RefreshAsync(dialog.ResultMessage ?? "Draft saved.");
            }
        });
    }

    private async void EditDraft()
    {
        if (SelectedDraft() is not { } draft)
        {
            return;
        }

        await RunAsync(async () =>
        {
            using RequisitionFormDialog dialog = new(_service, draft);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                await RefreshAsync(dialog.ResultMessage ?? "Draft saved.");
            }
        });
    }

    private async void SubmitDraft()
    {
        if (SelectedDraft() is not { } draft)
        {
            return;
        }

        await RunAsync(async () =>
        {
            RequisitionSubmitResult sent = await _service.SubmitAsync(draft.ItemId, draft.Qty, draft.Notes, draft.Id);
            await RefreshAsync(RequisitionFormDialog.SentMessage(sent));
        });
    }

    private async void DiscardDraft()
    {
        if (SelectedDraft() is not { } draft)
        {
            return;
        }

        using ConfirmActionForm confirm = new(
            "Discard Draft",
            "Discard this draft? It stays on record and will not be submitted.",
            "Discard",
            danger: true);

        if (confirm.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await _service.DiscardDraftAsync(draft.Id);
            await RefreshAsync("Draft discarded.");
        });
    }

    /// <summary>View Details, or a double-click: opens the compact Request Details preview for the selected line.</summary>
    private async void OpenSelected()
    {
        DataRow? row = SelectedRow();
        if (row is null
            || !Guid.TryParse(row["LineId"].ToString(), out Guid lineId)
            || !_lineRows.TryGetValue(lineId, out RequisitionLineRow? line))
        {
            return;
        }

        await RunAsync(() =>
        {
            using RequisitionDetailsDialog dialog = new(_service, line);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.OpenFullDetails)
            {
                FullDetailsRequested?.Invoke(this, new RequisitionOpenedEventArgs(line.RequisitionId, line.IsBulk));
            }

            return Task.CompletedTask;
        });
    }

    private RequisitionDraftRow? SelectedDraft()
    {
        DataRow? row = SelectedRow();

        return row is not null
            && Guid.TryParse(row["DraftId"].ToString(), out Guid id)
            && _drafts.TryGetValue(id, out RequisitionDraftRow? draft)
                ? draft
                : null;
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

    private static DataTable NewTable(params string[] columns)
    {
        DataTable table = new();
        foreach (string column in columns)
        {
            table.Columns.Add(column);
        }

        return table;
    }

    private static string Num(decimal value) => value.ToString("#,##0.####", CultureInfo.InvariantCulture);

    private static string Stamp(DateTimeOffset? at)
    {
        return at is { } t
            ? t.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture)
            : "Not recorded";
    }
}
