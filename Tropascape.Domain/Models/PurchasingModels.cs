namespace Tropascape.Domain.Models;

/// <summary>A purchase order in the Purchase Orders list (any status, newest first).</summary>
public sealed record PurchaseOrderRow(
    Guid Id,
    string Code,
    string Supplier,
    string Status,
    DateTimeOffset? IssuedAt,
    DateTimeOffset? ExpectedAt,
    bool IsUrgent,
    int LineCount,
    decimal Total,
    string RestockForms);

/// <summary>A saved draft order that Finance can edit, approve, or discard.</summary>
public sealed record DraftOrderRow(
    Guid Id,
    string Code,
    Guid SupplierId,
    string Supplier,
    bool IsUrgent,
    DateTimeOffset? ExpectedAt,
    string? DeliveryLocation,
    string? DeliveryNotes,
    string RestockForms,
    IReadOnlyList<DraftLineRow> Lines);

/// <summary>One line of a draft: the quantity and unit price Finance can change before approval.</summary>
public sealed record DraftLineRow(
    Guid Id,
    Guid ItemId,
    string ItemName,
    string ItemCode,
    string UnitName,
    decimal Qty,
    decimal Price);

/// <summary>One line of an issued order, read-only.</summary>
public sealed record OrderLineRow(
    Guid Id,
    string ItemName,
    string ItemCode,
    string UnitName,
    decimal Qty,
    decimal Price,
    string Status);

/// <summary>An entry in an order's event log.</summary>
public sealed record OrderEventRow(DateTimeOffset At, string Event, string Who, string? Detail);

/// <summary>A change request on an order (amendment, cancellation, or details).</summary>
public sealed record OrderChangeRow(
    Guid Id,
    string Type,
    string Reason,
    DateTimeOffset RequestedAt,
    string Decision,
    string? DecisionNote,
    DateOnly? ProposedExpected,
    string? ProposedLocation,
    string? ProposedNotes,
    bool Applied);

/// <summary>Full view of one order: header, lines, events, and change requests.</summary>
public sealed record PurchaseOrderDetail(
    Guid Id,
    string Code,
    string Status,
    Guid SupplierId,
    string Supplier,
    string? SupplierEmail,
    DateTimeOffset? IssuedAt,
    DateTimeOffset? ExpectedAt,
    string? DeliveryLocation,
    string? DeliveryNotes,
    IReadOnlyList<OrderLineRow> Lines,
    IReadOnlyList<OrderEventRow> Events,
    IReadOnlyList<OrderChangeRow> Changes);

/// <summary>A supplier record for the Suppliers screen.</summary>
public sealed record SupplierRow(
    Guid Id,
    string Code,
    string Name,
    string? ContactPerson,
    string? PhoneNumber,
    string? Email,
    bool Active);

/// <summary>A supplier's current offer for one item.</summary>
public sealed record SupplierOfferRow(
    Guid ItemId,
    string ItemName,
    string ItemCode,
    string UnitName,
    decimal Price,
    DateOnly EffectiveFrom);

/// <summary>A supplier that can be picked for an order (offers every item on it).</summary>
public sealed record SupplierOption(Guid Id, string Code, string Name);

/// <summary>Score of one supplier for one item. The lowest price scores 100; rank 1 is the default.</summary>
public sealed record SupplierScore(Guid SupplierId, string Name, decimal Price, decimal Score, int Rank);

/// <summary>An active item for pricing and Restock Forms.</summary>
public sealed record PurchasingItemOption(Guid Id, string Name, string ItemCode, string UnitName);

/// <summary>A Restock Form in the list.</summary>
public sealed record RestockFormRow(Guid Id, string Code, string Status, DateTimeOffset? SubmittedAt, int LineCount);

/// <summary>
/// One line of a Restock Form. Allocated is the sum of its purchase order allocations (web getRepF).
/// Remaining is what is still to allocate. ItemId is the item the line asks for.
/// </summary>
public sealed record RestockFormLineRow(Guid Id, string ItemName, string ItemCode, string UnitName, decimal Requested, string Status, decimal Allocated = 0, Guid ItemId = default)
{
    public decimal Remaining => System.Math.Max(Requested - Allocated, 0m);
}

/// <summary>An issued purchase order line that a Restock Form line can be allocated to (web listOpenPoLinesForItem).</summary>
public sealed record RestockPoLineOption(Guid Id, string PoCode, decimal OrderedQty);

/// <summary>A Restock Form with its lines.</summary>
public sealed record RestockFormDetail(Guid Id, string Code, string Status, IReadOnlyList<RestockFormLineRow> Lines);

/// <summary>A change request waiting for a Finance decision.</summary>
public sealed record PendingChangeRow(Guid Id, Guid PurchaseOrderId, string PoCode, string Type, string Reason, DateTimeOffset RequestedAt);

/// <summary>Result of approving a draft: the order code, the supplier used, and whether an order email was queued.</summary>
public sealed record OrderApprovalResult(string Code, string Supplier, bool EmailQueued);

/// <summary>Result of submitting a Restock Form: its code, and how many draft orders were created at once.</summary>
public sealed record RestockSubmitResult(Guid FormId, string Code, int DraftOrdersCreated, string? Note);
