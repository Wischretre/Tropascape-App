using Tropascape.Data;
using Tropascape.Domain.Models;

namespace Tropascape.Services;

/// <summary>
/// Requisition reads and actions. Every method checks the database permission first, so the UI cannot bypass it.
///
/// Permissions:
///   Screen access:            submit_requisition, approve_requisition, fulfill_requisition, request_requisition_cancel, view_requisitions
///   All Requests (all users): approve_requisition, fulfill_requisition, view_requisitions. Others see only their own.
///   Submit, drafts, revise:   submit_requisition
///   Approve, reject, cancel decisions: approve_requisition
///   Reserve, release, issue, follow-up: fulfill_requisition
///   Request a cancellation:   request_requisition_cancel
///   Close, confirm receipt:   the requester only (checked in the repository, inside the transaction)
///
/// Rules: an approver may decide their own request or cancellation. Such decisions are flagged in the activity log and shown as "(own request)" in the history.
/// Stock changes only through issue and reservation, and every write runs in one transaction.
/// </summary>
public sealed class RequisitionService
{
    public static readonly IReadOnlyList<string> AccessCodes =
    [
        PermissionCodes.SubmitRequisition,
        PermissionCodes.ApproveRequisition,
        PermissionCodes.FulfillRequisition,
        PermissionCodes.RequestRequisitionCancel,
        PermissionCodes.ViewRequisitions,
    ];

    private const string AccessDenied = "Requisitions are not available for your role.";
    private const int NoteLimit = 500;

    private readonly RequisitionRepository _repository;
    private readonly PermissionService _permissions;

    public RequisitionService(RequisitionRepository repository, PermissionService permissions)
    {
        _repository = repository;
        _permissions = permissions;
    }

    /// <summary>The signed-in user's id. Throws when no session is active.</summary>
    public Guid CurrentUserId() => ParseUserId();

    // ---------- reads ----------

    /// <summary>
    /// Request lines. mineOnly returns the signed-in user's own requests. Otherwise every request is returned,
    /// which needs approve_requisition, fulfill_requisition, or view_requisitions.
    /// </summary>
    public async Task<IReadOnlyList<RequisitionLineRow>> GetLinesAsync(bool mineOnly, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        bool seesAll = await SeesAllAsync();

        if (!mineOnly && !seesAll)
        {
            throw new ServiceException("You can only see your own requests.");
        }

        Guid? requester = mineOnly ? ParseUserId() : null;
        return await ServiceGuard.RunAsync(() => _repository.ListLinesAsync(requester, cancellationToken));
    }

    public async Task<IReadOnlyList<RequisitionDraftRow>> GetDraftsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.SubmitRequisition, "You do not have permission to save requisition drafts.");
        Guid me = ParseUserId();
        return await ServiceGuard.RunAsync(() => _repository.ListDraftsAsync(me, cancellationToken));
    }

    public async Task<IReadOnlyList<RequisitionItemOption>> GetItemOptionsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.SubmitRequisition, "You do not have permission to make requests.");
        return await ServiceGuard.RunAsync(() => _repository.ListActiveItemsAsync(cancellationToken));
    }

    /// <summary>
    /// One request, with the actions the signed-in user may take. Returns null when the request does not exist
    /// or the user cannot see it (a requester sees only their own).
    /// </summary>
    public async Task<RequisitionDetail?> GetDetailAsync(Guid requisitionId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);

        Guid me = ParseUserId();
        bool seesAll = await SeesAllAsync();
        RequisitionDetail? raw = await ServiceGuard.RunAsync(() => _repository.GetDetailAsync(requisitionId, cancellationToken));

        if (raw is null)
        {
            return null;
        }

        bool isOwner = raw.RequesterId == me;
        if (!seesAll && !isOwner)
        {
            return null;
        }

        bool canApprove = await _permissions.HasAsync(PermissionCodes.ApproveRequisition);
        bool canFulfill = await _permissions.HasAsync(PermissionCodes.FulfillRequisition);
        bool canSubmit = await _permissions.HasAsync(PermissionCodes.SubmitRequisition);
        bool canCancel = await _permissions.HasAsync(PermissionCodes.RequestRequisitionCancel);

        bool ended = raw.Ended;
        bool cancelled = raw.CancelApproved;
        bool anyIssued = raw.AnyIssued;
        bool anyReserved = raw.Lines.Any(l => l.Reserved > 0);
        bool allRejectedOrApproved = raw.Lines.Count > 0 && raw.Lines.All(l => l.LineStatus is "rejected" or "approved");
        bool canEnd = isOwner && !ended && !cancelled && !anyIssued && !anyReserved && allRejectedOrApproved;

        IReadOnlyList<RequisitionDetailLine> lines = raw.Lines
            .Select(l => l with
            {
                CanApprove = canApprove && l.LineStatus == "pending",
                CanReserve = canFulfill && (l.LineStatus is "approved" or "partially_fulfilled") && l.Reserved == 0 && l.Remaining > 0,
                CanRelease = canFulfill && l.Reserved > 0,
                CanIssue = canFulfill && (l.LineStatus is "approved" or "partially_fulfilled") && l.Remaining > 0,
            })
            .ToList();

        return raw with
        {
            Lines = lines,
            IsOwner = isOwner,
            CanRevise = canEnd && canSubmit && raw.Lines.Count == 1,
            CanClose = canEnd,
            CanRequestCancellation = isOwner
                && canCancel
                && !ended
                && !cancelled
                && !anyIssued
                && raw.OpenCancellationId is null
                && raw.Lines.Any(l => l.LineStatus is "pending" or "approved"),
            CanDecideCancellation = canApprove && raw.OpenCancellationId is not null,
            CanConfirmReceipt = isOwner && raw.Receipts.Any(r => r.ConfirmedAt is null),
        };
    }

    /// <summary>Stock reservations for one request. Empty when the request is not visible to the signed-in user.</summary>
    public async Task<IReadOnlyList<RequisitionReservationRow>> GetReservationsAsync(Guid requisitionId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);

        // The same visibility rule as the details page: a request the user cannot see returns nothing.
        RequisitionDetail? visible = await GetDetailAsync(requisitionId, cancellationToken);
        if (visible is null)
        {
            return Array.Empty<RequisitionReservationRow>();
        }

        return await ServiceGuard.RunAsync(() => _repository.ListReservationsAsync(requisitionId, cancellationToken));
    }

    public async Task<IReadOnlyList<RequisitionCancellationRow>> GetCancellationRequestsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ApproveRequisition, "You do not have permission to decide cancellation requests.");
        return await ServiceGuard.RunAsync(() => _repository.ListCancellationRequestsAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<RequisitionCollectionRow>> GetCollectionsWaitingAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListCollectionsWaitingAsync(cancellationToken));
    }

    // ---------- drafts and submit ----------

    /// <summary>Creates or updates a draft. Returns the draft id.</summary>
    public async Task<Guid> SaveDraftAsync(Guid? draftId, Guid itemId, decimal qty, string? notes, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.SubmitRequisition, "You do not have permission to save requisition drafts.");
        ValidateItemAndQuantity(itemId, qty);
        string? clean = CleanNotes(notes);
        Guid me = ParseUserId();

        return await ServiceGuard.RunAsync(() => _repository.SaveDraftAsync(me, draftId, itemId, qty, clean, cancellationToken));
    }

    public async Task DiscardDraftAsync(Guid draftId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.SubmitRequisition, "You do not have permission to change drafts.");
        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.DiscardDraftAsync(me, draftId, cancellationToken));
    }

    /// <summary>
    /// Submits an item as a request. Below the bulk threshold it is approved automatically; otherwise it waits for approval.
    /// Pass a draft id to submit a saved draft (it is marked submitted in the same transaction).
    /// </summary>
    public async Task<RequisitionSubmitResult> SubmitAsync(Guid itemId, decimal qty, string? notes, Guid? draftId = null, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.SubmitRequisition, "You do not have permission to submit requisitions.");
        ValidateItemAndQuantity(itemId, qty);
        string? clean = CleanNotes(notes);
        Guid me = ParseUserId();

        return await ServiceGuard.RunAsync(() => _repository.SubmitAsync(me, itemId, qty, clean, draftId, cancellationToken));
    }

    // ---------- approve ----------

    public async Task DecideLineAsync(Guid lineId, bool approve, string? comment, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ApproveRequisition, "You do not have permission to approve requisitions.");
        string? clean = CleanNotes(comment);
        Guid me = ParseUserId();

        await ServiceGuard.RunAsync(() => _repository.DecideLineAsync(me, lineId, approve, clean, cancellationToken));
    }

    // ---------- stock ----------

    public async Task ReserveAsync(Guid lineId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.FulfillRequisition, "You do not have permission to reserve stock.");
        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.ReserveAsync(me, lineId, cancellationToken));
    }

    public async Task ReleaseAsync(Guid lineId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.FulfillRequisition, "You do not have permission to release stock.");
        await ServiceGuard.RunAsync(() => _repository.ReleaseAsync(lineId, cancellationToken));
    }

    public async Task IssueAsync(Guid lineId, decimal qty, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.FulfillRequisition, "You do not have permission to issue requisitions.");

        if (qty <= 0)
        {
            throw new ServiceException("Quantity must be greater than zero.");
        }

        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.IssueAsync(me, lineId, qty, cancellationToken));
    }

    // ---------- requester ----------

    /// <summary>Ends a rejected or stock-short request and creates a draft to resubmit. Returns the draft id.</summary>
    public async Task<Guid> ReviseAsync(Guid requisitionId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.SubmitRequisition, "You do not have permission to submit requisitions.");
        Guid me = ParseUserId();
        return await ServiceGuard.RunAsync(() => _repository.ReviseAsync(me, requisitionId, cancellationToken));
    }

    public async Task CloseAsync(Guid requisitionId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.CloseAsync(me, requisitionId, cancellationToken));
    }

    public async Task RequestCancellationAsync(Guid requisitionId, string reason, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.RequestRequisitionCancel, "You do not have permission to ask for a cancellation.");

        string text = reason?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            throw new ServiceException("Give a reason for the cancellation request.");
        }

        if (text.Length > NoteLimit)
        {
            throw new ServiceException($"The reason is limited to {NoteLimit} characters.");
        }

        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.RequestCancellationAsync(me, requisitionId, text, cancellationToken));
    }

    // ---------- cancellation decision ----------

    public async Task DecideCancellationAsync(Guid cancellationId, bool approve, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ApproveRequisition, "You do not have permission to decide cancellation requests.");
        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.DecideCancellationAsync(me, cancellationId, approve, cancellationToken));
    }

    // ---------- collection ----------

    /// <summary>The requester confirms collection. Returns the IS/AR code when the request is complete, otherwise null.</summary>
    public async Task<string?> ConfirmReceiptAsync(Guid requisitionId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        Guid me = ParseUserId();
        return await ServiceGuard.RunAsync(() => _repository.ConfirmReceiptAsync(me, requisitionId, cancellationToken));
    }

    public async Task RecordFollowUpAsync(Guid requisitionId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.FulfillRequisition, "You do not have permission to record follow-ups.");
        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.RecordFollowUpAsync(me, requisitionId, cancellationToken));
    }

    // ---------- helpers ----------

    private async Task<bool> SeesAllAsync()
    {
        return await _permissions.HasAnyAsync(
            PermissionCodes.ApproveRequisition,
            PermissionCodes.FulfillRequisition,
            PermissionCodes.ViewRequisitions);
    }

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

    private static void ValidateItemAndQuantity(Guid itemId, decimal qty)
    {
        if (itemId == Guid.Empty)
        {
            throw new ServiceException("Choose an item.");
        }

        if (qty <= 0)
        {
            throw new ServiceException("Quantity must be greater than zero.");
        }
    }

    private static string? CleanNotes(string? notes)
    {
        string? text = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();

        if (text is not null && text.Length > NoteLimit)
        {
            throw new ServiceException($"Notes are limited to {NoteLimit} characters.");
        }

        return text;
    }

    private Guid ParseUserId()
    {
        return Guid.Parse(_permissions.CurrentUserId());
    }
}
