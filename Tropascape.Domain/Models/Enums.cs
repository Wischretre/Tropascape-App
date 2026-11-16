namespace Tropascape.Domain.Models;

// Enum values match the text stored in SQL Server (see SchemaAndSeed.sql CHECK constraints).
// Store them as the text name with a converter in Tropascape.Data; the enum names below are the C# side.

public enum MovementType { Receipt, Issue, Return, Adjustment, Disposal, Correction }

public enum AdjustmentType { ManualAdjustment, DeliveryCorrection, WrittenOff, StockCount }

public enum AdjustmentStatus { Pending, Approved, Rejected }

public enum DiscrepancyType { Shortage, Damage, Substitution, Other }

public enum DiscrepancyStatus { Open, Resolved }

public enum ResolutionType { CreditedBySupplier, RedeliveryNeeded, AcceptedAsIs, WrittenOff }

public enum PurchaseOrderStatus { Draft, Issued, SupplierConfirmed, PartiallyDelivered, Closed, Cancelled }

public enum DeliveryStatus { Receiving, Inspection, Finalized }

public enum RepfStatus { Draft, Submitted, Ordered, Completed, Cancelled }

public enum RepfLineStatus { Pending, Allocated, Received, Cancelled }

public enum RequisitionPurpose { Operations, SalesService, Marketing, Events, Other }

public enum ChangeType { Amendment, Cancellation, Details }

public enum ChangeDecision { Pending, Approved, Rejected }

public enum DecisionType { Approved, Rejected }

public enum DisposalRequestStatus { Pending, Approved, Rejected }

public enum EmailKind { Order, Reminder, Update, Finalize, RequisitionIsar }

public enum EmailStatus { Pending, Sending, Sent, Failed }

public enum ArchiveAction { Archive, Restore }

public enum StocktakingSessionType { Weekly, SpotCheck, Recount }
