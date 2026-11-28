using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Purchasing screen, laid out like the web page (Purchasing.js):
///   title; a notice line; three stat cards (Total Orders, Draft, Awaiting Supplier Confirmation);
///   one rounded white card holding the tabs (with live counts), the order filters (search, state, supplier, Export),
///   the table, and a footer bar with the actions for the current tab.
/// Tabs follow the signed-in user's permissions:
///   Purchase Orders (anyone with Purchasing access), Draft Orders (Finance and Procurement),
///   Restock Forms (anyone with Purchasing access), Suppliers (anyone with Purchasing access), and
///   Change Requests (Finance). Services check the database permission again on every call.
/// </summary>
public sealed class PurchasingView : UserControl, IReloadableView
{
    private const string OrdersKey = "orders";
    private const string DraftsKey = "drafts";
    private const string FormsKey = "forms";
    private const string SuppliersKey = "suppliers";
    private const string ChangesKey = "changes";
    private const string LoadError = "Could not load purchasing. Try again.";
    private const string NoFilterMatch = "No purchase orders match these filters.";

    private sealed record PageSpec(string Key, string Name, GridHost Host);

    private readonly PurchasingService _service;
    private readonly string? _onlyKey;
    private readonly IReadOnlyDictionary<string, bool> _permissions;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly List<PageSpec> _pages = new();
    private readonly Dictionary<Guid, DraftOrderRow> _drafts = new();
    private readonly Dictionary<Guid, SupplierRow> _suppliers = new();
    private List<PurchaseOrderRow> _orders = new();
    private List<PurchaseOrderRow> _visibleOrders = new();
    private readonly TabStripBar _tabs = new() { Dock = DockStyle.Top };
    private readonly FlowLayoutPanel _toolbar = new();
    private readonly FlowLayoutPanel _filters = new();
    private readonly Label _notice = new();

    private readonly KpiCard _statTotal = new("Total Orders", "-", Icons.Requisition);
    private readonly KpiCard _statDraft = new("Draft", "-", Icons.Inventory);
    private readonly KpiCard _statAwaiting = new("Awaiting Supplier Confirmation", "-", Icons.Delivery);

    private readonly TextBox _search = new();
    private readonly ComboBox _stateFilter = new();
    private readonly ComboBox _supplierFilter = new();
    private readonly Button _export;

    private readonly Button _viewOrder;
    private readonly Button _closeShort;
    private readonly PageSpec _formsPage;
    private readonly TabStripBar _draftTabs = new() { Dock = DockStyle.Top };
    private readonly Label _formsLegend = new()
    {
        Dock = DockStyle.Top,
        Height = 24,
        Font = Theme.Body(9.5f),
        ForeColor = Theme.Muted,
        Text = "Ordered = approved and waiting for delivery. Completed = every item received and accepted.",
        Visible = false,
    };
    private readonly Button _editDraft;
    private readonly Button _approveDraft;
    private readonly Button _discardDraft;
    private readonly Button _newSupplier;
    private readonly Button _editSupplier;
    private readonly Button _supplierPrices;
    private readonly Button _approveChange;
    private readonly Button _rejectChange;
    private readonly Button _scores;

    /// <summary>Raised with a page key (drafts, suppliers, changes) when a header button is clicked. The host opens that page.</summary>
    public event EventHandler<string>? SectionRequested;

    /// <summary>
    /// The main Purchasing page when onlyKey is null. Pass drafts, suppliers, or changes to show that page on its own (web: each has its own page).
    /// </summary>
    public PurchasingView(PurchasingService service, IReadOnlyDictionary<string, bool> permissions, string? onlyKey = null)
    {
        _service = service;
        _onlyKey = onlyKey;
        _permissions = permissions;

        Dock = DockStyle.Fill;
        BackColor = Theme.Cream;
        AutoScaleMode = AutoScaleMode.None;

        _export = ToolButton("Export", primary: false, (_, _) => ExportOrders());
        _export.Visible = true;
        _export.Enabled = true;

        _viewOrder = ToolButton("View Order", primary: true, (_, _) => OpenOrder());
        _closeShort = ToolButton("Close Short", primary: true, (_, _) => CloseShort());
        _editDraft = ToolButton("Edit Draft", primary: true, (_, _) => EditDraft());
        _approveDraft = ToolButton("Approve and Issue", primary: true, (_, _) => ApproveDraft());
        _discardDraft = ToolButton("Discard Draft", primary: true, (_, _) => DiscardDraft());
        _newSupplier = ToolButton("+ New Supplier", primary: true, (_, _) => NewSupplier());
        _editSupplier = ToolButton("Edit Supplier", primary: true, (_, _) => EditSupplier());
        _supplierPrices = ToolButton("Supplier Prices", primary: true, (_, _) => OpenPrices());
        _approveChange = ToolButton("Approve Change", primary: true, (_, _) => DecideChange(approve: true));
        _rejectChange = ToolButton("Reject Change", primary: true, (_, _) => DecideChange(approve: false));
        _scores = ToolButton("Supplier Scores", primary: true, (_, _) => ShowScores());

        bool review = Has(PermissionCodes.ReviewInvoice);

        if (_onlyKey is null)
        {
            AddPage(OrdersKey, "Purchase Orders");
        }
        else
        {
            AddPage(_onlyKey, PageTitle(_onlyKey));
        }

        _formsPage = AddPage(FormsKey, "Restock Forms", topLevel: false);

        BuildLayout();

        _tabs.SetTabs(_pages.Select(p => p.Name).ToArray());
        _tabs.SelectionChanged += async (_, _) =>
        {
            ShowSelectedPage();
            await LoadSelectedAsync();
        };

        _draftTabs.SetTabs(new[] { "Draft Purchase Orders", "Restock Forms" });
        _draftTabs.SelectionChanged += async (_, _) =>
        {
            ShowSelectedPage();
            await LoadSelectedAsync();
        };

        ShowSelectedPage();

    }

    private bool Has(string code) => _permissions.TryGetValue(code, out bool granted) && granted;

    /// <summary>Refreshes the visible tab's data. Used when the cached screen is shown again.</summary>
    public async Task ReloadAsync()
    {
        await LoadTabCountsAsync();
        await LoadSelectedAsync();
    }

    /// <summary>Loads every tab's list so each count is current at load and reload, not only after a tab click.</summary>
    private async Task LoadTabCountsAsync()
    {
        try
        {
            IReadOnlyList<PurchaseOrderRow> orders = await _service.GetOrdersAsync(_cancellation.Token);
            if (!IsDisposed)
            {
                _orders = orders.ToList();
                RefreshOrderStats();
                RefreshOrderFilterChoices();
                SetPageCount(OrdersKey, _orders.Count);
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

        await SetCountAsync<DraftOrderRow>(DraftsKey, async () => await _service.GetDraftsAsync(_cancellation.Token));
        await SetCountAsync<RestockFormRow>(FormsKey, async () => await _service.GetRestockFormsAsync(_cancellation.Token));
        await SetCountAsync<SupplierRow>(SuppliersKey, async () => await _service.GetSuppliersAsync(_cancellation.Token));

        if (Has(PermissionCodes.ReviewInvoice))
        {
            await SetCountAsync<PendingChangeRow>(ChangesKey, async () => await _service.GetPendingChangesAsync(_cancellation.Token));
        }
    }

    /// <summary>Loads one tab's list only to set its count. A failure leaves the plain tab name; the tab shows its own error when selected.</summary>
    private async Task SetCountAsync<T>(string key, Func<Task<IReadOnlyList<T>>> load)
    {
        try
        {
            IReadOnlyList<T> rows = await load();
            if (!IsDisposed)
            {
                SetPageCount(key, rows.Count);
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
            Text = _onlyKey is null ? "Purchasing" : PageTitle(_onlyKey),
            Font = Theme.Body(26f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.Cream,
        };

        Panel header = new() { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Cream };
        header.Controls.Add(title);
        header.Controls.Add(BuildHeaderActions());

        _notice.AutoSize = true;
        _notice.Font = Theme.Body(9.5f);
        _notice.ForeColor = Theme.Muted;
        _notice.Margin = new Padding(0, 0, 0, 8);

        // Stat row: three equal cards with 16px gaps (web grid gap-4)
        TableLayoutPanel statRow = new()
        {
            Dock = DockStyle.Top,
            Height = 76,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Theme.Cream,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        for (int i = 0; i < 3; i++)
        {
            statRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / 3));
        }

        statRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        KpiCard[] stats = { _statTotal, _statDraft, _statAwaiting };
        for (int i = 0; i < stats.Length; i++)
        {
            stats[i].Dock = DockStyle.Fill;
            stats[i].Margin = i < stats.Length - 1 ? new Padding(0, 0, 16, 0) : new Padding(0);
            statRow.Controls.Add(stats[i], i, 0);
        }

        // Filters (Purchase Orders tab): search, state, supplier, export
        _search.Width = 320;
        _search.Height = 30;
        _search.Font = Theme.Body(10f);
        _search.Margin = new Padding(0, 0, 10, 0);
        _search.PlaceholderText = "Search PO or supplier...";
        _search.TextChanged += (_, _) => ApplyOrderFilters();

        _stateFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        _stateFilter.Width = 180;
        _stateFilter.Font = Theme.Body(10f);
        _stateFilter.Margin = new Padding(0, 0, 10, 0);
        _stateFilter.Items.Add("All States");
        _stateFilter.SelectedIndex = 0;
        _stateFilter.SelectedIndexChanged += (_, _) => ApplyOrderFilters();

        _supplierFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        _supplierFilter.Width = 200;
        _supplierFilter.Font = Theme.Body(10f);
        _supplierFilter.Margin = new Padding(0, 0, 10, 0);
        _supplierFilter.Items.Add("All Suppliers");
        _supplierFilter.SelectedIndex = 0;
        _supplierFilter.SelectedIndexChanged += (_, _) => ApplyOrderFilters();

        _filters.Dock = DockStyle.Top;
        _filters.Height = 56;
        _filters.Padding = new Padding(0, 16, 0, 10);
        _filters.BackColor = Theme.White;
        _filters.WrapContents = false;
        _filters.Controls.Add(_search);
        _filters.Controls.Add(_stateFilter);
        _filters.Controls.Add(_supplierFilter);
        _filters.Controls.Add(_export);

        // Card: tabs at the top, filters, the table; footer actions at the bottom
        Card card = new() { Dock = DockStyle.Fill, Radius = 12, Padding = Padding.Empty };
        Panel inner = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(20, 0, 20, 0) };

        Panel hostPanel = new() { Dock = DockStyle.Fill, BackColor = Theme.White };
        foreach (PageSpec page in _pages)
        {
            page.Host.Dock = DockStyle.Fill;
            hostPanel.Controls.Add(page.Host);
        }

        _formsPage.Host.Dock = DockStyle.Fill;
        hostPanel.Controls.Add(_formsPage.Host);
        hostPanel.Controls.Add(_formsLegend);

        _toolbar.Dock = DockStyle.Fill;
        _toolbar.FlowDirection = FlowDirection.LeftToRight;
        _toolbar.WrapContents = false;
        _toolbar.BackColor = Theme.White;
        foreach (Button b in new[] { _viewOrder, _closeShort, _editDraft, _approveDraft, _discardDraft, _newSupplier, _editSupplier, _supplierPrices, _approveChange, _rejectChange, _scores })
        {
            _toolbar.Controls.Add(b);
        }

        Panel footer = new() { Dock = DockStyle.Bottom, Height = 64, BackColor = Theme.White, Padding = new Padding(0, 12, 0, 12) };
        footer.Controls.Add(_toolbar);

        // Docking order: host fills the rest; filters and tabs dock at the top; footer at the bottom.
        inner.Controls.Add(hostPanel);
        inner.Controls.Add(_filters);
        inner.Controls.Add(_draftTabs);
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

    /// <summary>Header buttons in the web's order (Purchasing.js): Suppliers, Change Requests, Draft Orders. Main page only.</summary>
    private FlowLayoutPanel BuildHeaderActions()
    {
        FlowLayoutPanel actions = new()
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Cream,
            Padding = new Padding(0, 9, 0, 9),
            Visible = _onlyKey is null,
        };

        actions.Controls.Add(HeaderButton("Suppliers", primary: false, Icons.Box, (_, _) => SectionRequested?.Invoke(this, SuppliersKey)));
        if (Has(PermissionCodes.ReviewInvoice))
        {
            actions.Controls.Add(HeaderButton("Change Requests", primary: false, Icons.Clock, (_, _) => SectionRequested?.Invoke(this, ChangesKey)));
        }

        actions.Controls.Add(HeaderButton("Draft Orders", primary: true, Icons.Clipboard, (_, _) => SectionRequested?.Invoke(this, DraftsKey)));
        return actions;
    }

    private static Button HeaderButton(string text, bool primary, Action<Graphics, Rectangle, Color> icon, EventHandler onClick)
    {
        IconButton button = new()
        {
            Text = text,
            Height = 38,
            AutoSize = true,
            Padding = new Padding(16, 0, 16, 0),
            Margin = new Padding(0, 0, 10, 0),
        };

        if (primary)
        {
            Theme.StylePrimary(button);
        }
        else
        {
            Theme.StyleSecondary(button);
        }

        Theme.Round(button, 8);
        button.SetIcon(icon);
        button.Click += onClick;
        return button;
    }

    /// <summary>Title of a Purchasing page, as shown on its own screen.</summary>
    public static string PageTitle(string key) => key switch
    {
        DraftsKey => "Draft Orders",
        SuppliersKey => "Suppliers",
        ChangesKey => "Change Requests",
        _ => "Purchasing",
    };

    private PageSpec AddPage(string key, string name, bool topLevel = true)
    {
        GridHost host = new() { Dock = DockStyle.Fill };

        switch (key)
        {
            case OrdersKey:
                host.Grid.MarkTwoLineColumn("PO / SUPPLIER");
                host.Grid.MarkStatusColumn("STATUS");
                host.Grid.HideColumn("PoId");
                break;

            case DraftsKey:
                host.Grid.MarkTwoLineColumn("DRAFT / SUPPLIER");
                host.Grid.HideColumn("DraftId");
                break;

            case FormsKey:
                host.Grid.MarkStatusColumn("STATUS");
                host.Grid.HideColumn("FormId");
                break;

            case SuppliersKey:
                host.Grid.MarkTwoLineColumn("SUPPLIER");
                host.Grid.MarkStatusColumn("STATUS");
                host.Grid.HideColumn("SupplierId");
                break;

            case ChangesKey:
                host.Grid.MarkTwoLineColumn("ORDER / TYPE");
                host.Grid.HideColumn("ChangeId");
                host.Grid.HideColumn("PoId");
                break;
        }

        host.Grid.SelectionChanged += (_, _) => UpdateToolbar();
        host.Grid.RowActivated += (_, _) => OnRowActivated();

        PageSpec spec = new(key, name, host);
        if (topLevel)
        {
            _pages.Add(spec);
        }

        return spec;
    }

    private static Button ToolButton(string text, bool primary, EventHandler onClick)
    {
        Button button = new()
        {
            Text = text,
            Height = 38,
            AutoSize = true,
            Padding = new Padding(16, 0, 16, 0),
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

        Theme.Round(button, 8);
        button.Click += onClick;
        return button;
    }

    private void ShowSelectedPage()
    {
        PageSpec? active = CurrentPage();

        for (int i = 0; i < _pages.Count; i++)
        {
            _pages[i].Host.Visible = ReferenceEquals(_pages[i], active);
        }

        _formsPage.Host.Visible = ReferenceEquals(_formsPage, active);
        _formsLegend.Visible = ReferenceEquals(_formsPage, active);
        _draftTabs.Visible = _pages.Count > 0 && _pages[_tabs.SelectedIndex].Key == DraftsKey;
        _tabs.Visible = _onlyKey is null;

        // Filters and Export belong to the Purchase Orders tab only
        _filters.Visible = active?.Key == OrdersKey;

        UpdateToolbar();
    }

    /// <summary>Opens the tab with the given key (orders, drafts, forms, suppliers, changes). Used by notifications.</summary>
    public void OpenTab(string key)
    {
        if (key == FormsKey)
        {
            int draftIndex = _pages.FindIndex(p => p.Key == DraftsKey);
            if (draftIndex >= 0)
            {
                _tabs.SelectIndex(draftIndex);
                _draftTabs.SelectIndex(1);
            }

            return;
        }

        int index = _pages.FindIndex(p => p.Key == key);
        if (index >= 0)
        {
            _tabs.SelectIndex(index);
        }
    }

    private PageSpec? CurrentPage()
    {
        if (_pages.Count == 0)
        {
            return null;
        }

        PageSpec top = _pages[_tabs.SelectedIndex];
        return top.Key == DraftsKey && _draftTabs.SelectedIndex == 1 ? _formsPage : top;
    }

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
        bool review = Has(PermissionCodes.ReviewInvoice);
        bool manage = Has(PermissionCodes.ManageSuppliers);
        string? formStatus = key == FormsKey && row is not null ? row["STATUS"].ToString() : null;

        _viewOrder.Visible = key == OrdersKey;
        _viewOrder.Enabled = hasRow;

        _closeShort.Visible = key == FormsKey && review;
        _closeShort.Enabled = hasRow && string.Equals(formStatus, "Ordered", StringComparison.OrdinalIgnoreCase);

        _editDraft.Visible = key == DraftsKey && review;
        _approveDraft.Visible = key == DraftsKey && review;
        _discardDraft.Visible = key == DraftsKey && review;
        _editDraft.Enabled = hasRow;
        _approveDraft.Enabled = hasRow;
        _discardDraft.Enabled = hasRow;
        _scores.Visible = key == DraftsKey;
        _scores.Enabled = hasRow;

        _newSupplier.Visible = key == SuppliersKey && manage;
        _editSupplier.Visible = key == SuppliersKey && manage;
        _editSupplier.Enabled = hasRow;
        _supplierPrices.Visible = key == SuppliersKey;
        _supplierPrices.Enabled = hasRow;

        _approveChange.Visible = key == ChangesKey && review;
        _rejectChange.Visible = key == ChangesKey && review;
        _approveChange.Enabled = hasRow;
        _rejectChange.Enabled = hasRow;
    }

    /// <summary>Adds the count to a tab label, e.g. "Draft Orders (2)". Zero shows the plain name.</summary>
    private void SetPageCount(string key, int count)
    {
        if (key == FormsKey)
        {
            _draftTabs.SetTabText(1, count > 0 ? $"Restock Forms ({count})" : "Restock Forms");
            return;
        }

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
                case OrdersKey:
                {
                    IReadOnlyList<PurchaseOrderRow> orders = await _service.GetOrdersAsync(_cancellation.Token);
                    if (IsDisposed)
                    {
                        return;
                    }

                    _orders = orders.ToList();
                    RefreshOrderStats();
                    RefreshOrderFilterChoices();
                    ApplyOrderFilters();
                    break;
                }

                case DraftsKey:
                {
                    IReadOnlyList<DraftOrderRow> drafts = await _service.GetDraftsAsync(_cancellation.Token);
                    if (IsDisposed)
                    {
                        return;
                    }

                    _drafts.Clear();
                    foreach (DraftOrderRow d in drafts)
                    {
                        _drafts[d.Id] = d;
                    }

                    page.Host.ShowRows(DraftTable(drafts), "No draft orders waiting.");
                    SetPageCount(DraftsKey, drafts.Count);
                    break;
                }

                case FormsKey:
                {
                    IReadOnlyList<RestockFormRow> forms = await _service.GetRestockFormsAsync(_cancellation.Token);
                    if (IsDisposed)
                    {
                        return;
                    }

                    page.Host.ShowRows(FormTable(forms), "No Restock Forms yet.");
                    SetPageCount(FormsKey, forms.Count);
                    break;
                }

                case SuppliersKey:
                {
                    IReadOnlyList<SupplierRow> suppliers = await _service.GetSuppliersAsync(_cancellation.Token);
                    if (IsDisposed)
                    {
                        return;
                    }

                    _suppliers.Clear();
                    foreach (SupplierRow s in suppliers)
                    {
                        _suppliers[s.Id] = s;
                    }

                    page.Host.ShowRows(SupplierTable(suppliers), "No suppliers yet.");
                    SetPageCount(SuppliersKey, suppliers.Count);
                    break;
                }

                case ChangesKey:
                {
                    IReadOnlyList<PendingChangeRow> changes = await _service.GetPendingChangesAsync(_cancellation.Token);
                    if (IsDisposed)
                    {
                        return;
                    }

                    page.Host.ShowRows(ChangeTable(changes), "No change requests are waiting.");
                    SetPageCount(ChangesKey, changes.Count);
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

    // ---------- order list: stats, filters, export ----------

    private void RefreshOrderStats()
    {
        _statTotal.SetValue(_orders.Count.ToString(CultureInfo.InvariantCulture));
        _statDraft.SetValue(_orders.Count(o => o.Status == "draft").ToString(CultureInfo.InvariantCulture));
        _statAwaiting.SetValue(_orders.Count(o => o.Status == "issued").ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Fills the state and supplier lists from the loaded orders, keeping the current choice when it still exists.</summary>
    private void RefreshOrderFilterChoices()
    {
        string? keepState = _stateFilter.SelectedIndex > 0 ? _stateFilter.SelectedItem as string : null;
        string? keepSupplier = _supplierFilter.SelectedIndex > 0 ? _supplierFilter.SelectedItem as string : null;

        List<string> states = _orders.Select(o => Humanize(o.Status)).Distinct().OrderBy(s => s).ToList();
        List<string> suppliers = _orders.Select(o => o.Supplier).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().OrderBy(s => s).ToList();

        _stateFilter.BeginUpdate();
        _stateFilter.Items.Clear();
        _stateFilter.Items.Add("All States");
        _stateFilter.Items.AddRange(states.Cast<object>().ToArray());
        _stateFilter.EndUpdate();
        _stateFilter.SelectedIndex = Math.Max(0, keepState is null ? 0 : _stateFilter.Items.IndexOf(keepState));

        _supplierFilter.BeginUpdate();
        _supplierFilter.Items.Clear();
        _supplierFilter.Items.Add("All Suppliers");
        _supplierFilter.Items.AddRange(suppliers.Cast<object>().ToArray());
        _supplierFilter.EndUpdate();
        _supplierFilter.SelectedIndex = Math.Max(0, keepSupplier is null ? 0 : _supplierFilter.Items.IndexOf(keepSupplier));
    }

    /// <summary>Applies search, state, and supplier to the loaded orders. Export uses the same rows.</summary>
    private void ApplyOrderFilters()
    {
        PageSpec? page = _pages.FirstOrDefault(p => p.Key == OrdersKey);
        if (page is null)
        {
            return;
        }

        string query = _search.Text.Trim();
        string? state = _stateFilter.SelectedIndex > 0 ? _stateFilter.SelectedItem as string : null;
        string? supplier = _supplierFilter.SelectedIndex > 0 ? _supplierFilter.SelectedItem as string : null;

        _visibleOrders = _orders.Where(o =>
            (state is null || string.Equals(Humanize(o.Status), state, StringComparison.OrdinalIgnoreCase))
            && (supplier is null || string.Equals(o.Supplier, supplier, StringComparison.OrdinalIgnoreCase))
            && (query.Length == 0
                || o.Code.Contains(query, StringComparison.OrdinalIgnoreCase)
                || o.Supplier.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        string empty = _orders.Count > 0 && _visibleOrders.Count == 0 ? NoFilterMatch : "No purchase orders yet.";
        page.Host.ShowRows(OrderTable(_visibleOrders), empty);
        SetPageCount(OrdersKey, _orders.Count);
        UpdateToolbar();
    }

    /// <summary>Saves the orders currently shown (after filters) as a CSV file. Reads only; nothing changes in the database.</summary>
    private void ExportOrders()
    {
        if (_visibleOrders.Count == 0)
        {
            SetNotice("There are no orders to export.", isError: true);
            return;
        }

        using SaveFileDialog dialog = new()
        {
            Title = "Export Purchase Orders",
            Filter = "CSV file (*.csv)|*.csv",
            FileName = "Purchase-Orders-" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv",
        };

        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        try
        {
            StringBuilder sb = new();
            sb.AppendLine(Csv("PO", "Supplier", "Status", "Issued", "Expected", "Items", "Total PHP", "Restock Form"));
            foreach (PurchaseOrderRow o in _visibleOrders)
            {
                sb.AppendLine(Csv(
                    o.Code,
                    o.Supplier,
                    Humanize(o.Status),
                    Stamp(o.IssuedAt),
                    o.ExpectedAt is { } e ? e.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : "Not set",
                    o.LineCount.ToString(CultureInfo.InvariantCulture),
                    o.Total.ToString("#,##0.00", CultureInfo.InvariantCulture),
                    string.IsNullOrWhiteSpace(o.RestockForms) ? string.Empty : o.RestockForms));
            }

            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            SetNotice($"Exported {_visibleOrders.Count} order(s).", isError: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetNotice("Could not save the export. Check the folder and try again.", isError: true);
        }
    }

    private static string Csv(params string[] cells)
    {
        return string.Join(",", cells.Select(c => "\"" + c.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""));
    }

    // ---------- tables ----------

    private static DataTable OrderTable(IEnumerable<PurchaseOrderRow> orders)
    {
        DataTable table = NewTable("PO / SUPPLIER", "STATUS", "ISSUED", "EXPECTED", "ITEMS", "TOTAL", "RESTOCK FORM", "PoId");
        foreach (PurchaseOrderRow o in orders)
        {
            table.Rows.Add(
                $"{o.Code}\n{o.Supplier}",
                Humanize(o.Status) + (o.IsUrgent ? " · Urgent" : string.Empty),
                Stamp(o.IssuedAt),
                o.ExpectedAt is { } e ? e.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : "—",
                o.LineCount.ToString(CultureInfo.InvariantCulture),
                ViewText.Money(o.Total),
                string.IsNullOrWhiteSpace(o.RestockForms) ? "—" : o.RestockForms,
                o.Id.ToString());
        }

        return table;
    }

    private static DataTable DraftTable(IEnumerable<DraftOrderRow> drafts)
    {
        DataTable table = NewTable("DRAFT / SUPPLIER", "EXPECTED", "ITEMS", "URGENT", "RESTOCK FORM", "DraftId");
        foreach (DraftOrderRow d in drafts)
        {
            table.Rows.Add(
                $"{d.Code}\n{d.Supplier}",
                d.ExpectedAt is { } e ? e.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : "Not set",
                d.Lines.Count.ToString(CultureInfo.InvariantCulture),
                d.IsUrgent ? "Yes" : "No",
                string.IsNullOrWhiteSpace(d.RestockForms) ? "—" : d.RestockForms,
                d.Id.ToString());
        }

        return table;
    }

    private static DataTable FormTable(IEnumerable<RestockFormRow> forms)
    {
        DataTable table = NewTable("RESTOCK FORM", "STATUS", "SUBMITTED", "LINES", "FormId");
        foreach (RestockFormRow f in forms)
        {
            table.Rows.Add(f.Code, Humanize(f.Status), Stamp(f.SubmittedAt), f.LineCount.ToString(CultureInfo.InvariantCulture), f.Id.ToString());
        }

        return table;
    }

    private static DataTable SupplierTable(IEnumerable<SupplierRow> suppliers)
    {
        DataTable table = NewTable("SUPPLIER", "CONTACT", "EMAIL", "STATUS", "SupplierId");
        foreach (SupplierRow s in suppliers)
        {
            table.Rows.Add(
                $"{s.Name}\n{s.Code}",
                string.Join(" · ", new[] { s.ContactPerson, s.PhoneNumber }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } contact ? contact : "—",
                string.IsNullOrWhiteSpace(s.Email) ? "No email" : s.Email,
                s.Active ? "Active" : "Inactive",
                s.Id.ToString());
        }

        return table;
    }

    private static DataTable ChangeTable(IEnumerable<PendingChangeRow> changes)
    {
        DataTable table = NewTable("ORDER / TYPE", "REASON", "REQUESTED", "ChangeId", "PoId");
        foreach (PendingChangeRow c in changes)
        {
            table.Rows.Add($"{c.PoCode}\n{Humanize(c.Type)}", c.Reason, Stamp(c.RequestedAt), c.Id.ToString(), c.PurchaseOrderId.ToString());
        }

        return table;
    }

    // ---------- actions ----------

    private void OnRowActivated()
    {
        if (CurrentPage()?.Key == OrdersKey)
        {
            OpenOrder();
        }
    }

    private async void OpenOrder()
    {
        if (SelectedRow() is not { } row || !Guid.TryParse(row["PoId"].ToString(), out Guid poId))
        {
            return;
        }

        await RunAsync(async () =>
        {
            using PurchaseOrderDetailDialog dialog = new(_service, poId, Has(PermissionCodes.IssuePo));
            dialog.ShowDialog(FindForm());
            if (dialog.Changed)
            {
                await RefreshAsync("Purchase order updated.");
            }
        });
    }

    private async void CloseShort()
    {
        if (SelectedRow() is not { } row || !Guid.TryParse(row["FormId"].ToString(), out Guid formId))
        {
            return;
        }

        string? note = PurchasingUi.Prompt(FindForm(), "Close Short", "Why is this Restock Form closed short?", multiline: true);
        if (note is null)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await _service.CloseFormShortAsync(formId, note);
            await RefreshAsync("Restock Form closed short.");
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
            using DraftEditorDialog dialog = new(_service, draft);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                await RefreshAsync("Draft saved.");
            }
        });
    }

    private async void ApproveDraft()
    {
        if (SelectedDraft() is not { } draft)
        {
            return;
        }

        await RunAsync(async () =>
        {
            using ApproveDraftDialog dialog = new(_service, draft);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                await RefreshAsync(dialog.ResultMessage);
            }
        });
    }

    private async void DiscardDraft()
    {
        if (SelectedDraft() is not { } draft)
        {
            return;
        }

        string? reason = PurchasingUi.Prompt(FindForm(), "Discard Draft", "Why is this draft being discarded?", multiline: true);
        if (reason is null)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await _service.DiscardDraftAsync(draft.Id, reason);
            await RefreshAsync("Draft discarded. Its Restock Form items are cancelled.");
        });
    }

    private void ShowScores()
    {
        if (SelectedDraft() is not { } draft)
        {
            return;
        }

        using DraftScoresDialog dialog = new(_service, draft);
        dialog.ShowDialog(FindForm());
    }

    private async void NewSupplier()
    {
        await RunAsync(async () =>
        {
            using SupplierEditorDialog dialog = new(_service, null);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                await RefreshAsync("Supplier added.");
            }
        });
    }

    private async void EditSupplier()
    {
        if (SelectedSupplier() is not { } supplier)
        {
            return;
        }

        await RunAsync(async () =>
        {
            using SupplierEditorDialog dialog = new(_service, supplier);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                await RefreshAsync("Supplier saved.");
            }
        });
    }

    private async void OpenPrices()
    {
        if (SelectedSupplier() is not { } supplier)
        {
            return;
        }

        await RunAsync(async () =>
        {
            using SupplierPricesDialog dialog = new(_service, supplier.Id, supplier.Name);
            dialog.ShowDialog(FindForm());
            if (dialog.Changed)
            {
                await RefreshAsync("Supplier prices updated.");
            }
        });
    }

    private async void DecideChange(bool approve)
    {
        if (SelectedRow() is not { } row || !Guid.TryParse(row["ChangeId"].ToString(), out Guid changeId))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await _service.DecideChangeAsync(changeId, approve, note: null);
            await RefreshAsync(approve ? "Change approved." : "Change rejected.");
        });
    }

    private DraftOrderRow? SelectedDraft()
    {
        DataRow? row = SelectedRow();
        return row is not null
            && Guid.TryParse(row["DraftId"].ToString(), out Guid id)
            && _drafts.TryGetValue(id, out DraftOrderRow? draft)
                ? draft
                : null;
    }

    private SupplierRow? SelectedSupplier()
    {
        DataRow? row = SelectedRow();
        return row is not null
            && Guid.TryParse(row["SupplierId"].ToString(), out Guid id)
            && _suppliers.TryGetValue(id, out SupplierRow? supplier)
                ? supplier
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
        var table = new DataTable();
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

    private static string Stamp(DateTimeOffset? at)
    {
        return at is { } t
            ? t.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture)
            : "Not recorded";
    }
}
