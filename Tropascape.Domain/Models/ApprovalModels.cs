namespace Tropascape.Domain.Models;

// Approval queue rows for stock adjustments and disposal requests (approved by adjust_stock).

/// <summary>
/// A stock adjustment. Status is pending, approved, or rejected. AdjustmentType is manual_adjustment, delivery_correction,
/// written_off, or stock_count. QtyDelta is signed: positive adds stock, negative removes it.
/// </summary>
public sealed record PendingAdjustmentRow(
    Guid Id,
    Guid ItemId,
    Guid? BatchId,
    string ItemName,
    string ItemCode,
    string UnitName,
    string? BatchNumber,
    decimal QtyDelta,
    string Reason,
    string RequesterName,
    string Status,
    string AdjustmentType);

/// <summary>A disposal request waiting for an approver.</summary>
public sealed record PendingDisposalRow(
    Guid Id,
    Guid ItemId,
    Guid BatchId,
    string ItemName,
    string ItemCode,
    string UnitName,
    string BatchNumber,
    decimal Qty,
    string Reason,
    string? EvidenceRef,
    string RequesterName,
    DateTimeOffset RequestedAt);
