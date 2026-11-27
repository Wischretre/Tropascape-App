using Tropascape.Data;
using Tropascape.Domain.Models;

namespace Tropascape.Services;

/// <summary>
/// Purchasing reads and actions. Every method checks the database permission first.
///
/// Permissions (from the web migrations):
///   Screen access:             issue_po, review_invoice, manage_suppliers, submit_repf
///   Draft list:                issue_po or review_invoice
///   Edit, approve, close short, decide changes, pending change list: review_invoice
///   Discard a draft:           review_invoice or issue_po
///   Create draft orders, confirm supplier, request a change, apply an amendment: issue_po
///   Submit a Restock Form:     submit_repf
///   Suppliers (create, edit):  manage_suppliers
///   Supplier prices (set, stop): manage_suppliers or issue_po
///
/// Rules: an offer counts only while it is current (migration 067). Approval needs an expected date and a supplier
/// that offers every item (migration 071). The order email is queued in email_outbox; sending is part of Module 4.
/// </summary>
public sealed class PurchasingService
{
    public static readonly IReadOnlyList<string> AccessCodes =
    [
        PermissionCodes.IssuePo,
        PermissionCodes.ReviewInvoice,
        PermissionCodes.ManageSuppliers,
        PermissionCodes.SubmitRepf,
    ];

    private const string AccessDenied = "You do not have permission to open Purchasing.";
    private const int ReasonLimit = 500;

    private readonly PurchasingRepository _repository;
    private readonly PermissionService _permissions;

    public PurchasingService(PurchasingRepository repository, PermissionService permissions)
    {
        _repository = repository;
        _permissions = permissions;
    }

    // ---------- reads ----------

    public async Task<IReadOnlyList<PurchaseOrderRow>> GetOrdersAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListOrdersAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<DraftOrderRow>> GetDraftsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync("You do not have permission to view draft orders.", [PermissionCodes.IssuePo, PermissionCodes.ReviewInvoice]);
        return await ServiceGuard.RunAsync(() => _repository.ListDraftsAsync(cancellationToken));
    }

    public async Task<PurchaseOrderDetail?> GetOrderDetailAsync(Guid poId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.GetOrderDetailAsync(poId, cancellationToken));
    }

    public async Task<IReadOnlyList<SupplierRow>> GetSuppliersAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListSuppliersAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<SupplierOfferRow>> GetSupplierOffersAsync(Guid supplierId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync("You do not have permission to view supplier prices.", [PermissionCodes.ManageSuppliers, PermissionCodes.IssuePo]);
        return await ServiceGuard.RunAsync(() => _repository.ListSupplierOffersAsync(supplierId, PhilippineClock.Today(), cancellationToken));
    }

    public async Task<IReadOnlyList<PurchasingItemOption>> GetItemsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListActiveItemsAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<SupplierScore>> GetScoresAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ScoreSuppliersAsync(itemId, PhilippineClock.Today(), cancellationToken));
    }

    /// <summary>Suppliers that currently offer every item in the list. Used by the draft editor and approval.</summary>
    public async Task<IReadOnlyList<SupplierOption>> GetEligibleSuppliersAsync(IReadOnlyList<Guid> itemIds, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ReviewInvoice, "You do not have permission to choose suppliers for orders.");
        return await ServiceGuard.RunAsync(() => _repository.ListEligibleSuppliersAsync(itemIds, PhilippineClock.Today(), cancellationToken));
    }

    public async Task<IReadOnlyList<RestockFormRow>> GetRestockFormsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListRestockFormsAsync(cancellationToken));
    }

    public async Task<RestockFormDetail?> GetRestockFormAsync(Guid formId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.GetRestockFormAsync(formId, cancellationToken));
    }

    public async Task<IReadOnlyList<PendingChangeRow>> GetPendingChangesAsync(CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ReviewInvoice, "You do not have permission to decide purchase order changes.");
        return await ServiceGuard.RunAsync(() => _repository.ListPendingChangesAsync(cancellationToken));
    }

    // ---------- suppliers ----------

    public async Task<Guid> CreateSupplierAsync(string name, string? contactPerson, string? phone, string? email, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageSuppliers, "You do not have permission to add suppliers.");
        ValidateSupplier(name, email);
        return await ServiceGuard.RunAsync(() => _repository.CreateSupplierAsync(name.Trim(), contactPerson, phone, email, cancellationToken));
    }

    public async Task UpdateSupplierAsync(Guid supplierId, string name, string? contactPerson, string? phone, string? email, bool active, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageSuppliers, "You do not have permission to change suppliers.");
        ValidateSupplier(name, email);
        await ServiceGuard.RunAsync(() => _repository.UpdateSupplierAsync(supplierId, name.Trim(), contactPerson, phone, email, active, cancellationToken));
    }

    public async Task SetSupplierPriceAsync(Guid supplierId, Guid itemId, decimal price, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync("You do not have permission to change supplier prices.", [PermissionCodes.ManageSuppliers, PermissionCodes.IssuePo]);

        if (price <= 0)
        {
            throw new ServiceException("Price must be greater than zero.");
        }

        await ServiceGuard.RunAsync(() => _repository.SetSupplierPriceAsync(supplierId, itemId, price, PhilippineClock.Today(), cancellationToken));
    }

    public async Task StopSupplierItemAsync(Guid supplierId, Guid itemId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync("You do not have permission to change what a supplier sells.", [PermissionCodes.ManageSuppliers, PermissionCodes.IssuePo]);
        await ServiceGuard.RunAsync(() => _repository.StopSupplierItemAsync(supplierId, itemId, PhilippineClock.Today(), cancellationToken));
    }

    // ---------- Restock Forms ----------

    /// <summary>
    /// Submits a Restock Form. Draft orders are created at once when the submitter can issue orders and every item is priced.
    /// </summary>
    public async Task<RestockSubmitResult> SubmitRestockFormAsync(IReadOnlyList<(Guid ItemId, decimal Qty)> lines, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.SubmitRepf, "You do not have permission to submit Restock Forms.");

        if (lines.Count == 0)
        {
            throw new ServiceException("Add at least one item.");
        }

        Guid me = ParseUserId();
        bool canIssue = await _permissions.HasAsync(PermissionCodes.IssuePo);

        return await ServiceGuard.RunAsync(() => _repository.SubmitRestockFormAsync(me, lines, canIssue, PhilippineClock.Today(), cancellationToken));
    }

    /// <summary>Creates draft orders from a submitted Restock Form, one per best-scored supplier.</summary>
    public async Task<int> CreateDraftOrdersAsync(Guid formId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.IssuePo, "You do not have permission to create purchase orders.");
        Guid me = ParseUserId();
        return await ServiceGuard.RunAsync(() => _repository.CreateDraftOrdersAsync(me, formId, false, PhilippineClock.Today(), cancellationToken));
    }

    public async Task CloseFormShortAsync(Guid formId, string note, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ReviewInvoice, "You do not have permission to close a Restock Form.");

        string text = note?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            throw new ServiceException("Give a note explaining why the form is closed short.");
        }

        if (text.Length > ReasonLimit)
        {
            throw new ServiceException($"The note is limited to {ReasonLimit} characters.");
        }

        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.CloseFormShortAsync(me, formId, text, cancellationToken));
    }

    /// <summary>Open purchase order lines an item can be allocated to (issued orders only; web listOpenPoLinesForItem).</summary>
    public async Task<IReadOnlyList<RestockPoLineOption>> GetOpenPoLinesForItemAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.IssuePo, "You do not have permission to allocate Restock Form lines.");
        return await ServiceGuard.RunAsync(() => _repository.ListOpenPoLinesForItemAsync(itemId, cancellationToken));
    }

    /// <summary>Allocates part or all of a Restock Form line to an issued purchase order line (web allocate_repf_line).</summary>
    public async Task AllocateRestockLineAsync(Guid lineId, Guid poLineId, decimal qty, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.IssuePo, "You do not have permission to allocate Restock Form lines.");

        if (qty <= 0)
        {
            throw new ServiceException("Enter an amount greater than zero.");
        }

        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.AllocateRestockLineAsync(me, lineId, poLineId, qty, cancellationToken));
    }

    // ---------- draft orders ----------

    /// <summary>Saves a draft. The expected date is required before approval, so it is required here too.</summary>
    public async Task UpdateDraftAsync(
        Guid poId,
        Guid supplierId,
        IReadOnlyList<(Guid LineId, decimal Qty, decimal Price)> lines,
        bool urgent,
        DateOnly? expected,
        string? location,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ReviewInvoice, "You do not have permission to edit purchase orders.");

        if (expected is null)
        {
            throw new ServiceException("Choose the expected delivery date. Approval needs it.");
        }

        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.UpdateDraftAsync(
            me, poId, supplierId, lines, urgent, expected.Value, location, notes, PhilippineClock.Today(), cancellationToken));
    }

    /// <summary>Approves a draft and issues it. Pass a supplier to pick another one (its own prices apply).</summary>
    public async Task<OrderApprovalResult> ApproveDraftAsync(Guid poId, Guid? pickedSupplierId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ReviewInvoice, "You do not have permission to approve purchase orders.");
        Guid me = ParseUserId();
        return await ServiceGuard.RunAsync(() => _repository.ApproveDraftAsync(me, poId, pickedSupplierId, PhilippineClock.Today(), cancellationToken));
    }

    public async Task DiscardDraftAsync(Guid poId, string reason, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync("You do not have permission to discard purchase orders.", [PermissionCodes.ReviewInvoice, PermissionCodes.IssuePo]);

        string text = reason?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            throw new ServiceException("Give a reason for discarding this draft.");
        }

        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.DiscardDraftAsync(me, poId, text, cancellationToken));
    }

    // ---------- issued orders ----------

    public async Task RecordSupplierConfirmationAsync(Guid poId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.IssuePo, "You do not have permission to record supplier confirmations.");
        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.RecordSupplierConfirmationAsync(me, poId, cancellationToken));
    }

    /// <summary>
    /// Asks Finance for a change. details needs at least one of expected date, location, or notes.
    /// cancellation is only allowed before goods are delivered.
    /// </summary>
    public async Task RequestChangeAsync(
        Guid poId,
        string changeType,
        string reason,
        DateOnly? expected = null,
        string? location = null,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.IssuePo, "You do not have permission to request purchase order changes.");

        if (changeType is not ("amendment" or "cancellation" or "details"))
        {
            throw new ServiceException("Choose a valid change type.");
        }

        string text = reason?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            throw new ServiceException("A reason is required.");
        }

        if (text.Length > ReasonLimit)
        {
            throw new ServiceException($"The reason is limited to {ReasonLimit} characters.");
        }

        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.RequestChangeAsync(me, poId, changeType, text, expected, location, notes, cancellationToken));
    }

    public async Task DecideChangeAsync(Guid requestId, bool approve, string? note, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ReviewInvoice, "You do not have permission to decide purchase order changes.");
        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.DecideChangeAsync(me, requestId, approve, note, PhilippineClock.Today(), cancellationToken));
    }

    public async Task ApplyAmendmentAsync(Guid requestId, IReadOnlyList<(Guid LineId, decimal Qty, decimal Price)> lines, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.IssuePo, "You do not have permission to change purchase orders.");
        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.ApplyAmendmentAsync(me, requestId, lines, cancellationToken));
    }

    // ---------- helpers ----------

    private async Task RequireAsync(string code, string denyMessage)
    {
        if (!await _permissions.HasAsync(code))
        {
            throw new ServiceException(denyMessage);
        }
    }

    private async Task RequireAnyAsync(string denyMessage, IReadOnlyList<string> codes)
    {
        if (!await _permissions.HasAnyAsync(codes.ToArray()))
        {
            throw new ServiceException(denyMessage);
        }
    }

    private static void ValidateSupplier(string name, string? email)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ServiceException("Enter the supplier name.");
        }

        if (!string.IsNullOrWhiteSpace(email) && !System.Text.RegularExpressions.Regex.IsMatch(email.Trim(), @"^[^\s@]+@[^\s@]+\.[^\s@]+$"))
        {
            throw new ServiceException("Enter a valid email address, or leave the field empty.");
        }
    }

    private Guid ParseUserId()
    {
        return Guid.Parse(_permissions.CurrentUserId());
    }
}
