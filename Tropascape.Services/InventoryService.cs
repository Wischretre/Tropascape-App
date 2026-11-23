using Tropascape.Data;
using System.Globalization;
using Tropascape.Domain.Models;

namespace Tropascape.Services;

/// <summary>
/// Inventory reads and writes. Every method checks the database permission first, so the UI cannot bypass it.
/// Access to the screen uses the same codes that show the Inventory menu item (MainForm.BuildMenu).
///
/// Permissions:
///   Screen and reads:          adjust_stock, submit_repf, count_stock, configure_thresholds, request_adjustment
///   Reports tab:               view_reports
///   Item create and edit:      manage_settings (plus configure_thresholds when thresholds are saved)
///   Adjustment request:        request_adjustment or adjust_stock
///   Disposal request:          request_adjustment
///   Stocktaking (all steps):   count_stock
///
/// Stock never changes here. Adjustments and disposals are recorded as requests; an approver with adjust_stock decides them.
/// </summary>
public sealed class InventoryService
{
    public static readonly IReadOnlyList<string> AccessCodes =
    [
        PermissionCodes.AdjustStock,
        PermissionCodes.SubmitRepf,
        PermissionCodes.CountStock,
        PermissionCodes.ConfigureThresholds,
        PermissionCodes.RequestAdjustment,
    ];

    private const string AccessDenied = "You do not have permission to open Inventory.";

    private readonly InventoryRepository _repository;
    private readonly PermissionService _permissions;

    public InventoryService(InventoryRepository repository, PermissionService permissions)
    {
        _repository = repository;
        _permissions = permissions;
    }

    // ---------- reads ----------

    public async Task<InventoryKpis> GetKpisAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        DateOnly today = PhilippineClock.Today();

        return await ServiceGuard.RunAsync(() => _repository.GetKpisAsync(today, cancellationToken));
    }

    public async Task<IReadOnlyList<StockItemRow>> GetItemsAsync(InventoryListFilter filter, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        DateOnly today = PhilippineClock.Today();

        return await ServiceGuard.RunAsync(() => _repository.GetItemsAsync(filter, today, cancellationToken));
    }

    public async Task<IReadOnlyList<BatchStockRow>> GetBatchBreakdownAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        DateOnly today = PhilippineClock.Today();

        return await ServiceGuard.RunAsync(() => _repository.GetBatchBreakdownAsync(itemId, today, cancellationToken));
    }

    /// <summary>Stock summary for every item, active or inactive. Requires view_reports.</summary>
    public async Task<IReadOnlyList<StockItemRow>> GetReportAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync("You do not have permission to view reports.", [PermissionCodes.ViewReports]);
        DateOnly today = PhilippineClock.Today();

        return await ServiceGuard.RunAsync(() => _repository.GetItemsAsync(InventoryListFilter.All, today, cancellationToken));
    }

    public async Task<IReadOnlyList<UnitOption>> GetUnitsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListUnitsAsync(cancellationToken));
    }

    public async Task<ItemEditModel?> GetItemForEditAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.GetItemForEditAsync(itemId, cancellationToken));
    }

    public async Task<IReadOnlyList<StocktakingSessionRow>> GetOpenSessionsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(StocktakingDenied, [PermissionCodes.CountStock]);
        return await ServiceGuard.RunAsync(() => _repository.ListOpenSessionsAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<CountLineRow>> GetCountLinesAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(StocktakingDenied, [PermissionCodes.CountStock]);
        DateOnly today = PhilippineClock.Today();

        return await ServiceGuard.RunAsync(() => _repository.ListCountLinesAsync(sessionId, today, cancellationToken));
    }

    /// <summary>Supplier names per item for the Supplier column. Items with no current supplier are absent from the map.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> GetItemSuppliersAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        DateOnly today = PhilippineClock.Today();
        IReadOnlyList<ItemSupplierRow> rows = await ServiceGuard.RunAsync(() => _repository.ListItemSuppliersAsync(today, cancellationToken));

        return rows
            .GroupBy(r => r.ItemId)
            .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(r => r.SupplierName).Distinct()));
    }

    // ---------- item and thresholds ----------

    /// <summary>
    /// Creates or edits an item with its thresholds. Catalog fields need manage_settings. Thresholds need configure_thresholds.
    /// Returns the item id.
    /// </summary>
    public async Task<Guid> SaveItemAsync(ItemSaveRequest request, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync("You do not have permission to add or edit items.", [PermissionCodes.ManageSettings]);
        await RequireAnyAsync("You do not have permission to change stock thresholds.", [PermissionCodes.ConfigureThresholds]);

        string name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new ServiceException("Item name is required.");
        }

        if (request.ItemId is null && request.BaseUnitId is null)
        {
            throw new ServiceException("Choose a base unit.");
        }

        if (request.MinimumQty < 0)
        {
            throw new ServiceException("Low Stock Level must be zero or more.");
        }

        if (request.TargetQty < request.MinimumQty)
        {
            throw new ServiceException("Target must be at least the Low Stock Level.");
        }

        if (request.BulkThreshold <= 0)
        {
            throw new ServiceException("Bulk Limit must be greater than zero.");
        }

        string? category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        Guid userId = ParseUserId();

        var clean = request with { Name = name, Category = category };
        return await ServiceGuard.RunAsync(() => _repository.SaveItemAsync(clean, userId, cancellationToken));
    }

    // ---------- adjustments and disposals (requests only) ----------

    /// <summary>Records an adjustment request. It is pending until an approver with adjust_stock decides it.</summary>
    public async Task RequestAdjustmentAsync(AdjustmentRequest request, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync("You do not have permission to request stock adjustments.", [PermissionCodes.RequestAdjustment, PermissionCodes.AdjustStock]);

        if (request.QtyDelta == 0)
        {
            throw new ServiceException("Adjustment quantity cannot be zero.");
        }

        string reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length == 0)
        {
            throw new ServiceException("Give a reason for the adjustment.");
        }

        Guid userId = ParseUserId();
        var clean = request with { Reason = reason };
        await ServiceGuard.RunAsync(async () =>
        {
            await _repository.SaveAdjustmentRequestAsync(clean, userId, cancellationToken);
            return true;
        });
    }

    /// <summary>Records a disposal request for free stock in one batch. Stock changes only after approval.</summary>
    public async Task RequestDisposalAsync(DisposalRequestInput request, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync("You do not have permission to request disposals.", [PermissionCodes.RequestAdjustment]);

        if (request.Qty <= 0)
        {
            throw new ServiceException("Quantity must be greater than zero.");
        }

        string reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length == 0)
        {
            throw new ServiceException("Give a reason for the disposal.");
        }

        Guid userId = ParseUserId();
        DateOnly today = PhilippineClock.Today();
        string? evidence = string.IsNullOrWhiteSpace(request.EvidenceRef) ? null : request.EvidenceRef.Trim();
        var clean = request with { Reason = reason, EvidenceRef = evidence };

        await ServiceGuard.RunAsync(async () =>
        {
            await _repository.SaveDisposalRequestAsync(clean, userId, today, cancellationToken);
            return true;
        });
    }

    // ---------- stocktaking ----------

    public async Task<Guid> StartStocktakingAsync(StocktakingSessionType sessionType, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(StocktakingDenied, [PermissionCodes.CountStock]);
        Guid userId = ParseUserId();

        return await ServiceGuard.RunAsync(() => _repository.CreateStocktakingSessionAsync(sessionType, userId, cancellationToken));
    }

    public async Task JoinStocktakingAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(StocktakingDenied, [PermissionCodes.CountStock]);
        Guid userId = ParseUserId();

        await ServiceGuard.RunAsync(async () =>
        {
            await _repository.JoinStocktakingSessionAsync(sessionId, userId, cancellationToken);
            return true;
        });
    }

    /// <summary>Records the first count of one item. You must have joined the session first (checked in the database).</summary>
    public async Task AddCountAsync(Guid sessionId, Guid itemId, decimal countedQty, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(StocktakingDenied, [PermissionCodes.CountStock]);

        if (countedQty < 0)
        {
            throw new ServiceException("Counted quantity must be zero or more.");
        }

        Guid userId = ParseUserId();

        await ServiceGuard.RunAsync(async () =>
        {
            await _repository.AddCountLineAsync(sessionId, itemId, countedQty, userId, cancellationToken);
            return true;
        });
    }

    public async Task RecordRecountAsync(Guid lineId, decimal recountQty, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(StocktakingDenied, [PermissionCodes.CountStock]);

        if (recountQty < 0)
        {
            throw new ServiceException("Recount quantity must be zero or more.");
        }

        Guid userId = ParseUserId();

        await ServiceGuard.RunAsync(async () =>
        {
            await _repository.RecordRecountAsync(lineId, recountQty, userId, cancellationToken);
            return true;
        });
    }

    public async Task CloseStocktakingAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(StocktakingDenied, [PermissionCodes.CountStock]);

        await ServiceGuard.RunAsync(async () =>
        {
            await _repository.CloseStocktakingSessionAsync(sessionId, cancellationToken);
            return true;
        });
    }

    // ---------- stocktaking reads (batch 34) ----------

    /// <summary>Every stocktaking session, open or closed, newest first. Requires count_stock.</summary>
    public async Task<IReadOnlyList<StocktakingSessionListRow>> GetStocktakingSessionsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(StocktakingDenied, [PermissionCodes.CountStock]);
        return await ServiceGuard.RunAsync(() => _repository.ListSessionsAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<StocktakingParticipantRow>> GetParticipantsAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(StocktakingDenied, [PermissionCodes.CountStock]);
        return await ServiceGuard.RunAsync(() => _repository.ListParticipantsAsync(sessionId, cancellationToken));
    }

    public async Task<IReadOnlyList<CountLineDetailRow>> GetCountLineDetailsAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(StocktakingDenied, [PermissionCodes.CountStock]);
        DateOnly today = PhilippineClock.Today();

        return await ServiceGuard.RunAsync(() => _repository.ListCountLineDetailsAsync(sessionId, today, cancellationToken));
    }

    /// <summary>Full names for user ids. Missing names are absent; the screen shows "Team Member" for them.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> GetProfileNamesAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(StocktakingDenied, [PermissionCodes.CountStock]);
        List<Guid> ids = userIds.ToList();
        return await ServiceGuard.RunAsync(() => _repository.ListProfileNamesAsync(ids, cancellationToken));
    }

    /// <summary>The signed-in user's id, used to tell whether the user has joined a session.</summary>
    public Guid CurrentUserId() => ParseUserId();

    // ---------- stock history ----------

    public async Task<IReadOnlyList<StockHistoryRow>> GetStockHistoryAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListStockHistoryAsync(itemId, cancellationToken));
    }

    // ---------- approvals (adjust_stock) ----------

    private const string ApprovalDenied = "You do not have permission to approve stock requests.";

    public async Task<IReadOnlyList<PendingAdjustmentRow>> GetPendingAdjustmentsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(ApprovalDenied, [PermissionCodes.AdjustStock]);
        return await ServiceGuard.RunAsync(() => _repository.ListPendingAdjustmentsAsync(cancellationToken));
    }

    /// <summary>Every adjustment with its status and type, waiting ones first. The Adjustment Approvals filters use this list.</summary>
    public async Task<IReadOnlyList<PendingAdjustmentRow>> GetAdjustmentsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(ApprovalDenied, [PermissionCodes.AdjustStock]);
        return await ServiceGuard.RunAsync(() => _repository.ListAdjustmentsAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<PendingDisposalRow>> GetPendingDisposalsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(ApprovalDenied, [PermissionCodes.AdjustStock]);
        return await ServiceGuard.RunAsync(() => _repository.ListPendingDisposalsAsync(cancellationToken));
    }

    /// <summary>Approves or rejects a pending adjustment. Approval posts the stock change (checked against free stock).</summary>
    public async Task DecideAdjustmentAsync(Guid adjustmentId, bool approve, string? note, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(ApprovalDenied, [PermissionCodes.AdjustStock]);
        Guid userId = ParseUserId();
        DateOnly today = PhilippineClock.Today();

        await ServiceGuard.RunAsync(async () =>
        {
            await _repository.DecideAdjustmentAsync(adjustmentId, approve, string.IsNullOrWhiteSpace(note) ? null : note.Trim(), userId, today, cancellationToken);
            return true;
        });
    }

    /// <summary>Approves or rejects a pending disposal. Approval records the disposal and re-checks free stock.</summary>
    public async Task DecideDisposalAsync(Guid requestId, bool approve, string? note, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(ApprovalDenied, [PermissionCodes.AdjustStock]);
        Guid userId = ParseUserId();
        DateOnly today = PhilippineClock.Today();
        string? cleanNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        await ServiceGuard.RunAsync(async () =>
        {
            await _repository.DecideDisposalAsync(requestId, approve, cleanNote, userId, today, cancellationToken);
            return true;
        });
    }

    // ---------- reports (view_reports; web components/reports.js) ----------

    private const string ReportsDenied = "You do not have permission to view reports.";
    private static readonly TimeSpan PhilippineOffset = TimeSpan.FromHours(8);

    /// <summary>Totals for the Reports cards: active items, low stock (above zero and at or below the Low Stock Level), and out of stock.</summary>
    public async Task<ReportSummary> GetReportSummaryAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<StockItemRow> items = await GetReportAsync(cancellationToken);
        List<StockItemRow> active = items.Where(i => i.Active).ToList();

        return new ReportSummary(
            active.Count,
            active.Count(i => i.AvailableQty > 0 && i.MinimumQty > 0 && i.AvailableQty <= i.MinimumQty),
            active.Count(i => i.AvailableQty <= 0));
    }

    /// <summary>Writes the Inventory report to a file. Format is "pdf" or "excel". Reads only; nothing changes in the database.</summary>
    public async Task ExportReportAsync(string format, DateOnly from, DateOnly to, string path, string preparedBy, CancellationToken cancellationToken = default)
    {
        if (from > to)
        {
            throw new ServiceException("Check the From and To dates.");
        }

        InventoryReportWriter.Data data = await BuildReportAsync(from, to, preparedBy, cancellationToken);

        if (string.Equals(format, "excel", StringComparison.OrdinalIgnoreCase))
        {
            InventoryReportWriter.WriteExcel(data, path);
        }
        else
        {
            await Task.Run(() => InventoryReportWriter.WritePdf(data, path), cancellationToken);
        }
    }

    private async Task<InventoryReportWriter.Data> BuildReportAsync(DateOnly from, DateOnly to, string preparedBy, CancellationToken cancellationToken)
    {
        await RequireAnyAsync(ReportsDenied, [PermissionCodes.ViewReports]);

        IReadOnlyList<StockItemRow> items = await GetReportAsync(cancellationToken);
        IReadOnlyDictionary<Guid, string> suppliers = await SuppliersOrEmptyAsync(cancellationToken);

        var current = new List<IReadOnlyList<object?>>();
        var low = new List<IReadOnlyList<object?>>();
        var changes = new List<(DateTimeOffset At, IReadOnlyList<object?> Cells)>();

        foreach (StockItemRow item in items)
        {
            string status = ReportStatus(item);
            string supplier = suppliers.TryGetValue(item.ItemId, out string? names) ? names : string.Empty;

            current.Add(new object?[]
            {
                item.ItemCode, item.Name, item.Category ?? string.Empty, item.UnitName,
                item.UsableQty, item.ReservedQty, item.AvailableQty, item.MinimumQty,
                supplier, status, item.Active ? "Yes" : "No",
            });

            if (!item.Active)
            {
                continue;
            }

            if (status != "OK")
            {
                low.Add(new object?[] { item.ItemCode, item.Name, item.UnitName, item.AvailableQty, item.MinimumQty, supplier, status });
            }

            IReadOnlyList<StockHistoryRow> moves = await GetStockHistoryAsync(item.ItemId, cancellationToken);
            foreach (StockHistoryRow move in moves)
            {
                DateOnly day = DateOnly.FromDateTime(move.OccurredAt.ToOffset(PhilippineOffset).DateTime);
                if (day < from || day > to)
                {
                    continue;
                }

                changes.Add((move.OccurredAt, new object?[]
                {
                    PhStamp(move.OccurredAt), item.ItemCode, item.Name, move.Qty, item.UnitName,
                    SourceLabel(move.SourceType), move.BatchNumber ?? "No specific batch", move.ActorName,
                }));
            }
        }

        var sections = new List<InventoryReportWriter.Section>
        {
            new(
                "Current Stock",
                ["Item code", "Name", "Category", "Unit", "Usable Stock", "Reserved", "Available", "Low Stock Level", "Supplier", "Status", "Active"],
                [1f, 2.4f, 1.4f, 0.8f, 1.1f, 1f, 1f, 1.1f, 2f, 1.2f, 0.8f],
                [4, 5, 6, 7],
                current,
                "No items found."),
            new(
                "Low Stock",
                ["Item code", "Name", "Unit", "Available", "Low Stock Level", "Supplier", "Status"],
                [1f, 2.6f, 0.8f, 1.1f, 1.1f, 2f, 1.2f],
                [3, 4],
                low,
                "Nothing is low or out of stock."),
            new(
                "Stock Changes",
                ["Date and Time", "Item code", "Name", "Change", "Unit", "Source", "Batch", "Done By"],
                [1.8f, 1f, 2.2f, 1f, 0.8f, 1.5f, 1.7f, 1.6f],
                [3],
                changes.OrderBy(c => c.At).Select(c => c.Cells).ToList(),
                "No stock changes in this date range."),
        };

        string subtitle = $"Stock changes range: {from.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)} to "
            + $"{to.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}. Only records you are allowed to see are included.";

        // The caller passes the profile name, or the email when no name is on file. Never blank.
        string preparer = string.IsNullOrWhiteSpace(preparedBy) ? "Signed-in user" : preparedBy.Trim();

        return new InventoryReportWriter.Data(PhStamp(DateTimeOffset.UtcNow), preparer, subtitle, sections);
    }

    private async Task<IReadOnlyDictionary<Guid, string>> SuppliersOrEmptyAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await GetItemSuppliersAsync(cancellationToken);
        }
        catch (ServiceException)
        {
            // The report still prints without supplier names when the user cannot read them.
            return new Dictionary<Guid, string>();
        }
    }

    private static string ReportStatus(StockItemRow item)
    {
        if (item.AvailableQty <= 0)
        {
            return "Out of stock";
        }

        return item.MinimumQty > 0 && item.AvailableQty <= item.MinimumQty ? "Low stock" : "OK";
    }

    private static string SourceLabel(string sourceType) => sourceType switch
    {
        "inventory_adjustment" => "Stock Corrections",
        "delivery_line" => "Delivery",
        "requisition_line" => "Customer Order",
        "disposal" => "Disposal",
        "stocktaking" => "Stock Count",
        _ => sourceType,
    };

    private static string PhStamp(DateTimeOffset at) =>
        at.ToOffset(PhilippineOffset).ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture);

    // ---------- helpers ----------

    private const string StocktakingDenied = "You do not have permission to do stocktaking.";

    private async Task RequireAnyAsync(string denyMessage, IReadOnlyList<string> codes)
    {
        if (!await _permissions.HasAnyAsync(codes.ToArray()))
        {
            throw new ServiceException(denyMessage);
        }
    }

    private Guid ParseUserId()
    {
        return Guid.Parse(_permissions.CurrentUserId());
    }
}
