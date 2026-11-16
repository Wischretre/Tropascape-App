namespace Tropascape.Domain.Models;

/// <summary>
/// The 29 permission codes seeded in TropascapeDb (migration 007, plus 033 request_adjustment).
/// The database enforces these through role_permissions. The UI uses them only to show or hide menu items.
/// </summary>
public static class PermissionCodes
{
    // Accounts and settings (CEO)
    public const string ManageAccounts = "manage_accounts";
    public const string ManageRoles = "manage_roles";
    public const string ManageSettings = "manage_settings";

    // Requisition
    public const string SubmitRequisition = "submit_requisition";
    public const string ApproveRequisition = "approve_requisition";
    public const string FulfillRequisition = "fulfill_requisition";
    public const string RequestRequisitionCancel = "request_requisition_cancel";

    // Inventory
    public const string ReceiveStock = "receive_stock";
    public const string IssueStock = "issue_stock";
    public const string AdjustStock = "adjust_stock";
    public const string RequestAdjustment = "request_adjustment";
    public const string CountStock = "count_stock";
    public const string DisposeStock = "dispose_stock";
    public const string ConfigureThresholds = "configure_thresholds";
    public const string ArchiveRecord = "archive_record";
    public const string RestoreRecord = "restore_record";

    // Restock Form (RepF)
    public const string SubmitRepf = "submit_repf";
    public const string ReviewRepf = "review_repf";

    // Purchasing
    public const string ManageSuppliers = "manage_suppliers";
    public const string IssuePo = "issue_po";

    // Delivery
    public const string ReceiveDelivery = "receive_delivery";
    public const string InspectDelivery = "inspect_delivery";
    public const string FinalizeDelivery = "finalize_delivery";
    public const string ResolveDiscrepancy = "resolve_discrepancy";
    public const string CorrectDelivery = "correct_delivery";
    public const string ApproveCorrection = "approve_correction";

    // Finance and reports
    public const string ReviewInvoice = "review_invoice";
    public const string ViewReports = "view_reports";
    public const string ExportReports = "export_reports";
    public const string ViewRequisitions = "view_requisitions";

    /// <summary>Every permission code, in one list, for bulk checks. Matches the database seed exactly.</summary>
    public static readonly IReadOnlyList<string> All =
    [
        ManageAccounts,
        ManageRoles,
        ManageSettings,
        SubmitRequisition,
        ApproveRequisition,
        FulfillRequisition,
        RequestRequisitionCancel,
        ReceiveStock,
        IssueStock,
        AdjustStock,
        RequestAdjustment,
        CountStock,
        DisposeStock,
        ConfigureThresholds,
        ArchiveRecord,
        RestoreRecord,
        SubmitRepf,
        ReviewRepf,
        ManageSuppliers,
        IssuePo,
        ReceiveDelivery,
        InspectDelivery,
        FinalizeDelivery,
        ResolveDiscrepancy,
        CorrectDelivery,
        ApproveCorrection,
        ReviewInvoice,
        ViewReports,
        ExportReports,
        ViewRequisitions,
    ];
}
