using System.Data;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Inventory screen, laid out like the web page (Inventory.js):
///   header with the title and actions on the right (Approvals, Stock Count, Add Item); a notice line;
///   four KPI cards with icons; one rounded white card holding the tabs, the filters, the table, and a footer bar
///   with the item actions (Edit Item, Request Adjustment, Request Disposal, Stock History).
/// Filters (search, category, stock state) apply to the loaded rows of the current tab.
/// Double-click an item to see its batches. Services check permissions again on every call; the UI check is for visibility.
/// </summary>
public sealed class InventoryView : UserControl, IReloadableView
{
    private const string ItemListTab = "Item List";
    private const string InactiveTab = "Inactive Items";
    private const string ReportsTab = "Reports";
    private const string LoadError = "Could not load inventory. Try again.";
    private const string NoFilterMatch = "No items match these filters.";

    private readonly InventoryService _service;
    private readonly IReadOnlyDictionary<string, bool> _permissions;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Dictionary<Guid, StockItemRow> _itemsById = new();
    private IReadOnlyDictionary<Guid, string> _suppliers = new Dictionary<Guid, string>();
    private readonly Dictionary<string, IReadOnlyList<StockItemRow>> _pageRows = new(StringComparer.Ordinal);

    private readonly KpiCard _totalProducts = new("Total Products", "-", Icons.Package);
    private readonly KpiCard _availableStocks = new("Available Stocks", "-", Icons.Stack);
    private readonly KpiCard _lowStock = new("Low Stock", "-", Icons.Alert);
    private readonly KpiCard _outOfStock = new("Out of Stock", "-", Icons.Ban);

    private readonly TabStripBar _tabs = new() { Dock = DockStyle.Top };
    private readonly List<(string Name, GridHost Host)> _pages = new();

    private readonly TextBox _search = new();
    private readonly ComboBox _category = new();
    private readonly ComboBox _stockState = new();
    private readonly FlowLayoutPanel _filters = new();

    private readonly FlowLayoutPanel _toolbar = new();
    private readonly Button _newItem;
    private readonly Button _viewItem;
    private readonly Button _requestAdjustment;
    private readonly Button _requestDisposal;
    private readonly Button _stocktaking;
    private readonly Button _approvals;
    private readonly Button _history;
    private readonly Button _restockForm;
    private readonly InventoryReportsPanel _reportsView;
    private readonly Label _notice = new();

    /// <summary>Raised with a module name ("Purchasing") when the Restock Form button is clicked.</summary>
    public event EventHandler<string>? NavigateRequested;

    /// <summary>Raised when the Adjustment Approvals button is clicked; the host opens the approvals page.</summary>
    public event EventHandler? ApprovalsRequested;

    /// <summary>Raised when the Stock Count button is clicked; the host opens the stock count page.</summary>
    public event EventHandler? StocktakingRequested;

    /// <summary>Raised when the Restock Form button is clicked; the host opens the Restock Form page.</summary>
    public event EventHandler? RestockFormRequested;

    public InventoryView(InventoryService service, IReadOnlyDictionary<string, bool> permissions, string preparedBy)
    {
        _service = service;
        _permissions = permissions;

        Dock = DockStyle.Fill;
        BackColor = Theme.Cream;
        AutoScaleMode = AutoScaleMode.None;

        AddPage(ItemListTab);
        AddPage(InactiveTab);

        if (Has(PermissionCodes.ViewReports))
        {
            AddPage(ReportsTab);
        }

        // Header actions (web: Adjustment Approvals, Stock Count, Add Item)
        _approvals = ActionButton("Adjustment Approvals", primary: false, Approvals_Click, visible: Has(PermissionCodes.AdjustStock), Icons.Check);
        _stocktaking = ActionButton("Stock Count", primary: false, Stocktaking_Click, visible: true, Icons.Clipboard);
        _newItem = ActionButton("Add Item", primary: true, NewItem_Click, visible: Has(PermissionCodes.ManageSettings), Icons.Plus);

        // Footer actions (web: View Item Details, Request Adjustment, Request Disposal, Stock History)
        _viewItem = ActionButton("View Item Details", primary: true, ViewItem_Click, visible: true);
        _requestAdjustment = ActionButton("Request Adjustment", primary: true, RequestAdjustment_Click, visible: Has(PermissionCodes.RequestAdjustment));
        _requestDisposal = ActionButton("Request Disposal", primary: true, RequestDisposal_Click, visible: Has(PermissionCodes.RequestAdjustment));
        _history = ActionButton("Stock History", primary: true, History_Click, visible: true);
        _restockForm = ActionButton("Restock Form", primary: false, RestockForm_Click, visible: Has(PermissionCodes.SubmitRepf), Icons.Box);

        _reportsView = new InventoryReportsPanel(service, preparedBy) { Visible = false };
        BuildLayout();

        _tabs.SetTabs(_pages.Select(page => page.Name).ToArray());
        _tabs.SelectionChanged += async (_, _) =>
        {
            ShowSelectedPage();
            await LoadSelectedPageAsync();
        };

        ShowSelectedPage();
        UpdateToolbar();


    }

    private bool Has(string code) => _permissions.TryGetValue(code, out bool granted) && granted;

    /// <summary>Refreshes the KPIs and the current tab. Used when the cached screen is shown again.</summary>
    public async Task ReloadAsync()
    {
        await RefreshKpisAsync();
        await LoadItemTabsAsync();
        if (_pages[_tabs.SelectedIndex].Name == ReportsTab)
        {
            await LoadSelectedPageAsync();
        }
    }

    /// <summary>Opens the Restock Form page (web #repf), as the web header link does.</summary>
    private void RestockForm_Click(object? sender, EventArgs e)
    {
        RestockFormRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The supplier names for one item, or the grey note the web uses when there are none.</summary>
    private string SupplierText(Guid itemId) => _suppliers.TryGetValue(itemId, out string? names) ? names : "No supplier yet";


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
        // Header: title on the left, actions on the right
        Label title = new()
        {
            Dock = DockStyle.Fill,
            Text = "Inventory",
            Font = Theme.Body(Theme.Text3xl, FontStyle.Bold),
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
            Padding = new Padding(0, 9, 0, 9),
        };
        headerActions.Controls.Add(_approvals);
        headerActions.Controls.Add(_stocktaking);
        headerActions.Controls.Add(_restockForm);
        headerActions.Controls.Add(_newItem);

        Panel header = new() { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Cream };
        header.Controls.Add(title);
        header.Controls.Add(headerActions);

        _notice.Name = "InventoryNotice";
        _notice.AutoSize = true;
        _notice.Font = Theme.Body(9.5f);
        _notice.ForeColor = Theme.Muted;
        _notice.Margin = new Padding(0, 0, 0, 8);

        // KPI row: four equal cards with 16px gaps (web grid gap-4)
        TableLayoutPanel kpiRow = new()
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
            kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        }

        kpiRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        KpiCard[] cards = { _totalProducts, _availableStocks, _lowStock, _outOfStock };
        for (int i = 0; i < cards.Length; i++)
        {
            cards[i].Dock = DockStyle.Fill;
            cards[i].Margin = i < cards.Length - 1 ? new Padding(0, 0, 16, 0) : new Padding(0);
            kpiRow.Controls.Add(cards[i], i, 0);
        }

        // Card: tabs at the top, filters, then the table; footer actions at the bottom
        Card card = new() { Dock = DockStyle.Fill, Radius = 12, Padding = Padding.Empty };
        Panel inner = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(20, 0, 20, 0) };

        Panel hostPanel = new() { Dock = DockStyle.Fill, BackColor = Theme.White };
        hostPanel.Controls.Add(_reportsView);
        foreach (var page in _pages)
        {
            page.Host.Dock = DockStyle.Fill;
            hostPanel.Controls.Add(page.Host);
        }

        _search.Width = 320;
        _search.Name = "InventorySearchBox";
        _search.Height = 30;
        _search.Font = Theme.Body(10f);
        _search.Margin = new Padding(0, 0, 10, 0);
        _search.PlaceholderText = "Search item code, name, or category...";
        _search.TextChanged += (_, _) => ApplyFilters();

        _category.DropDownStyle = ComboBoxStyle.DropDownList;
        _category.Width = 180;
        _category.Font = Theme.Body(10f);
        _category.Margin = new Padding(0, 0, 10, 0);
        _category.Items.Add("All Categories");
        _category.SelectedIndex = 0;
        _category.SelectedIndexChanged += (_, _) => ApplyFilters();

        _stockState.DropDownStyle = ComboBoxStyle.DropDownList;
        _stockState.Width = 180;
        _stockState.Font = Theme.Body(10f);
        _stockState.Items.AddRange(new object[] { "All Stock States", "Available", "Low Stock", "Out of Stock" });
        _stockState.SelectedIndex = 0;
        _stockState.SelectedIndexChanged += (_, _) => ApplyFilters();

        _filters.Dock = DockStyle.Top;
        _filters.Height = 56;
        _filters.Padding = new Padding(0, 16, 0, 10);
        _filters.BackColor = Theme.White;
        _filters.WrapContents = false;
        _filters.Controls.Add(_search);
        _filters.Controls.Add(_category);
        _filters.Controls.Add(_stockState);

        _toolbar.Dock = DockStyle.Fill;
        _toolbar.FlowDirection = FlowDirection.LeftToRight;
        _toolbar.WrapContents = false;
        _toolbar.BackColor = Theme.White;
        _toolbar.Controls.Add(_viewItem);
        _toolbar.Controls.Add(_requestAdjustment);
        _toolbar.Controls.Add(_requestDisposal);
        _toolbar.Controls.Add(_history);

        Panel footer = new() { Dock = DockStyle.Bottom, Height = 64, BackColor = Theme.White, Padding = new Padding(0, 12, 0, 12) };
        footer.Controls.Add(_toolbar);

        _tabs.Dock = DockStyle.Top;

        // Docking order: host fills the rest; filters and tabs dock at the top, the footer at the bottom.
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
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));   // 3 KPI row
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));   // 4 gap
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // 5 card

        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(_notice, 0, 1);
        layout.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Cream }, 0, 2);
        layout.Controls.Add(kpiRow, 0, 3);
        layout.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Cream }, 0, 4);
        layout.Controls.Add(card, 0, 5);

        Controls.Add(layout);
    }

    private void AddPage(string name)
    {
        GridHost host = new() { Dock = DockStyle.Fill };
        host.Grid.MarkTwoLineColumn("ITEM / CODE");
        host.Grid.MarkStatusColumn("STATUS", InventoryPill);
        host.Grid.HideColumn("ItemId");
        host.Grid.HideColumn("ItemName");
        host.Grid.RowActivated += OpenBatches;
        host.Grid.SelectionChanged += (_, _) => UpdateToolbar();

        _pages.Add((name, host));
    }

    private static Button ActionButton(string text, bool primary, EventHandler onClick, bool visible, Action<Graphics, Rectangle, Color>? icon = null)
    {
        // Enabled stays true: the header actions are always live when visible. Footer actions are enabled in UpdateToolbar.
        IconButton button = new()
        {
            Text = text,
            Height = 38,
            AutoSize = true,
            Padding = new Padding(16, 0, 16, 0),
            Margin = new Padding(0, 0, 10, 0),
            Visible = visible,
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
        if (icon is not null)
        {
            button.SetIcon(icon);
        }

        button.Click += onClick;
        return button;
    }

    private void ShowSelectedPage()
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            _pages[i].Host.Visible = i == _tabs.SelectedIndex && _pages[i].Name != ReportsTab;
        }

        // Filters and item actions do not apply to Reports
        bool isReports = _pages[_tabs.SelectedIndex].Name == ReportsTab;
        _filters.Visible = !isReports;
        _reportsView.Visible = isReports;
        _toolbar.Visible = !isReports;

        // Web Inactive Items footer: "View Selected Item" and "Stock History" only (Inventory.js pane "inactive")
        bool inactive = _pages[_tabs.SelectedIndex].Name == InactiveTab;
        _viewItem.Text = inactive ? "View Selected Item" : "View Item Details";
        _requestAdjustment.Visible = !inactive && Has(PermissionCodes.RequestAdjustment);
        _requestDisposal.Visible = !inactive && Has(PermissionCodes.RequestAdjustment);

        UpdateToolbar();
    }

    private GridHost CurrentHost() => _pages[_tabs.SelectedIndex].Host;

    /// <summary>The item in the selected row of the current tab, or null when nothing is selected.</summary>
    private StockItemRow? SelectedItem()
    {
        DataRow? row = CurrentHost().Grid.SelectedRow;

        return row is not null
            && Guid.TryParse(row["ItemId"].ToString(), out Guid itemId)
            && _itemsById.TryGetValue(itemId, out StockItemRow? item)
                ? item
                : null;
    }

    private void UpdateToolbar()
    {
        bool hasSelection = SelectedItem() is not null;

        _viewItem.Enabled = hasSelection;
        _requestAdjustment.Enabled = hasSelection;
        _requestDisposal.Enabled = hasSelection;
        _history.Enabled = hasSelection;
    }

    private void SetNotice(string text, bool isError = false)
    {
        _notice.Text = text;
        _notice.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    private async Task RefreshAllAsync(string? notice)
    {
        await RefreshKpisAsync();
        await LoadSelectedPageAsync();
        DataChanges.Raise();

        if (notice is not null)
        {
            SetNotice(notice);
        }
    }

    private async Task RefreshKpisAsync()
    {
        try
        {
            InventoryKpis kpis = await _service.GetKpisAsync(_cancellation.Token);

            if (IsDisposed)
            {
                return;
            }

            _totalProducts.SetValue(kpis.TotalItems.ToString(CultureInfo.InvariantCulture));
            _availableStocks.SetValue(kpis.AvailableItems.ToString(CultureInfo.InvariantCulture));
            _lowStock.SetValue(kpis.LowStockItems.ToString(CultureInfo.InvariantCulture), alert: kpis.LowStockItems > 0);
            _outOfStock.SetValue(kpis.OutOfStockItems.ToString(CultureInfo.InvariantCulture), alert: kpis.OutOfStockItems > 0);
        }
        catch (OperationCanceledException)
        {
            // The view was closed while loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            ShowKpiFailure(ex.Message);
        }
        catch (Exception) when (!IsDisposed)
        {
            ShowKpiFailure(LoadError);
        }
    }

    private void ShowKpiFailure(string message)
    {
        foreach (KpiCard card in new[] { _totalProducts, _availableStocks, _lowStock, _outOfStock })
        {
            card.SetValue("-");
        }

        // The KPI row has no message area, so the failure also shows in the first tab.
        _pages[0].Host.ShowMessage(message, isError: true);
    }

    /// <summary>Loads Item List and Inactive Items together, so both tab counts are current at load and reload.</summary>
    private async Task LoadItemTabsAsync()
    {
        try
        {
            IReadOnlyList<StockItemRow> active = await _service.GetItemsAsync(InventoryListFilter.Active, _cancellation.Token);
            IReadOnlyList<StockItemRow> inactive = await _service.GetItemsAsync(InventoryListFilter.Inactive, _cancellation.Token);
            IReadOnlyDictionary<Guid, string> suppliers = await _service.GetItemSuppliersAsync(_cancellation.Token);

            if (IsDisposed)
            {
                return;
            }

            _suppliers = suppliers;
            foreach (StockItemRow row in active.Concat(inactive))
            {
                _itemsById[row.ItemId] = row;
            }

            _pageRows[ItemListTab] = active;
            _pageRows[InactiveTab] = inactive;
            SetTabCount(ItemListTab, active.Count);
            SetTabCount(InactiveTab, inactive.Count);
            RefreshCategories();
            ApplyFilters();
            UpdateToolbar();
        }
        catch (OperationCanceledException)
        {
            // The view was closed while loading.
        }
        catch (Exception)
        {
            // The selected tab shows its own error when it loads.
        }
    }

    /// <summary>Adds the count to a tab label, e.g. "Item List (12)". Zero shows the plain name.</summary>
    private void SetTabCount(string name, int count)
    {
        int index = _pages.FindIndex(page => page.Name == name);
        if (index < 0)
        {
            return;
        }

        _tabs.SetTabText(index, count > 0 ? $"{name} ({count})" : name);
    }

    private async Task LoadSelectedPageAsync()
    {
        if (_pages.Count == 0)
        {
            return;
        }

        (string name, GridHost host) = _pages[_tabs.SelectedIndex];

        try
        {
            IReadOnlyList<StockItemRow> rows;

            if (name == InactiveTab)
            {
                rows = await _service.GetItemsAsync(InventoryListFilter.Inactive, _cancellation.Token);
            }
            else if (name == ReportsTab)
            {
                rows = await _service.GetReportAsync(_cancellation.Token);
            }
            else
            {
                rows = await _service.GetItemsAsync(InventoryListFilter.Active, _cancellation.Token);
            }

            if (IsDisposed)
            {
                return;
            }

            _suppliers = await _service.GetItemSuppliersAsync(_cancellation.Token);

            foreach (StockItemRow row in rows)
            {
                _itemsById[row.ItemId] = row;
            }

            _pageRows[name] = rows;
            RefreshCategories();
            ApplyFilters();
            UpdateToolbar();
        }
        catch (OperationCanceledException)
        {
            // The view was closed while loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            host.ShowMessage(ex.Message, isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            host.ShowMessage(LoadError, isError: true);
        }
    }

    /// <summary>Fills the category list from every loaded item, keeping the current choice when it still exists.</summary>
    private void RefreshCategories()
    {
        string? keep = _category.SelectedIndex > 0 ? _category.SelectedItem as string : null;
        List<string> names = Categories();

        _category.BeginUpdate();
        _category.Items.Clear();
        _category.Items.Add("All Categories");
        _category.Items.AddRange(names.Cast<object>().ToArray());
        _category.EndUpdate();

        int index = keep is null ? 0 : _category.Items.IndexOf(keep);
        _category.SelectedIndex = index < 0 ? 0 : index;
    }

    /// <summary>Applies search, category, and stock state to the loaded rows of the current tab.</summary>
    private void ApplyFilters()
    {
        if (_pages.Count == 0)
        {
            return;
        }

        (string name, GridHost host) = _pages[_tabs.SelectedIndex];
        if (!_pageRows.TryGetValue(name, out IReadOnlyList<StockItemRow>? rows))
        {
            return;
        }

        string query = _search.Text.Trim();
        string? category = _category.SelectedIndex > 0 ? _category.SelectedItem as string : null;
        StockLevel? level = _stockState.SelectedIndex switch
        {
            1 => StockLevel.Available,
            2 => StockLevel.LowStock,
            3 => StockLevel.OutOfStock,
            _ => null,
        };

        List<StockItemRow> filtered = rows.Where(r =>
            (category is null || string.Equals(r.Category, category, StringComparison.OrdinalIgnoreCase))
            && (level is null || r.Level == level)
            && (query.Length == 0
                || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || r.ItemCode.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (r.Category?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)))
            .ToList();

        string empty = rows.Count > 0 && filtered.Count == 0 ? NoFilterMatch : EmptyMessage(name);
        host.ShowRows(ItemTable(filtered), empty);
        UpdateToolbar();
    }

    private static string EmptyMessage(string tabName) => tabName switch
    {
        InactiveTab => "No inactive items.",
        ReportsTab => "No items to report yet.",
        _ => "No active items yet.",
    };

    // ---------- actions ----------

    private async void NewItem_Click(object? sender, EventArgs e)
    {
        await RunAsync(async () =>
        {
            IReadOnlyList<UnitOption> units = await _service.GetUnitsAsync(_cancellation.Token);
            using ItemEditorForm dialog = new(_service, units, Categories(), existing: null);

            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                await RefreshAllAsync("Item added to the list.");
            }
        });
    }

    /// <summary>View Item Details (web footer action): opens the item details popup (stock now, limits, Edit Item).</summary>
    private async void ViewItem_Click(object? sender, EventArgs e)
    {
        StockItemRow? row = SelectedItem();
        if (row is null)
        {
            return;
        }

        await OpenItemDetailsAsync(row);
    }

    /// <summary>
    /// Opens the item from a notification (web notificationLink: the item's details). Loads the item lists first,
    /// because a notification can point to an item that is not in the rows loaded so far.
    /// </summary>
    public async Task OpenItemFromNotificationAsync(Guid itemId)
    {
        await LoadItemTabsAsync();
        if (IsDisposed)
        {
            return;
        }

        if (!_itemsById.TryGetValue(itemId, out StockItemRow? row))
        {
            SetNotice("That item is no longer in the inventory list.", isError: true);
            return;
        }

        await OpenItemDetailsAsync(row);
    }

    /// <summary>The item details popup, shared by the View Item Details button and notification clicks.</summary>
    private async Task OpenItemDetailsAsync(StockItemRow row)
    {
        bool changed;
        using (ItemDetailsForm dialog = new(_service, row, Categories(), Has(PermissionCodes.ManageSettings)))
        {
            changed = dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.Changed;
        }

        if (changed)
        {
            await RefreshAllAsync("Item changes saved.");
        }
    }

    private async void RequestAdjustment_Click(object? sender, EventArgs e)
    {
        StockItemRow? row = SelectedItem();
        if (row is null)
        {
            return;
        }

        await RunAsync(async () =>
        {
            using StockRequestForm dialog = new(_service, row, isDisposal: false);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                await RefreshAllAsync("Adjustment request sent. Waiting for approval.");
            }
        });
    }

    private async void RequestDisposal_Click(object? sender, EventArgs e)
    {
        StockItemRow? row = SelectedItem();
        if (row is null)
        {
            return;
        }

        await RunAsync(async () =>
        {
            using StockRequestForm dialog = new(_service, row, isDisposal: true);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                await RefreshAllAsync("Disposal request sent. Waiting for approval.");
            }
        });
    }

    private void Stocktaking_Click(object? sender, EventArgs e)
    {
        StocktakingRequested?.Invoke(this, EventArgs.Empty);
    }

    private void History_Click(object? sender, EventArgs e)
    {
        StockItemRow? row = SelectedItem();
        if (row is null)
        {
            return;
        }

        using StockHistoryForm dialog = new(_service, row.ItemId, row.Name, row.UnitName);
        dialog.ShowDialog(FindForm());
    }

    private void Approvals_Click(object? sender, EventArgs e)
    {
        ApprovalsRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void OpenBatches(object? sender, EventArgs e)
    {
        DataRow? row = (sender as PagedGrid)?.SelectedRow;

        if (row is null || !Guid.TryParse(row["ItemId"].ToString(), out Guid itemId))
        {
            return;
        }

        string summary = _itemsById.TryGetValue(itemId, out StockItemRow? item)
            ? $"{item.ItemCode} · {(string.IsNullOrWhiteSpace(item.Category) ? "No category" : item.Category)} · {item.UnitName}"
            : string.Empty;
        using BatchBreakdownForm dialog = new(_service, itemId, row["ItemName"].ToString() ?? string.Empty, summary);
        dialog.ShowDialog(FindForm());
    }

    private List<string> Categories()
    {
        return _itemsById.Values
            .Select(item => item.Category)
            .Where(category => !string.IsNullOrWhiteSpace(category))
            .Select(category => category!)
            .Distinct()
            .OrderBy(category => category)
            .ToList();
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

    /// <summary>Web status badges (ui.js and Inventory.js STATUS): 10% or 20% tint of the status color; inactive uses gray-200.</summary>
    private static (Color Fore, Color Back) InventoryPill(string text) => text switch
    {
        "Available" => (Theme.Teal, Theme.Tint(Theme.Teal, 0.10f)),
        "Low Stock" => (Theme.Ink, Theme.Tint(Theme.Sun, 0.20f)),
        "Out of Stock" => (Theme.Danger, Theme.Tint(Theme.Danger, 0.10f)),
        _ => (Theme.Muted, Theme.Border),
    };

    private DataTable ItemTable(IEnumerable<StockItemRow> rows)
    {
        DataTable table = ViewText.NewTable(
            "ITEM / CODE", "CATEGORY", "USABLE STOCK", "RESERVED", "AVAILABLE",
            "UNIT", "LOW STOCK LEVEL", "SUPPLIER", "STATUS", "ItemId", "ItemName");

        foreach (StockItemRow row in rows)
        {
            string status = row.Active ? ViewText.StockLevelText(row.Level) : "Inactive";

            table.Rows.Add(
                $"{row.ItemCode}\n{row.Name}",
                string.IsNullOrWhiteSpace(row.Category) ? "-" : row.Category,
                ViewText.Number(row.UsableQty),
                ViewText.Number(row.ReservedQty),
                ViewText.Number(row.AvailableQty),
                row.UnitName,
                ViewText.Minimum(row.MinimumQty),
                SupplierText(row.ItemId),
                status,
                row.ItemId.ToString(),
                row.Name);
        }

        return table;
    }
}
