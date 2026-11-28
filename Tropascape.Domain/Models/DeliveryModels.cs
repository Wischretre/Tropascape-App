namespace Tropascape.Domain.Models;

/// <summary>A delivery in the Deliveries list, newest first.</summary>
public sealed record DeliveryRow(
    Guid Id,
    string Code,
    string PoCode,
    string Supplier,
    string Status,
    DateTimeOffset ReceivedAt,
    string ReceivedBy,
    int LineCount,
    int PhotoCount,
    int OpenDiscrepancies);

/// <summary>An order waiting for goods: issued or confirmed, with no delivery still open.</summary>
public sealed record WaitingOrderRow(
    Guid PoId,
    string PoCode,
    string Supplier,
    string Status,
    DateTimeOffset? ExpectedAt,
    int OutstandingLines);

/// <summary>One line of the order, with what is still outstanding and whether this delivery already has it.</summary>
public sealed record PoLineStatus(
    Guid PoLineId,
    Guid ItemId,
    string ItemName,
    string ItemCode,
    string UnitName,
    decimal Ordered,
    decimal Accepted,
    decimal Outstanding,
    bool SavedOnThisDelivery);

/// <summary>A saved line of a delivery: received, accepted, rejected, batch, and what can still be corrected.</summary>
public sealed record DeliveryLineRow(
    Guid Id,
    Guid PoLineId,
    Guid ItemId,
    string ItemName,
    string ItemCode,
    string UnitName,
    decimal Received,
    decimal Accepted,
    decimal Rejected,
    string? BatchNumber,
    DateOnly? ExpiryDate,
    decimal Correctable,
    int OpenDiscrepancies);

/// <summary>A receipt photo of a delivery. HasImage is false for a photo whose bytes are not in the database (for example, one that was never migrated).</summary>
public sealed record ReceiptPhotoRow(Guid Id, string FilePath, Guid UploadedBy, string UploadedByName, DateTimeOffset UploadedAt, bool HasImage);

/// <summary>The stored JPEG bytes of one receipt photo, loaded only when it is viewed.</summary>
public sealed record ReceiptPhotoFile(string FileName, byte[] Bytes);

/// <summary>A correction request on a finalized delivery.</summary>
public sealed record DeliveryCorrectionRow(
    Guid Id,
    Guid DeliveryId,
    string DeliveryCode,
    string Reason,
    string? Decision,
    Guid RequestedBy,
    string RequestedByName,
    DateTimeOffset? DecidedAt);

/// <summary>A discrepancy with its trace to the delivery, order, and item.</summary>
public sealed record DiscrepancyRow(
    Guid Id,
    Guid DeliveryLineId,
    string DeliveryCode,
    string PoCode,
    string ItemName,
    string ItemCode,
    string UnitName,
    string Type,
    decimal Qty,
    string Status,
    string? ResolutionType,
    string? Description,
    Guid? RecordedBy);

/// <summary>Full view of one delivery for the detail dialog.</summary>
public sealed record DeliveryDetail(
    Guid Id,
    string Code,
    string Status,
    Guid PoId,
    string PoCode,
    string Supplier,
    IReadOnlyList<PoLineStatus> PoLines,
    IReadOnlyList<DeliveryLineRow> Lines,
    IReadOnlyList<ReceiptPhotoRow> Photos,
    IReadOnlyList<DeliveryCorrectionRow> Corrections)
{
    public bool IsOpen => Status is "receiving" or "inspection";

    public bool IsFinalized => Status == "finalized";
}
