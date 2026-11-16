namespace Tropascape.Domain.Models;

// Read-only shapes returned by the services to the WinForms screens.
// Quantities are in base units (see UnitOfMeasure). Records hold data only; no database or framework code.

/// <summary>Which inventory items a list shows.</summary>
public enum InventoryListFilter { Active, Inactive, All }

/// <summary>Stock state of one item, derived from its available quantity and minimum threshold.</summary>
public enum StockLevel { Available, LowStock, OutOfStock }

public sealed record DashboardKpis(
    int TotalItems,
    int LowStockItems,
    int PendingRequisitions,
    int PendingPurchaseOrders,
    int OngoingDeliveries);

public sealed record LowStockAlert(
    string ItemCode,
    string ItemName,
    string UnitName,
    decimal AvailableQty,
    decimal MinimumQty)
{
    public StockLevel Level => AvailableQty <= 0 ? StockLevel.OutOfStock : StockLevel.LowStock;
}

public sealed record RecentRequisition(
    string RequisitionCode,
    string RequesterName,
    DateTimeOffset? SubmittedAt,
    int ItemCount,
    string Status);

public sealed record DeliveryOverviewRow(
    string DeliveryCode,
    string PoCode,
    string SupplierName,
    DeliveryStatus Status,
    DateTimeOffset ReceivedAt);

public sealed record ActivityRow(
    string ActorName,
    string Action,
    string EntityType,
    DateTimeOffset OccurredAt);

public sealed record DashboardSnapshot(
    DashboardKpis Kpis,
    IReadOnlyList<LowStockAlert> LowStockAlerts,
    IReadOnlyList<RecentRequisition> RecentRequisitions,
    IReadOnlyList<DeliveryOverviewRow> Deliveries,
    IReadOnlyList<ActivityRow> Activities);

public sealed record InventoryKpis(
    int TotalItems,
    int AvailableItems,
    int LowStockItems,
    int OutOfStockItems);

public sealed record StockItemRow(
    Guid ItemId,
    string ItemCode,
    string Name,
    string? Category,
    string UnitName,
    decimal UsableQty,
    decimal ReservedQty,
    decimal AvailableQty,
    decimal MinimumQty,
    bool Active)
{
    /// <summary>
    /// Out of stock when nothing is available. Low stock when something is available but below the minimum.
    /// The minimum is ignored when it is zero (no threshold set).
    /// </summary>
    public StockLevel Level =>
        AvailableQty <= 0 ? StockLevel.OutOfStock
        : MinimumQty > 0 && AvailableQty < MinimumQty ? StockLevel.LowStock
        : StockLevel.Available;
}

public sealed record BatchStockRow(
    Guid BatchId,
    string BatchNumber,
    DateOnly? ExpiryDate,
    string Status,
    decimal QtyOnHand,
    decimal ReservedQty,
    bool Usable);
