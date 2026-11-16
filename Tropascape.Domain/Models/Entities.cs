namespace Tropascape.Domain.Models;

// One record per table in SchemaAndSeed.sql (migrations 001 to 076).
// Columns are PascalCase versions of the SQL names. Timestamps are DateTimeOffset (DATETIMEOFFSET).
// Nullable SQL columns are nullable C# types. Status columns use the enums in Enums.cs.
// Records are data shapes only; no database or framework code lives here.

// ---- Identity and roles (001, 006, 032, 039) ----

public sealed record Profile(Guid Id, string FullName, string Email, string? PasswordHash, string AccountStatus, DateTimeOffset CreatedAt, DateTimeOffset? DeactivatedAt);

public sealed record Role(Guid Id, string RoleCode, string RoleName, bool Active);

public sealed record Permission(Guid Id, string PermissionCode, string? Description);

public sealed record UserRole(Guid UserId, Guid RoleId, Guid? AssignedBy, DateTimeOffset AssignedAt, DateTimeOffset? RevokedAt);

public sealed record RolePermission(Guid RoleId, Guid PermissionId);

// ---- Logs, notifications, files, settings (006) ----

public sealed record ActivityLog(Guid Id, Guid? ActorId, string Action, string EntityType, Guid? EntityId, DateTimeOffset OccurredAt, string? Metadata);

public sealed record SecurityLog(Guid Id, Guid? ActorId, string EventType, DateTimeOffset OccurredAt, string? Context);

public sealed record Notification(Guid Id, Guid RecipientId, string NotificationType, string? SourceType, Guid? SourceId, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt, string Status);

public sealed record NotificationEvent(Guid Id, Guid NotificationId, string EventType, DateTimeOffset OccurredAt, string? Metadata);

public sealed record Attachment(Guid Id, string StorageKey, string FileName, string? MimeType, long? SizeBytes, Guid? UploadedBy, DateTimeOffset UploadedAt, string SourceType, Guid? SourceId);

public sealed record RecordArchiveEvent(Guid Id, string EntityType, Guid EntityId, ArchiveAction Action, Guid? ActorId, DateTimeOffset OccurredAt, string? Reason);

public sealed record SystemSetting(string Key, string Value, Guid? UpdatedBy, DateTimeOffset UpdatedAt);

// ---- Catalog and inventory (002, 003, 021, 049, 063) ----

public sealed record UnitOfMeasure(Guid Id, string UnitCode, string DisplayName, string Dimension);

public sealed record InventoryItem(Guid Id, string ItemCode, string Name, string? Category, Guid BaseUnitId, bool Active);

public sealed record ItemUnit(Guid Id, Guid ItemId, Guid UnitId, decimal ConversionToBase);

public sealed record InventoryThreshold(Guid ItemId, decimal MinimumQtyBase, decimal TargetQtyBase, decimal? BulkThresholdBase, Guid? UpdatedBy, DateTimeOffset UpdatedAt);

public sealed record Supplier(Guid Id, string SupplierCode, string Name, string? Contacts, bool Active, string? ContactPerson, string? PhoneNumber, string? Email);

public sealed record SupplierItem(Guid Id, Guid SupplierId, Guid ItemId, string? SupplierItemCode, decimal? QuotedPrice, string Currency, DateOnly? EffectiveFrom, DateOnly? EffectiveTo);

public sealed record InventoryBatch(Guid Id, Guid ItemId, string BatchNumber, DateTimeOffset ReceivedAt, DateOnly? ExpiryDate, string Status);

public sealed record InventoryMovement(Guid Id, Guid ItemId, Guid? BatchId, MovementType MovementType, decimal QtyBase, DateTimeOffset OccurredAt, string SourceType, Guid? SourceId, Guid? ActorId);

public sealed record StocktakingSession(Guid Id, StocktakingSessionType SessionType, DateTimeOffset StartedAt, DateTimeOffset? ClosedAt, Guid? CreatedBy, string Status);

public sealed record StocktakingLine(Guid Id, Guid SessionId, Guid ItemId, decimal? CountedQtyBase, Guid? CountedBy, decimal? RecountQtyBase, Guid? RecountedBy);

public sealed record StocktakingParticipant(Guid SessionId, Guid UserId, DateTimeOffset JoinedAt);

public sealed record InventoryAdjustment(Guid Id, Guid ItemId, Guid? BatchId, decimal QtyDeltaBase, string Reason, Guid? RequestedBy, Guid? ApprovedBy, AdjustmentStatus Status, AdjustmentType AdjustmentType);

public sealed record Disposal(Guid Id, Guid BatchId, decimal QtyBase, string Reason, Guid? AuthorizedBy, Guid? DisposedBy, DateTimeOffset DisposedAt, string? EvidenceRef);

public sealed record DisposalRequest(Guid Id, Guid ItemId, Guid BatchId, decimal QtyBase, string Reason, string? EvidenceRef, DisposalRequestStatus Status, Guid RequestedBy, DateTimeOffset RequestedAt, Guid? DecidedBy, DateTimeOffset? DecidedAt, string? DecisionNote, Guid? DisposalId);

// ---- Requisitions (004, 027, 030, 048, 056, 075) ----

public sealed record Requisition(Guid Id, string RequisitionCode, Guid RequesterId, string Status, DateTimeOffset? SubmittedAt, DateTimeOffset CreatedAt, RequisitionPurpose? Purpose, string? Remarks);

public sealed record RequisitionLine(Guid Id, Guid RequisitionId, Guid ItemId, decimal RequestedQtyBase, decimal FulfilledQtyBase, string Status);

public sealed record RequisitionApproval(Guid Id, Guid RequisitionLineId, DecisionType Decision, Guid? ApproverId, DateTimeOffset DecidedAt, string? Comment);

public sealed record RequisitionFulfillment(Guid Id, Guid RequisitionLineId, decimal QtyBase, Guid? FulfilledBy, DateTimeOffset FulfilledAt, DateTimeOffset? ReceiptConfirmedAt);

public sealed record RequisitionCancellation(Guid Id, Guid RequisitionId, Guid? RequestedBy, string Reason, Guid? DecidedBy, DecisionType? Decision, DateTimeOffset? DecidedAt);

public sealed record StockReservation(Guid Id, Guid RequisitionLineId, Guid ItemId, Guid? BatchId, decimal QtyBase, string Status, DateTimeOffset CreatedAt, DateTimeOffset? ReleasedAt);

public sealed record RequisitionDraft(Guid Id, Guid RequesterId, Guid ItemId, decimal QtyBase, RequisitionPurpose? Purpose, string? Remarks, string Status, Guid? SubmittedRequisitionId, DateTimeOffset UpdatedAt);

public sealed record RequisitionIsar(Guid Id, string IsarCode, Guid RequisitionId, Guid SignedBy, DateTimeOffset SignedAt, DateTimeOffset CreatedAt);

// ---- Restock Form, purchase orders, deliveries (005, 031, 034, 038, 041, 050, 051, 053, 064, 071, 076) ----

public sealed record ReplenishmentForm(Guid Id, string RepfCode, Guid CreatedBy, RepfStatus Status, DateTimeOffset? SubmittedAt, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt, bool ClosedShort, string? ClosedNote);

public sealed record ReplenishmentLine(Guid Id, Guid RepfId, Guid ItemId, decimal RequestedQtyBase, RepfLineStatus Status);

public sealed record ReplenishmentRevision(Guid Id, Guid RepfId, int RevisionNo, Guid? RequestedBy, Guid? DecisionBy, string? BeforeAfterRef, string Status, DateTimeOffset OccurredAt);

public sealed record ReplenishmentPoAllocation(Guid Id, Guid ReplenishmentLineId, Guid PoLineId, decimal AllocatedQtyBase);

public sealed record PurchaseOrder(Guid Id, string PoCode, Guid SupplierId, PurchaseOrderStatus Status, DateTimeOffset? IssuedAt, DateTimeOffset? PromisedAt, Guid? CreatedBy, bool IsUrgent, string DeliveryLocation, string? DeliveryNotes, string? Notes);

public sealed record PurchaseOrderLine(Guid Id, Guid PoId, Guid ItemId, decimal OrderedQtyBase, decimal? UnitPrice, string Currency, string Status, Guid? RepfLineId);

public sealed record PurchaseOrderEvent(Guid Id, Guid PoId, string EventType, Guid? ActorId, DateTimeOffset OccurredAt, string? DetailsRef);

public sealed record PurchaseOrderChangeRequest(Guid Id, Guid PoId, ChangeType ChangeType, string Reason, Guid RequestedBy, DateTimeOffset RequestedAt, ChangeDecision Decision, Guid? DecidedBy, DateTimeOffset? DecidedAt, string? DecisionNote, DateTimeOffset? AppliedAt, DateOnly? ProposedExpected, string? ProposedLocation, string? ProposedNotes);

public sealed record Delivery(Guid Id, string DeliveryCode, Guid PoId, Guid? ReceivedBy, DateTimeOffset ReceivedAt, DeliveryStatus Status, DateTimeOffset? FinalizedAt, Guid? FinalizedBy);

public sealed record DeliveryLine(Guid Id, Guid DeliveryId, Guid PoLineId, Guid ItemId, decimal QtyReceivedBase, decimal QtyAcceptedBase, decimal QtyRejectedBase, Guid? BatchId);

public sealed record DeliveryInspection(Guid Id, Guid DeliveryLineId, string ConditionText, Guid? InspectedBy, DateTimeOffset InspectedAt, string? Notes);

public sealed record DeliveryDiscrepancy(Guid Id, Guid DeliveryLineId, DiscrepancyType DiscrepancyType, decimal QtyBase, DiscrepancyStatus Status, string? Description, DateTimeOffset? ResolvedAt, ResolutionType? ResolutionType, Guid? ResolvedBy, Guid? RedeliveryPoId);

public sealed record SupplierReturn(Guid Id, Guid DiscrepancyId, decimal QtyBase, string Status, DateTimeOffset? ScheduledAt, DateTimeOffset? ReturnedAt, string? EvidenceRef);

public sealed record SupplierCredit(Guid Id, Guid DiscrepancyId, string CreditType, decimal Amount, string Currency, string? Reference, string Status);

public sealed record DeliveryCorrection(Guid Id, Guid DeliveryId, Guid? RequestedBy, string Reason, Guid? DecisionBy, DecisionType? Decision, DateTimeOffset? DecidedAt, Guid? ResultingAdjustmentId);

public sealed record DeliveryCorrectionLine(Guid Id, Guid CorrectionId, Guid DeliveryLineId, Guid ItemId, Guid? BatchId, decimal QtyBase, Guid? AdjustmentId);

public sealed record DeliveryReceiptPhoto(Guid Id, Guid DeliveryId, string FilePath, Guid UploadedBy, DateTimeOffset UploadedAt, DateTimeOffset? SentAt);

// ---- Email queue (053, 058, 064, 072, 075) ----

public sealed record EmailOutboxItem(Guid Id, Guid? PoId, EmailKind Kind, string ToEmail, string Subject, string Body, EmailStatus Status, int Attempts, string? LastError, DateTimeOffset CreatedAt, DateTimeOffset? SentAt, Guid? DeliveryId, Guid? RequisitionIsarId);
