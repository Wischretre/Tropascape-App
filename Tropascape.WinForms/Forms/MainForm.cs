using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;
using Tropascape.WinForms.Views;

namespace Tropascape.WinForms.Forms;

/// <summary>
/// Main window. Shows only the menu items the signed-in user's permissions allow.
/// Closes with DialogResult.Retry when the user logs out, so the caller can show the sign-in screen again.
/// </summary>
public partial class MainForm : Form
{
    private readonly AuthService _auth;
    private readonly IReadOnlyDictionary<string, bool> _permissions;
    private readonly SessionService _session;
    private readonly DashboardService _dashboardService;
    private readonly InventoryService _inventoryService;
    private readonly RequisitionService _requisitionService;
    private readonly PurchasingService _purchasingService;
    private readonly DeliveryService _deliveryService;
    private readonly NotificationService _notificationService;
    private readonly SettingsService _settingsService;
    private readonly System.Windows.Forms.Timer _bellTimer = new() { Interval = 30_000 };
    private NotificationPopover? _popover;
    private readonly System.Windows.Forms.Timer _notifyTimer = new() { Interval = 60_000 };
    private readonly SeenNotifications _seen = new();
    private readonly NotificationToasts _toasts;
    private NotifyIcon? _trayIcon;
    private bool _notificationsPrimed;

    /// <summary>Primary screens that implement IReloadableView, kept alive between sidebar clicks. Cleared when the window closes (logout).</summary>
    private readonly Dictionary<string, Control> _pageCache = new(StringComparer.Ordinal);

    /// <summary>Cached screens whose data changed while another screen was on show (a child page). Reloaded on their next show.</summary>
    private readonly HashSet<string> _stale = new(StringComparer.Ordinal);

    /// <summary>Screens loaded at sign-in, so switching to them is instant.</summary>
    private static readonly string[] PreloadedSections = { "Dashboard", "Requisition", "Inventory", "Purchasing", "Delivery", "Settings" };
    private readonly Dictionary<string, Button> _navButtons = new(StringComparer.Ordinal);

    /// <summary>
    /// Layout of each page, taken from the web screenshots. Values are placeholders until the data screens are built.
    /// </summary>
    private sealed record ScreenSpec(
        string Title,
        string[] Kpis,
        string[] Tabs,
        string[] Headers,
        string TwoLineHeader,
        string StatusHeader);

    private static readonly Dictionary<string, ScreenSpec> Screens = new(StringComparer.Ordinal)
    {
        ["Dashboard"] = new(
            "Dashboard",
            ["Total Inventory", "Low Stock", "Pending Requisitions", "Pending PO", "Ongoing Deliveries"],
            ["Recent Requisitions", "Low Stock Alerts", "Delivery Overview", "Recent Activities"],
            ["REQUEST / REQUESTER", "SUBMITTED", "ITEMS", "STATUS"],
            "REQUEST / REQUESTER",
            "STATUS"),
        ["Requisition"] = new(
            "Requisition",
            ["Open Requests", "Pending Approval", "Ready for Collection", "Partially Fulfilled"],
            ["All Requests", "My Requests", "Drafts"],
            ["REQUEST / ITEM", "REQUESTER", "SUBMITTED", "QUANTITY", "TYPE", "STATUS"],
            "REQUEST / ITEM",
            "STATUS"),
        ["Inventory"] = new(
            "Inventory",
            ["Total Products", "Available Stocks", "Low Stock", "Out of Stock"],
            ["Item List", "Inactive Items", "Reports"],
            ["ITEM / CODE", "CATEGORY", "USABLE STOCK", "RESERVED", "AVAILABLE", "UNIT", "LOW STOCK LEVEL", "SUPPLIER", "STATUS"],
            "ITEM / CODE",
            "STATUS"),
        ["Purchasing"] = new(
            "Purchasing",
            ["Total Orders", "Draft", "Awaiting Supplier Confirmation"],
            [],
            ["PO / SUPPLIER", "ISSUED", "EXPECTED", "ITEMS", "RESTOCK FORM", "TOTAL · PHP", "STATE"],
            "PO / SUPPLIER",
            "STATE"),
        ["Delivery"] = new(
            "Delivery",
            ["Delivery Events", "Receiving", "Open Discrepancies", "Finalized"],
            ["Delivery Records", "Waiting Queue", "Discrepancies", "Corrections"],
            ["DELIVERY / PO", "SUPPLIER", "EXPECTED", "RECEIVED", "RECEIVER", "STATE"],
            "DELIVERY / PO",
            "STATE"),
    };

    public MainForm(
        AuthService auth,
        IReadOnlyDictionary<string, bool> permissions,
        SessionService session,
        DashboardService dashboardService,
        InventoryService inventoryService,
        RequisitionService requisitionService,
        PurchasingService purchasingService,
        DeliveryService deliveryService,
        NotificationService notificationService,
        SettingsService settingsService)
    {
        _auth = auth;
        _permissions = permissions;
        _session = session;
        _dashboardService = dashboardService;
        _inventoryService = inventoryService;
        _requisitionService = requisitionService;
        _purchasingService = purchasingService;
        _deliveryService = deliveryService;
        _notificationService = notificationService;
        _settingsService = settingsService;

        InitializeComponent();
        BuildMenu();
        ShowUserInfo();
        _dateLabel.Text = DateTime.Now.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture) + " · Cebu, Philippines";
        ShowSection("Dashboard");

        _bell.Click += (_, _) => OpenNotifications();
        _bellTimer.Tick += async (_, _) => await RefreshBellAsync();
        _bellTimer.Start();
        Shown += async (_, _) => await RefreshBellAsync();
        Shown += async (_, _) => await PreloadPagesAsync();
        DataChanges.Changed += OnDataChanged;

        _toasts = new NotificationToasts(this, n => OpenNotification(n));
        _notifyTimer.Tick += async (_, _) => await PollNotificationsAsync();
        Shown += async (_, _) =>
        {
            _notifyTimer.Start();
            await PollNotificationsAsync();
        };
    }

    /// <summary>
    /// Checks for new notifications every minute, as the web app does. The first check after sign-in records what already
    /// exists without alerting. Each new notification shows a pop-up and plays the chime once.
    /// </summary>
    private async Task PollNotificationsAsync()
    {
        NotificationFeed feed;
        try
        {
            feed = await _notificationService.GetFeedAsync(50, CancellationToken.None);
        }
        catch (Exception)
        {
            return; // not signed in, or offline: try again on the next tick
        }

        if (IsDisposed)
        {
            return;
        }

        _bell.Count = feed.UnreadCount;
        List<NotificationRow> unread = feed.Items.Where(n => n.Unread).ToList();

        if (!_notificationsPrimed)
        {
            foreach (NotificationRow n in unread)
            {
                _seen.Add(n.Id);
            }

            _notificationsPrimed = true;
            _seen.Save();
            return;
        }

        List<NotificationRow> fresh = unread.Where(n => !_seen.Contains(n.Id)).ToList();
        if (fresh.Count == 0)
        {
            return;
        }

        foreach (NotificationRow n in fresh)
        {
            _seen.Add(n.Id);
        }

        _seen.Save();
        _toasts.Show(fresh);
        NotificationChime.Play();

        // While the window is in the background, also show a tray balloon (the desktop equivalent of the web alert)
        if (!ContainsFocus || WindowState == FormWindowState.Minimized)
        {
            ShowBalloon(fresh);
        }
    }

    private void ShowBalloon(IReadOnlyList<NotificationRow> fresh)
    {
        _trayIcon ??= new NotifyIcon { Icon = SystemIcons.Information, Visible = true, Text = "Tropascape Café" };
        _trayIcon.BalloonTipTitle = "Tropascape Café";
        _trayIcon.BalloonTipText = fresh.Count > 1 ? $"{fresh.Count} new notifications" : fresh[0].Text;
        _trayIcon.ShowBalloonTip(8000);
    }

    /// <summary>
    /// Opens the item a notification points to, after marking it read. Same destinations as the web app (notificationLink).
    /// </summary>
    private async void OpenNotification(NotificationRow notification)
    {
        try
        {
            if (notification.Unread)
            {
                await _notificationService.MarkReadAsync(notification.Id, CancellationToken.None);
            }
        }
        catch (Exception)
        {
            // Opening the item still works if the mark fails.
        }

        await RefreshBellAsync();

        Guid sourceId = notification.SourceId ?? Guid.Empty;
        switch (NotificationRouter.DestinationFor(notification))
        {
            case NotificationDestination.Requisition:
                await OpenRequisitionFromNotificationAsync(sourceId);
                break;
            case NotificationDestination.InventoryItem:
                await OpenInventoryItemFromNotificationAsync(sourceId);
                break;
            case NotificationDestination.RestockForm:
                ShowRestockForm(sourceId);
                break;
            case NotificationDestination.PurchasingOrders:
                ShowSection("Purchasing");
                OpenPurchasingTab("orders");
                break;
            case NotificationDestination.PurchasingDrafts:
                ShowPurchasingSection("drafts");
                break;
            case NotificationDestination.PurchasingChanges:
                ShowPurchasingSection("changes");
                break;
            case NotificationDestination.DeliveryRecord:
                await OpenDeliveryFromNotificationAsync(sourceId);
                break;
            case NotificationDestination.Delivery:
                ShowSection("Delivery");
                break;
        }
    }

    private async Task OpenRequisitionFromNotificationAsync(Guid requisitionId)
    {
        bool isBulk = false;
        try
        {
            IReadOnlyList<RequisitionLineRow> lines = await VisibleRequisitionLinesAsync();
            isBulk = lines.Any(l => l.RequisitionId == requisitionId && l.IsBulk);
        }
        catch (Exception)
        {
            // Open the details page anyway; only the Bulk label depends on this.
        }

        ShowRequisitionFull(requisitionId, isBulk);
    }

    /// <summary>All requests for approvers and fulfillers; the requester's own requests otherwise.</summary>
    private async Task<IReadOnlyList<RequisitionLineRow>> VisibleRequisitionLinesAsync()
    {
        try
        {
            return await _requisitionService.GetLinesAsync(false, CancellationToken.None);
        }
        catch (ServiceException)
        {
            return await _requisitionService.GetLinesAsync(true, CancellationToken.None);
        }
    }

    /// <summary>Opens the Inventory screen with the notified item's details popup (web notificationLink).</summary>
    private async Task OpenInventoryItemFromNotificationAsync(Guid itemId)
    {
        ShowSection("Inventory");
        if (_pageCache.TryGetValue("Inventory", out Control? page) && page is InventoryView inventory)
        {
            await inventory.OpenItemFromNotificationAsync(itemId);
        }
    }

    /// <summary>Opens the Delivery screen with the notified delivery's details (web notificationLink).</summary>
    private async Task OpenDeliveryFromNotificationAsync(Guid deliveryId)
    {
        ShowSection("Delivery");
        if (_pageCache.TryGetValue("Delivery", out Control? page) && page is DeliveryView delivery)
        {
            await delivery.OpenFromNotificationAsync(deliveryId);
        }
    }

    private void OpenPurchasingTab(string key)
    {
        if (_pageCache.TryGetValue("Purchasing", out Control? page) && page is PurchasingView purchasing)
        {
            purchasing.OpenTab(key);
        }
    }

    /// <summary>Called after any successful write on any screen. Reloads the visible cached screen and marks the rest stale.</summary>
    private async void OnDataChanged() => await RefreshAllCachedViewsAsync();

    /// <summary>Marks every cached screen stale, so each reloads on its next show. Used when a child page may have written data.</summary>
    private void MarkCachedStale()
    {
        foreach (string name in _pageCache.Keys)
        {
            _stale.Add(name);
        }
    }

    private void BuildMenu()
    {
        // Dashboard is always visible. Modules show only when a permission grants them.
        AddNavButton("Dashboard", visible: true);
        AddNavButton("Requisition", HasAny(
            PermissionCodes.SubmitRequisition,
            PermissionCodes.ApproveRequisition,
            PermissionCodes.FulfillRequisition,
            PermissionCodes.RequestRequisitionCancel,
            PermissionCodes.ViewRequisitions));
        AddNavButton("Inventory", HasAny(
            PermissionCodes.AdjustStock,
            PermissionCodes.SubmitRepf,
            PermissionCodes.CountStock,
            PermissionCodes.ConfigureThresholds,
            PermissionCodes.RequestAdjustment));
        AddNavButton("Purchasing", HasAny(
            PermissionCodes.IssuePo,
            PermissionCodes.ReviewInvoice,
            PermissionCodes.ManageSuppliers,
            PermissionCodes.SubmitRepf));
        AddNavButton("Delivery", HasAny(
            PermissionCodes.ReceiveDelivery,
            PermissionCodes.InspectDelivery,
            PermissionCodes.FinalizeDelivery,
            PermissionCodes.ResolveDiscrepancy,
            PermissionCodes.ReviewInvoice));

        _settingsButton.Click += (_, _) => ShowSection("Settings");
        _navButtons["Settings"] = _settingsButton;
    }

    private void AddNavButton(string name, bool visible)
    {
        if (!visible)
        {
            return;
        }

        NavButton button = new()
        {
            Text = name,
            Width = 204,
            Height = 42,
            Margin = new Padding(0, 0, 0, 6),
        };

        Theme.StyleNav(button, active: false);
        Theme.Round(button, 10);
        button.Icon = IconFor(name);
        button.Click += (_, _) => ShowSection(name);
        _navButtons[name] = button;
        _menuItems.Controls.Add(button);
    }

    private static Action<Graphics, Rectangle, Color>? IconFor(string name)
    {
        Action<Graphics, Rectangle, Color>? icon = null;

        switch (name)
        {
            case "Dashboard":
                icon = Icons.Dashboard;
                break;
            case "Requisition":
                icon = Icons.Requisition;
                break;
            case "Inventory":
                icon = Icons.Inventory;
                break;
            case "Purchasing":
                icon = Icons.Purchasing;
                break;
            case "Delivery":
                icon = Icons.Delivery;
                break;
        }

        return icon;
    }

    private bool HasAny(params string[] codes)
    {
        return codes.Any(code => _permissions.TryGetValue(code, out bool granted) && granted);
    }

    private void ShowUserInfo()
    {
        UserSession? user = _session.Current;

        string name = !string.IsNullOrWhiteSpace(user?.DisplayName)
            ? user!.DisplayName
            : user?.Email ?? "Signed in";

        _nameLabel.Text = name;
        _roleLabel.Text = user?.RoleName ?? string.Empty;
        _initialsLabel.Text = Initials(name);

        // Circle avatar
        using GraphicsPath circle = new();
        circle.AddEllipse(0, 0, _initialsLabel.Width, _initialsLabel.Height);
        _initialsLabel.Region = new Region(circle);
    }

    private static string Initials(string name)
    {
        string[] words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return "--";
        }

        string first = words[0][..1];
        string second = words.Length > 1 ? words[1][..1] : string.Empty;
        return (first + second).ToUpperInvariant();
    }

    private InventoryView CreateInventory()
    {
        // Prepared by: the profile display name, or the email when no name is on file. Never blank.
        UserSession? user = _session.Current;
        string preparedBy = !string.IsNullOrWhiteSpace(user?.DisplayName)
            ? user!.DisplayName
            : !string.IsNullOrWhiteSpace(user?.Email) ? user!.Email : "Signed-in user";

        InventoryView view = new(_inventoryService, _permissions, preparedBy);
        view.ApprovalsRequested += (_, _) => ShowApprovals();
        view.StocktakingRequested += (_, _) => ShowStockCount();
        view.RestockFormRequested += (_, _) => ShowRestockForm();
        view.NavigateRequested += (_, module) =>
        {
            if (_navButtons.ContainsKey(module))
            {
                ShowSection(module);
            }
        };
        return view;
    }

    private DashboardView CreateDashboard()
    {
        DashboardView view = new(_dashboardService);
        view.NavigateRequested += (_, module) =>
        {
            if (_navButtons.ContainsKey(module))
            {
                ShowSection(module);
            }
        };
        return view;
    }

    /// <summary>Opens Adjustment Approvals as its own page (web #inventory-approvals). Requires adjust_stock, as on the web.</summary>
    private void ShowApprovals()
    {
        if (!HasAny(PermissionCodes.AdjustStock))
        {
            ShowSection("Inventory");
            return;
        }

        foreach (KeyValuePair<string, Button> pair in _navButtons)
        {
            Theme.StyleNav(pair.Value, active: pair.Key == "Inventory");
        }

        _breadcrumbLabel.Text = "Tropascape / Inventory / Adjustment Approvals";
        MarkCachedStale();

        DisposeUnlessCached();

        _contentPanel.Controls.Clear();

        AdjustmentApprovalsView view = new(_inventoryService);
        view.BackRequested += (_, _) => ShowSection("Inventory");
        _contentPanel.Controls.Add(WithBack(view, () => ShowSection("Inventory")));
    }

    /// <summary>Opens Stock Count as its own page (web #inventory-stocktaking). Back returns to Inventory.</summary>
    private void ShowStockCount()
    {
        foreach (KeyValuePair<string, Button> pair in _navButtons)
        {
            Theme.StyleNav(pair.Value, active: pair.Key == "Inventory");
        }

        _breadcrumbLabel.Text = "Tropascape / Inventory / Stock Count";
        MarkCachedStale();

        DisposeUnlessCached();

        _contentPanel.Controls.Clear();

        StocktakingForm view = new(_inventoryService);
        view.BackRequested += (_, _) => ShowSection("Inventory");
        _contentPanel.Controls.Add(WithBack(view, () => ShowSection("Inventory")));
    }

    /// <summary>Opens the Restock Form page (web #repf) from the Inventory header. Back returns to Inventory; Restock Form needs submit_repf.</summary>
    private void ShowRestockForm(Guid? formId = null)
    {
        if (!HasAny(PermissionCodes.SubmitRepf))
        {
            ShowSection("Inventory");
            return;
        }

        foreach (KeyValuePair<string, Button> pair in _navButtons)
        {
            Theme.StyleNav(pair.Value, active: pair.Key == "Inventory");
        }

        _breadcrumbLabel.Text = "Tropascape / Inventory / Restock Form";
        MarkCachedStale();

        DisposeUnlessCached();

        _contentPanel.Controls.Clear();

        RestockFormView view = new(_purchasingService, _inventoryService, _permissions);
        view.BackRequested += (_, _) => ShowSection("Inventory");
        _contentPanel.Controls.Add(WithBack(view, view.GoBack));
        if (formId is { } id)
        {
            _ = view.ShowDetailAsync(id, null);
        }
    }

    /// <summary>The main Purchasing page, wired so its header buttons open Draft Orders, Suppliers, and Change Requests as their own pages.</summary>
    private PurchasingView CreatePurchasing()
    {
        PurchasingView view = new(_purchasingService, _permissions);
        view.SectionRequested += (_, key) => ShowPurchasingSection(key);
        return view;
    }

    /// <summary>
    /// Opens Draft Orders, Suppliers, or Change Requests as its own page (web #purchasing-drafts, #suppliers, #purchasing-requests).
    /// Back returns to Purchasing. Change Requests needs review_invoice, as on the web.
    /// </summary>
    private void ShowPurchasingSection(string key)
    {
        if (key == "changes" && !HasAny(PermissionCodes.ReviewInvoice))
        {
            ShowSection("Purchasing");
            return;
        }

        foreach (KeyValuePair<string, Button> pair in _navButtons)
        {
            Theme.StyleNav(pair.Value, active: pair.Key == "Purchasing");
        }

        _breadcrumbLabel.Text = $"Tropascape / Purchasing / {PurchasingView.PageTitle(key)}";
        MarkCachedStale();

        DisposeUnlessCached();

        _contentPanel.Controls.Clear();

        PurchasingView view = new(_purchasingService, _permissions, key);
        _contentPanel.Controls.Add(WithBack(view, () => ShowSection("Purchasing")));
        _ = view.ReloadAsync();
    }

    /// <summary>
    /// Refreshes every cached screen after a write (for example a requisition submitted, a delivery received,
    /// stock adjusted, or settings saved). The visible screen reloads now; the others are marked stale and reload on their next show.
    /// </summary>
    public async Task RefreshAllCachedViewsAsync()
    {
        List<Task> loads = new();
        foreach (KeyValuePair<string, Control> pair in _pageCache)
        {
            if (pair.Value.Parent == _contentPanel && pair.Value is IReloadableView visible)
            {
                loads.Add(visible.ReloadAsync());
            }
            else
            {
                _stale.Add(pair.Key);
            }
        }

        await Task.WhenAll(loads);
    }

    /// <summary>Creates the sidebar screens that load at sign-in, loads them all together, and keeps them cached.</summary>
    private async Task PreloadPagesAsync()
    {
        List<Task> loads = new();
        foreach (string name in PreloadedSections)
        {
            if (_pageCache.ContainsKey(name))
            {
                continue;
            }

            ScreenSpec spec = Screens.TryGetValue(name, out ScreenSpec? found)
                ? found
                : new ScreenSpec(name, [], [], [], string.Empty, string.Empty);

            Control page = CreateSectionPage(name, spec);
            if (page is IReloadableView reloadable)
            {
                _pageCache[name] = page;
                loads.Add(reloadable.ReloadAsync());
            }
            else
            {
                page.Dispose();
            }
        }

        await Task.WhenAll(loads);
    }

    /// <summary>Creates one sidebar screen with its events wired.</summary>
    private Control CreateSectionPage(string name, ScreenSpec spec) => name switch
    {
        "Dashboard" => CreateDashboard(),
        "Inventory" => CreateInventory(),
        "Requisition" => CreateRequisition(),
        "Purchasing" => CreatePurchasing(),
        "Delivery" => new DeliveryView(_deliveryService, _permissions),
        "Settings" => new SettingsView(_settingsService, _permissions),
        _ => BuildPage(spec),
    };

    /// <summary>Disposes the screens leaving the workspace, except cached primary screens, which stay alive for reuse.</summary>
    private void DisposeUnlessCached()
    {
        foreach (Control old in _contentPanel.Controls)
        {
            if (!_pageCache.ContainsValue(old))
            {
                old.Dispose();
            }
        }
    }

    /// <summary>The Requisition queue, wired to its History and full-details pages.</summary>
    private RequisitionView CreateRequisition()
    {
        RequisitionView view = new(_requisitionService, _permissions);
        view.HistoryRequested += (_, _) => ShowRequisitionHistory();
        view.FullDetailsRequested += (_, args) => ShowRequisitionFull(args.RequisitionId, args.IsBulk);
        return view;
    }

    /// <summary>Opens the Requisition queue with a notice (for example after Revise and Resubmit).</summary>
    private void ShowRequisitionNotice(string notice)
    {
        RequisitionView view = CreateRequisition();
        view.ShowNotice(notice);
        ShowRequisitionChild("Tropascape / Requisition", view, () => ShowSection("Requisition"));
    }

    /// <summary>Opens one request's full details page (web #requisition-details). Back returns to the queue.</summary>
    private void ShowRequisitionFull(Guid requisitionId, bool isBulk)
    {
        RequisitionFullDetailsView view = new(_requisitionService, _inventoryService, _permissions, requisitionId, isBulk);
        view.BackRequested += (_, _) => ShowSection("Requisition");
        view.HistoryRequested += (_, _) => ShowRequisitionHistory();
        view.ReviseRequested += (_, _) => ShowRequisitionNotice("Draft created. Open Drafts on the Requisition screen to edit and submit it.");
        ShowRequisitionChild("Tropascape / Requisition / Request Details", view, () => ShowSection("Requisition"));
    }

    /// <summary>Opens Requisition History (web #requisition-actions). Back returns to the queue.</summary>
    private void ShowRequisitionHistory()
    {
        RequisitionHistoryView view = new(_requisitionService, _permissions);
        view.BackRequested += (_, _) => ShowSection("Requisition");
        ShowRequisitionChild("Tropascape / Requisition / History", view, () => ShowSection("Requisition"));
    }

    /// <summary>Shows a Requisition sub-page in the workspace, keeping the Requisition item highlighted in the sidebar. Back returns to the queue.</summary>
    private void ShowRequisitionChild(string crumb, Control page, Action back)
    {
        foreach (KeyValuePair<string, Button> pair in _navButtons)
        {
            Theme.StyleNav(pair.Value, active: pair.Key == "Requisition");
        }

        _breadcrumbLabel.Text = crumb;
        MarkCachedStale();

        DisposeUnlessCached();

        _contentPanel.Controls.Clear();
        _contentPanel.Controls.Add(WithBack(page, back));
    }

    /// <summary>Puts the one standard Back button at the top-left of a child page, with the page filling the rest.</summary>
    private static Panel WithBack(Control page, Action back)
    {
        Panel host = new() { Dock = DockStyle.Fill, BackColor = Theme.Cream };

        Panel bar = new()
        {
            Dock = DockStyle.Top,
            Height = 52,
            BackColor = Theme.Cream,
            Padding = new Padding(0, 8, 0, 6),
        };

        BackButton button = new() { Dock = DockStyle.Left };
        button.Click += (_, _) => back();
        bar.Controls.Add(button);

        page.Dock = DockStyle.Fill;
        host.Controls.Add(page);
        host.Controls.Add(bar);
        return host;
    }

    private void ShowSection(string name)
    {
        foreach (KeyValuePair<string, Button> pair in _navButtons)
        {
            Theme.StyleNav(pair.Value, active: pair.Key == name);
        }

        _breadcrumbLabel.Text = $"Tropascape / {name}";

        DisposeUnlessCached();

        _contentPanel.Controls.Clear();

        ScreenSpec spec = Screens.TryGetValue(name, out ScreenSpec? found)
            ? found
            : new ScreenSpec(name, [], [], [], string.Empty, string.Empty);

        Control page;
        if (_pageCache.TryGetValue(name, out Control? cached))
        {
            // Loaded at sign-in: show at once. Reload only when a child page changed its data.
            page = cached;
            if (_stale.Remove(name) && page is IReloadableView reloadable)
            {
                _ = reloadable.ReloadAsync();
            }
        }
        else
        {
            page = CreateSectionPage(name, spec);
            if (page is IReloadableView fresh)
            {
                _pageCache[name] = page;
                _ = fresh.ReloadAsync();
            }
        }

        _contentPanel.Controls.Add(page);
    }

    /// <summary>
    /// Builds the page with the same order as the web screens: title, KPI row, then one card with tabs and a grid.
    /// Controls are added bottom-up because docking order depends on the Controls collection.
    /// </summary>
    private static Panel BuildPage(ScreenSpec spec)
    {
        Panel page = new() { Dock = DockStyle.Fill, BackColor = Theme.Cream };

        // Card (fills the rest of the page)
        Card card = new()
        {
            Dock = DockStyle.Fill,
            Padding = Padding.Empty,
            Margin = new Padding(0, 20, 0, 0),
            Radius = 14,
        };

        if (spec.Headers.Length > 0)
        {
            PagedGrid grid = new() { Dock = DockStyle.Fill };
            DataTable table = new();
            foreach (string header in spec.Headers)
            {
                table.Columns.Add(header);
            }

            if (spec.TwoLineHeader.Length > 0)
            {
                grid.MarkTwoLineColumn(spec.TwoLineHeader);
            }

            if (spec.StatusHeader.Length > 0)
            {
                grid.MarkStatusColumn(spec.StatusHeader);
            }

            grid.SetData(table);
            card.Controls.Add(grid);
        }
        else
        {
            Label note = new()
            {
                Dock = DockStyle.Fill,
                Text = "This screen is not built yet.",
                Font = Theme.Body(10.5f),
                ForeColor = Theme.Muted,
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Theme.White,
            };
            card.Controls.Add(note);
        }

        if (spec.Tabs.Length > 0)
        {
            TabStripBar tabs = new() { Dock = DockStyle.Top };
            tabs.SetTabs(spec.Tabs);
            card.Controls.Add(tabs);
        }

        // KPI row (one column per KPI, equal width)
        if (spec.Kpis.Length > 0)
        {
            TableLayoutPanel kpiRow = new()
            {
                Dock = DockStyle.Top,
                Height = 96,
                ColumnCount = spec.Kpis.Length,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(0),
            };

            foreach (string _ in spec.Kpis)
            {
                kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / spec.Kpis.Length));
            }

            kpiRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            for (int i = 0; i < spec.Kpis.Length; i++)
            {
                KpiCard kpi = new(spec.Kpis[i], "0")
                {
                    Dock = DockStyle.Fill,
                    Margin = i < spec.Kpis.Length - 1 ? new Padding(0, 0, 16, 0) : new Padding(0),
                };
                kpiRow.Controls.Add(kpi, i, 0);
            }

            page.Controls.Add(kpiRow);
        }

        // Title (top)
        Label title = new()
        {
            Dock = DockStyle.Top,
            Height = 56,
            Text = spec.Title,
            Font = Theme.Body(26f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.Cream,
        };

        page.Controls.Add(card);
        page.Controls.Add(title);

        // Re-order: the KPI row must sit between the title and the card
        if (spec.Kpis.Length > 0)
        {
            page.Controls.SetChildIndex(card, 0);
        }

        return page;
    }

    /// <summary>Updates the bell's unread count. A failed check keeps the last count; the next tick tries again.</summary>
    private async Task RefreshBellAsync()
    {
        try
        {
            _bell.Count = await _notificationService.GetUnreadCountAsync();
        }
        catch (Exception)
        {
            // Keep the last count.
        }
    }

    private async void OpenNotifications()
    {
        if (_popover is null)
        {
            _popover = new NotificationPopover(_notificationService);
            _popover.Changed += async (_, _) => await RefreshBellAsync();
            _popover.OpenRequested += (_, n) => OpenNotification(n);
        }

        await _popover.LoadAsync();
        _popover.ShowBelow(_bell);
    }

    private void Header_Paint(object? sender, PaintEventArgs e)
    {
        // Thin border under the header bar (web: border-b border-gray-200)
        using Pen pen = new(Theme.Border);
        e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
    }

    private void QuoteCard_Paint(object? sender, PaintEventArgs e)
    {
        // Rounded sand outline around the quote card
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle rect = new(0, 0, _quoteCard.Width - 1, _quoteCard.Height - 1);
        using GraphicsPath path = Theme.RoundedPath(rect, 12);
        using Pen pen = new(Theme.Tint(Theme.Sand, 0.45f));
        e.Graphics.DrawPath(pen, path);

        // Sun icon at the top-left of the quote card (web AppShell.js sun icon)
        Icons.Sun(e.Graphics, new Rectangle(14, 8, 22, 22), Theme.Sun);
    }

    private async void LogOutButton_Click(object? sender, EventArgs e)
    {
        _logOutButton.Enabled = false;
        await _auth.SignOutAsync();
        DialogResult = DialogResult.Retry;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // Closed with the window's X button (not through Log Out): end the session.
        if (DialogResult != DialogResult.Retry)
        {
            _ = _auth.SignOutAsync();
        }

        _bellTimer.Stop();
        _popover?.Dispose();
        DataChanges.Changed -= OnDataChanged;
        _notifyTimer.Stop();
        _notifyTimer.Dispose();
        _trayIcon?.Dispose();
        _seen.Save();

        // Cached screens are detached from the workspace, so dispose them here (logout or window close).
        foreach (Control cachedPage in _pageCache.Values)
        {
            cachedPage.Dispose();
        }

        _pageCache.Clear();

        base.OnFormClosed(e);
    }
}
