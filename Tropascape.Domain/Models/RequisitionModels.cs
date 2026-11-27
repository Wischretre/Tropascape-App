namespace Tropascape.Domain.Models;

/// <summary>One requisition line as shown in the request tables (All Requests and My Requests).</summary>
public sealed record RequisitionLineRow(
    Guid LineId,
    Guid RequisitionId,
    string Code,
    Guid RequesterId,
    string Requester,
    DateTimeOffset? SubmittedAt,
    string ItemName,
    string ItemCode,
    string UnitName,
    decimal Requested,
    decimal Fulfilled,
    string StateLabel,
    bool IsBulk,
    string LineStatus);

/// <summary>A saved draft that is not a request until it is submitted.</summary>
public sealed record RequisitionDraftRow(
    Guid Id,
    Guid ItemId,
    string ItemName,
    string ItemCode,
    string UnitName,
    decimal Qty,
    string? Notes,
    DateTimeOffset UpdatedAt);

/// <summary>An active item a requester can choose. Read here so requesters never need inventory access.</summary>
public sealed record RequisitionItemOption(Guid Id, string Name, string ItemCode, string UnitName);

/// <summary>Result of a submit: the new request code and whether it was approved automatically or is waiting.</summary>
public sealed record RequisitionSubmitResult(Guid RequisitionId, string Code, string Status);

/// <summary>
/// One line of a request. Actions are set by RequisitionService from the signed-in user's permissions and the line state.
/// </summary>
public sealed record RequisitionDetailLine(
    Guid LineId,
    Guid ItemId,
    string ItemName,
    string ItemCode,
    string UnitName,
    string LineStatus,
    string StateLabel,
    decimal Requested,
    decimal Fulfilled,
    decimal Reserved)
{
    public decimal Remaining => Requested - Fulfilled;

    public bool CanApprove { get; init; }

    public bool CanReserve { get; init; }

    public bool CanRelease { get; init; }

    public bool CanIssue { get; init; }
}

/// <summary>One entry in a request's history (submitted, approved, issued, confirmed, cancellation, follow-up).</summary>
public sealed record RequisitionHistoryEntry(DateTimeOffset? At, string Event, string Who);

/// <summary>Goods issued on a request. ConfirmedAt is null until the requester confirms collection.</summary>
public sealed record RequisitionReceiptRow(
    Guid FulfillmentId,
    string ItemName,
    string UnitName,
    decimal Qty,
    DateTimeOffset IssuedAt,
    DateTimeOffset? ConfirmedAt);

/// <summary>
/// Full view of one request. The repository fills the data; RequisitionService sets the Can* and Is* flags for the signed-in user.
/// </summary>
public sealed record RequisitionDetail(
    Guid Id,
    string Code,
    Guid RequesterId,
    string Requester,
    string Status,
    DateTimeOffset? SubmittedAt,
    string? Notes,
    IReadOnlyList<RequisitionDetailLine> Lines,
    IReadOnlyList<RequisitionReceiptRow> Receipts,
    IReadOnlyList<RequisitionHistoryEntry> History)
{
    // Set by the repository
    public bool CancelApproved { get; init; }

    public Guid? OpenCancellationId { get; init; }

    public Guid? OpenCancellationRequesterId { get; init; }

    public string? OpenCancellationReason { get; init; }

    // Set by the service for the signed-in user
    public bool IsOwner { get; init; }

    public bool CanRevise { get; init; }

    public bool CanClose { get; init; }

    public bool CanRequestCancellation { get; init; }

    public bool CanDecideCancellation { get; init; }

    public bool CanConfirmReceipt { get; init; }

    public bool Ended => Status is "revised" or "canceled";

    public bool AnyIssued => Lines.Any(l => l.Fulfilled > 0);
}

/// <summary>A cancellation request waiting for an approver (or decided).</summary>
public sealed record RequisitionCancellationRow(
    Guid Id,
    Guid RequisitionId,
    string Code,
    string Reason,
    Guid RequestedBy,
    string RequestedByName);

/// <summary>A stock reservation held for one requisition line (web Reserved Batches). Expiry is null when the stock has no batch.</summary>
public sealed record RequisitionReservationRow(Guid LineId, string BatchNumber, decimal Qty, DateOnly? Expiry, string Status);

/// <summary>A request with goods issued but not yet confirmed as collected.</summary>
public sealed record RequisitionCollectionRow(
    Guid RequisitionId,
    string Code,
    Guid RequesterId,
    string Requester,
    DateTimeOffset IssuedAt);
