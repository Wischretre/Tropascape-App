namespace Tropascape.Domain.Models;

/// <summary>One requisition line in the Weekly Summary (waiting for approval, or submitted in the last 7 days).</summary>
public sealed record WeeklyRequisitionLine(
    string Code,
    string Requester,
    string Item,
    decimal Qty,
    string Unit,
    string Status,
    DateTimeOffset? SubmittedAt);

/// <summary>One open purchase order in the Weekly Summary, with its items as text and its total value.</summary>
public sealed record WeeklyOrder(
    string PoCode,
    string Supplier,
    string Status,
    bool Urgent,
    bool Issued,
    DateTimeOffset? IssuedAt,
    DateTimeOffset? PromisedAt,
    string Items,
    decimal Total);

/// <summary>One delivery in the Weekly Summary.</summary>
public sealed record WeeklyDelivery(
    string Code,
    string PoCode,
    string Supplier,
    string Status,
    DateTimeOffset? ReceivedAt,
    string ReceivedBy);

/// <summary>One open discrepancy in the Weekly Summary.</summary>
public sealed record WeeklyDiscrepancy(
    string DeliveryCode,
    string PoCode,
    string Item,
    string Type,
    decimal Qty,
    string Unit,
    string Description);

/// <summary>One low or out-of-stock item in the Weekly Summary.</summary>
public sealed record WeeklyStockLine(
    string Item,
    string ItemCode,
    string Category,
    decimal Available,
    decimal Minimum,
    string Unit,
    string Suppliers,
    bool Out);

/// <summary>Everything the Weekly Summary PDF lists, read in one pass (web Dashboard.js downloadWeeklySummary).</summary>
public sealed record WeeklySummaryData(
    IReadOnlyList<WeeklyStockLine> Stock,
    IReadOnlyList<WeeklyRequisitionLine> PendingRequisitions,
    IReadOnlyList<WeeklyRequisitionLine> RecentRequisitions,
    IReadOnlyList<WeeklyOrder> OpenOrders,
    IReadOnlyList<WeeklyDelivery> DeliveriesInProgress,
    IReadOnlyList<WeeklyDelivery> DeliveriesCompleted,
    IReadOnlyList<WeeklyDiscrepancy> OpenDiscrepancies);
