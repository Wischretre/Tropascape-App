using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Tropascape.Data.Queries;
using Tropascape.Domain.Models;

namespace Tropascape.Data;

/// <summary>
/// Requisition reads and transactional writes against TropascapeDb.
/// Each write mirrors one trusted function from the web migrations (016, 027, 030, 056, 057, 066, 075)
/// and runs in one transaction: if any check fails, nothing is saved.
/// Stock is taken from batches first (earliest expiry first), then from stock with no batch (migration 066).
/// </summary>
public sealed class RequisitionRepository
{
    private const string LoadError = "Could not load requisitions. Try again.";
    private const string SaveError = "Could not save. Try again.";

    // Test mailbox from migration 075, kept so the flow matches the web app. Replace before deployment.
    private const string IsarMailbox = "inocj696@gmail.com";

    private const string CancelSql = """
        SELECT c.id, c.reason, c.decision, c.requested_by, ISNULL(rp.full_name, N'Not recorded'),
               ISNULL(dp.full_name, N''), c.decided_at
        FROM dbo.requisition_cancellations c
        LEFT JOIN dbo.profiles rp ON rp.id = c.requested_by
        LEFT JOIN dbo.profiles dp ON dp.id = c.decided_by
        WHERE c.requisition_id = @id
        ORDER BY c.id;
        """;

    private readonly string _connectionString;

    public RequisitionRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    private sealed record RequisitionHeader(
        Guid Id,
        string Code,
        Guid RequesterId,
        string Requester,
        string Status,
        DateTimeOffset? SubmittedAt,
        string? Notes);

    private sealed record CancelRow(
        Guid Id,
        string Reason,
        string? Decision,
        Guid? RequestedBy,
        string RequestedByName,
        string DecidedByName,
        DateTimeOffset? DecidedAt);

    private sealed record RawLine(
        Guid Id,
        Guid ItemId,
        string ItemName,
        string ItemCode,
        string UnitName,
        string Status,
        decimal Requested,
        decimal Fulfilled,
        decimal Reserved);

    private sealed record RawApproval(DateTimeOffset? At, string Decision, string? Comment, string Who, bool SelfApproved);

    private sealed record RawFulfillment(
        Guid Id,
        string ItemName,
        string UnitName,
        decimal Qty,
        DateTimeOffset IssuedAt,
        DateTimeOffset? ConfirmedAt,
        string IssuedBy);

    private sealed record LineStock(Guid ItemId, string Status, decimal Requested, decimal Fulfilled, Guid RequisitionId);

    // ---------- reads ----------

    /// <summary>Request lines, newest first. A null requester returns every request (the caller checks the permission).</summary>
    public Task<IReadOnlyList<RequisitionLineRow>> ListLinesAsync(Guid? requesterId, CancellationToken ct = default)
    {
        const string sql = """
            SELECT l.id, r.id, r.requisition_code, r.requester_id, ISNULL(p.full_name, N'Not recorded'),
                   r.submitted_at, i.name, i.item_code, un.unit_code,
                   l.requested_qty_base, l.fulfilled_qty_base, l.status, r.status,
                   CASE WHEN EXISTS (SELECT 1 FROM dbo.stock_reservations sr
                                     WHERE sr.requisition_line_id = l.id AND sr.status = N'active') THEN 1 ELSE 0 END,
                   CASE WHEN l.status = N'pending'
                          OR EXISTS (SELECT 1 FROM dbo.requisition_approvals a
                                     WHERE a.requisition_line_id = l.id AND a.decision = N'approved' AND a.approver_id IS NOT NULL)
                        THEN 1 ELSE 0 END,
                   CASE WHEN EXISTS (SELECT 1 FROM dbo.requisition_cancellations c
                                     WHERE c.requisition_id = r.id AND c.decision = N'approved') THEN 1 ELSE 0 END
            FROM dbo.requisition_lines l
            JOIN dbo.requisitions r ON r.id = l.requisition_id
            JOIN dbo.inventory_items i ON i.id = l.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            LEFT JOIN dbo.profiles p ON p.id = r.requester_id
            WHERE (@requesterId IS NULL OR r.requester_id = @requesterId)
            ORDER BY r.submitted_at DESC, l.id DESC;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            p => p.Add("@requesterId", SqlDbType.UniqueIdentifier).Value = (object?)requesterId ?? DBNull.Value,
            r =>
            {
                string lineStatus = r.GetString(11);
                bool reserved = r.GetInt32(13) == 1;
                bool bulk = r.GetInt32(14) == 1;
                bool cancelled = r.GetInt32(15) == 1 && lineStatus == "rejected";

                return new RequisitionLineRow(
                    r.GetGuid(0),
                    r.GetGuid(1),
                    r.GetString(2),
                    r.GetGuid(3),
                    r.GetString(4),
                    r.IsDBNull(5) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(5),
                    r.GetString(6),
                    r.GetString(7),
                    r.GetString(8),
                    r.GetDecimal(9),
                    r.GetDecimal(10),
                    StateLabel(lineStatus, reserved, r.GetString(12), cancelled),
                    bulk,
                    lineStatus);
            },
            LoadError,
            ct);
    }

    /// <summary>Stock reservations held for one request, with batch number and expiry (web Reserved Batches).</summary>
    public Task<IReadOnlyList<RequisitionReservationRow>> ListReservationsAsync(Guid requisitionId, CancellationToken ct = default)
    {
        const string sql = """
            SELECT sr.requisition_line_id, b.batch_number, sr.qty_base, b.expiry_date, sr.status
            FROM dbo.stock_reservations sr
            JOIN dbo.requisition_lines l ON l.id = sr.requisition_line_id
            LEFT JOIN dbo.inventory_batches b ON b.id = sr.batch_id
            WHERE l.requisition_id = @id
            ORDER BY b.expiry_date, b.batch_number;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = requisitionId,
            r =>
            {
                // expiry_date may come back as a DATE or a DATETIMEOFFSET; both map to a calendar date
                object value = r.GetValue(3);
                DateOnly? expiry = value switch
                {
                    DateTime d => DateOnly.FromDateTime(d),
                    DateTimeOffset o => DateOnly.FromDateTime(o.DateTime),
                    _ => null,
                };

                return new RequisitionReservationRow(
                    r.GetGuid(0),
                    r.IsDBNull(1) ? "—" : r.GetString(1),
                    r.GetDecimal(2),
                    expiry,
                    r.GetString(4));
            },
            LoadError,
            ct);
    }

    /// <summary>Drafts that belong to the user and are not yet submitted or discarded.</summary>
    public Task<IReadOnlyList<RequisitionDraftRow>> ListDraftsAsync(Guid userId, CancellationToken ct = default)
    {
        const string sql = """
            SELECT d.id, d.item_id, i.name, i.item_code, un.unit_code, d.qty_base, d.remarks, d.updated_at
            FROM dbo.requisition_drafts d
            JOIN dbo.inventory_items i ON i.id = d.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            WHERE d.requester_id = @userId AND d.status = N'draft'
            ORDER BY d.updated_at DESC;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            p => p.Add("@userId", SqlDbType.UniqueIdentifier).Value = userId,
            r => new RequisitionDraftRow(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetDecimal(5),
                r.IsDBNull(6) ? null : r.GetString(6),
                r.GetFieldValue<DateTimeOffset>(7)),
            LoadError,
            ct);
    }

    /// <summary>Active items a requester can choose.</summary>
    public Task<IReadOnlyList<RequisitionItemOption>> ListActiveItemsAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT i.id, i.name, i.item_code, un.unit_code
            FROM dbo.inventory_items i
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            WHERE i.active = 1
            ORDER BY i.name;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            null,
            r => new RequisitionItemOption(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3)),
            LoadError,
            ct);
    }

    /// <summary>One request with its lines, receipts, and history. Null when the request does not exist.</summary>
    public async Task<RequisitionDetail?> GetDetailAsync(Guid requisitionId, CancellationToken ct = default)
    {
        const string headerSql = """
            SELECT r.id, r.requisition_code, r.requester_id, ISNULL(p.full_name, N'Not recorded'),
                   r.status, r.submitted_at, r.remarks
            FROM dbo.requisitions r
            LEFT JOIN dbo.profiles p ON p.id = r.requester_id
            WHERE r.id = @id;
            """;

        IReadOnlyList<RequisitionHeader> headers = await SqlQuery.ListAsync(
            _connectionString,
            headerSql,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = requisitionId,
            r => new RequisitionHeader(
                r.GetGuid(0),
                r.GetString(1),
                r.GetGuid(2),
                r.GetString(3),
                r.GetString(4),
                r.IsDBNull(5) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(5),
                r.IsDBNull(6) ? null : r.GetString(6)),
            LoadError,
            ct);

        if (headers.Count == 0)
        {
            return null;
        }

        RequisitionHeader h = headers[0];

        IReadOnlyList<CancelRow> cancels = await SqlQuery.ListAsync(
            _connectionString,
            CancelSql,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = requisitionId,
            r => new CancelRow(
                r.GetGuid(0),
                r.GetString(1),
                r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? (Guid?)null : r.GetGuid(3),
                r.GetString(4),
                r.GetString(5),
                r.IsDBNull(6) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(6)),
            LoadError,
            ct);

        bool cancelApproved = cancels.Any(c => c.Decision == "approved");
        CancelRow? open = cancels.FirstOrDefault(c => c.Decision is null);

        IReadOnlyList<RawLine> rawLines = await SqlQuery.ListAsync(
            _connectionString,
            RawLinesSql,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = requisitionId,
            r => new RawLine(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetDecimal(6),
                r.GetDecimal(7),
                r.GetDecimal(8)),
            LoadError,
            ct);

        IReadOnlyList<RawApproval> approvals = await SqlQuery.ListAsync(
            _connectionString,
            ApprovalsSql,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = requisitionId,
            r => new RawApproval(
                r.IsDBNull(0) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(0),
                r.GetString(1),
                r.IsDBNull(2) ? null : r.GetString(2),
                r.GetString(3),
                r.GetInt32(4) == 1),
            LoadError,
            ct);

        IReadOnlyList<RawFulfillment> fulfillments = await SqlQuery.ListAsync(
            _connectionString,
            FulfillmentsSql,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = requisitionId,
            r => new RawFulfillment(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.GetDecimal(3),
                r.GetFieldValue<DateTimeOffset>(4),
                r.IsDBNull(5) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(5),
                r.GetString(6)),
            LoadError,
            ct);

        IReadOnlyList<DateTimeOffset> followUps = await SqlQuery.ListAsync(
            _connectionString,
            FollowUpsSql,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = requisitionId,
            r => r.GetFieldValue<DateTimeOffset>(0),
            LoadError,
            ct);

        var lines = rawLines.Select(l => new RequisitionDetailLine(
            l.Id,
            l.ItemId,
            l.ItemName,
            l.ItemCode,
            l.UnitName,
            l.Status,
            StateLabel(l.Status, l.Reserved > 0, h.Status, cancelApproved && l.Status == "rejected"),
            l.Requested,
            l.Fulfilled,
            l.Reserved)).ToList();

        var receipts = fulfillments
            .Select(f => new RequisitionReceiptRow(f.Id, f.ItemName, f.UnitName, f.Qty, f.IssuedAt, f.ConfirmedAt))
            .ToList();

        var history = new List<RequisitionHistoryEntry>
        {
            new(h.SubmittedAt, "Submitted", h.Requester),
        };

        history.AddRange(approvals.Select(a => new RequisitionHistoryEntry(
            a.At,
            (a.Decision == "approved" ? "Approved" : "Rejected") + (a.SelfApproved ? " (own request)" : string.Empty) + (string.IsNullOrWhiteSpace(a.Comment) ? string.Empty : $" · {a.Comment}"),
            a.Who)));

        foreach (RawFulfillment f in fulfillments)
        {
            history.Add(new RequisitionHistoryEntry(f.IssuedAt, $"Issued {Num(f.Qty)} {f.UnitName} of {f.ItemName}", f.IssuedBy));

            if (f.ConfirmedAt is { } confirmed)
            {
                history.Add(new RequisitionHistoryEntry(confirmed, $"Collection confirmed · {Num(f.Qty)} {f.UnitName} of {f.ItemName}", h.Requester));
            }
        }

        foreach (CancelRow c in cancels)
        {
            history.Add(new RequisitionHistoryEntry(null, $"Cancellation requested · {c.Reason}", c.RequestedByName));

            if (c.Decision is not null && c.DecidedAt is { } decidedAt)
            {
                history.Add(new RequisitionHistoryEntry(decidedAt, $"Cancellation {(c.Decision == "approved" ? "approved" : "rejected")}", c.DecidedByName));
            }
        }

        history.AddRange(followUps.Select(at => new RequisitionHistoryEntry(at, "Collection follow-up recorded", "Staff")));

        return new RequisitionDetail(
            h.Id,
            h.Code,
            h.RequesterId,
            h.Requester,
            h.Status,
            h.SubmittedAt,
            h.Notes,
            lines,
            receipts,
            history.OrderByDescending(e => e.At ?? DateTimeOffset.MinValue).ToList())
        {
            CancelApproved = cancelApproved,
            OpenCancellationId = open?.Id,
            OpenCancellationRequesterId = open?.RequestedBy,
            OpenCancellationReason = open?.Reason,
        };
    }

    /// <summary>Cancellation requests that no approver has decided yet, newest first.</summary>
    public Task<IReadOnlyList<RequisitionCancellationRow>> ListCancellationRequestsAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT c.id, c.requisition_id, r.requisition_code, c.reason, c.requested_by, ISNULL(p.full_name, N'Not recorded')
            FROM dbo.requisition_cancellations c
            JOIN dbo.requisitions r ON r.id = c.requisition_id
            LEFT JOIN dbo.profiles p ON p.id = c.requested_by
            WHERE c.decision IS NULL
            ORDER BY r.submitted_at DESC;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            null,
            r => new RequisitionCancellationRow(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetString(2),
                r.GetString(3),
                r.IsDBNull(4) ? Guid.Empty : r.GetGuid(4),
                r.GetString(5)),
            LoadError,
            ct);
    }

    /// <summary>Requests with issued goods that are not yet confirmed as collected. Oldest issue first.</summary>
    public Task<IReadOnlyList<RequisitionCollectionRow>> ListCollectionsWaitingAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT r.id, r.requisition_code, r.requester_id, ISNULL(p.full_name, N'Not recorded'), MIN(f.fulfilled_at)
            FROM dbo.requisition_fulfillments f
            JOIN dbo.requisition_lines l ON l.id = f.requisition_line_id
            JOIN dbo.requisitions r ON r.id = l.requisition_id
            LEFT JOIN dbo.profiles p ON p.id = r.requester_id
            WHERE f.receipt_confirmed_at IS NULL
            GROUP BY r.id, r.requisition_code, r.requester_id, p.full_name
            ORDER BY MIN(f.fulfilled_at) DESC;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            null,
            r => new RequisitionCollectionRow(
                r.GetGuid(0),
                r.GetString(1),
                r.GetGuid(2),
                r.GetString(3),
                r.GetFieldValue<DateTimeOffset>(4)),
            LoadError,
            ct);
    }

    private const string RawLinesSql = """
        SELECT l.id, l.item_id, i.name, i.item_code, un.unit_code, l.status,
               l.requested_qty_base, l.fulfilled_qty_base,
               ISNULL((SELECT SUM(sr.qty_base) FROM dbo.stock_reservations sr
                       WHERE sr.requisition_line_id = l.id AND sr.status = N'active'), 0)
        FROM dbo.requisition_lines l
        JOIN dbo.inventory_items i ON i.id = l.item_id
        JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
        WHERE l.requisition_id = @id
        ORDER BY i.name, l.id;
        """;

    private const string ApprovalsSql = """
        SELECT a.decided_at, a.decision, a.comment,
               CASE WHEN a.approver_id IS NULL THEN N'Automatic' ELSE ISNULL(p.full_name, N'Not recorded') END,
               CASE WHEN a.approver_id = r.requester_id THEN 1 ELSE 0 END
        FROM dbo.requisition_approvals a
        JOIN dbo.requisition_lines l ON l.id = a.requisition_line_id
        JOIN dbo.requisitions r ON r.id = l.requisition_id
        LEFT JOIN dbo.profiles p ON p.id = a.approver_id
        WHERE l.requisition_id = @id
        ORDER BY a.decided_at;
        """;

    private const string FulfillmentsSql = """
        SELECT f.id, i.name, un.unit_code, f.qty_base, f.fulfilled_at, f.receipt_confirmed_at,
               ISNULL(p.full_name, N'Not recorded')
        FROM dbo.requisition_fulfillments f
        JOIN dbo.requisition_lines l ON l.id = f.requisition_line_id
        JOIN dbo.inventory_items i ON i.id = l.item_id
        JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
        LEFT JOIN dbo.profiles p ON p.id = f.fulfilled_by
        WHERE l.requisition_id = @id
        ORDER BY f.fulfilled_at;
        """;

    private const string FollowUpsSql = """
        SELECT a.occurred_at
        FROM dbo.activity_logs a
        WHERE a.entity_id = @id AND a.action = N'collection_follow_up'
        ORDER BY a.occurred_at;
        """;

    // ---------- drafts ----------

    /// <summary>Creates a draft, or updates one the user owns. Returns the draft id.</summary>
    public Task<Guid> SaveDraftAsync(Guid userId, Guid? draftId, Guid itemId, decimal qty, string? notes, CancellationToken ct = default)
    {
        return WriteAsync(async (connection, transaction) =>
        {
            await RequireActiveItemAsync(connection, transaction, itemId, ct);

            string? remarks = Clean(notes);

            if (draftId is not { } existing)
            {
                Guid id = Guid.NewGuid();

                await using SqlCommand insert = Cmd(connection, transaction, """
                    INSERT INTO dbo.requisition_drafts (id, requester_id, item_id, qty_base, remarks, status, updated_at)
                    VALUES (@id, @userId, @itemId, @qty, @remarks, N'draft', SYSDATETIMEOFFSET());
                    """);
                insert.Parameters.AddWithValue("@id", id);
                insert.Parameters.AddWithValue("@userId", userId);
                insert.Parameters.AddWithValue("@itemId", itemId);
                AddDecimal(insert.Parameters, "@qty", qty);
                insert.Parameters.AddWithValue("@remarks", (object?)remarks ?? DBNull.Value);
                await insert.ExecuteNonQueryAsync(ct);

                return id;
            }

            await using SqlCommand update = Cmd(connection, transaction, """
                UPDATE dbo.requisition_drafts
                SET item_id = @itemId, qty_base = @qty, remarks = @remarks, updated_at = SYSDATETIMEOFFSET()
                WHERE id = @id AND requester_id = @userId AND status = N'draft';
                """);
            update.Parameters.AddWithValue("@itemId", itemId);
            AddDecimal(update.Parameters, "@qty", qty);
            update.Parameters.AddWithValue("@remarks", (object?)remarks ?? DBNull.Value);
            update.Parameters.AddWithValue("@id", existing);
            update.Parameters.AddWithValue("@userId", userId);

            if (await update.ExecuteNonQueryAsync(ct) == 0)
            {
                throw new DataAccessException("This draft no longer exists. Check the Drafts tab.");
            }

            return existing;
        }, ct);
    }

    /// <summary>Marks a draft as discarded. Nothing is deleted.</summary>
    public Task<bool> DiscardDraftAsync(Guid userId, Guid draftId, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            await using SqlCommand command = Cmd(connection, transaction, """
                UPDATE dbo.requisition_drafts
                SET status = N'discarded', updated_at = SYSDATETIMEOFFSET()
                WHERE id = @id AND requester_id = @userId AND status = N'draft';
                """);
            command.Parameters.AddWithValue("@id", draftId);
            command.Parameters.AddWithValue("@userId", userId);

            if (await command.ExecuteNonQueryAsync(ct) == 0)
            {
                throw new DataAccessException("This draft no longer exists. Check the Drafts tab.");
            }

            return true;
        }, ct);
    }

    // ---------- submit ----------

    /// <summary>
    /// Submits one item as a request (migration 016). Below the bulk threshold it is approved automatically;
    /// at or above it, it waits for approval. A draft, when given, is marked submitted in the same transaction.
    /// </summary>
    public Task<RequisitionSubmitResult> SubmitAsync(Guid userId, Guid itemId, decimal qty, string? notes, Guid? draftId, CancellationToken ct = default)
    {
        return WriteAsync(async (connection, transaction) =>
        {
            await RequireActiveItemAsync(connection, transaction, itemId, ct);

            decimal? bulk = await ScalarNullableDecimalAsync(connection, transaction,
                "SELECT bulk_threshold_base FROM dbo.inventory_thresholds WHERE item_id = @itemId;",
                p => p.AddWithValue("@itemId", itemId),
                ct);

            string status = bulk is { } threshold && qty >= threshold ? "pending" : "approved";
            DateTimeOffset now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
            Guid requisitionId = Guid.NewGuid();
            Guid lineId = Guid.NewGuid();
            string code = "REQ-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + requisitionId.ToString("N")[..4];

            await using (SqlCommand insertRequest = Cmd(connection, transaction, """
                INSERT INTO dbo.requisitions (id, requisition_code, requester_id, status, submitted_at, remarks)
                VALUES (@id, @code, @userId, N'submitted', @now, @remarks);
                """))
            {
                insertRequest.Parameters.AddWithValue("@id", requisitionId);
                insertRequest.Parameters.AddWithValue("@code", code);
                insertRequest.Parameters.AddWithValue("@userId", userId);
                insertRequest.Parameters.AddWithValue("@now", now);
                insertRequest.Parameters.AddWithValue("@remarks", (object?)Clean(notes) ?? DBNull.Value);
                await insertRequest.ExecuteNonQueryAsync(ct);
            }

            await using (SqlCommand insertLine = Cmd(connection, transaction, """
                INSERT INTO dbo.requisition_lines (id, requisition_id, item_id, requested_qty_base, fulfilled_qty_base, status)
                VALUES (@id, @requisitionId, @itemId, @qty, 0, @status);
                """))
            {
                insertLine.Parameters.AddWithValue("@id", lineId);
                insertLine.Parameters.AddWithValue("@requisitionId", requisitionId);
                insertLine.Parameters.AddWithValue("@itemId", itemId);
                AddDecimal(insertLine.Parameters, "@qty", qty);
                insertLine.Parameters.AddWithValue("@status", status);
                await insertLine.ExecuteNonQueryAsync(ct);
            }

            if (status == "approved")
            {
                // Automatic approvals are recorded with no approver
                await using SqlCommand auto = Cmd(connection, transaction, """
                    INSERT INTO dbo.requisition_approvals (id, requisition_line_id, decision, approver_id, comment)
                    VALUES (@id, @lineId, N'approved', NULL, N'auto-approved: below bulk threshold');
                    """);
                auto.Parameters.AddWithValue("@id", Guid.NewGuid());
                auto.Parameters.AddWithValue("@lineId", lineId);
                await auto.ExecuteNonQueryAsync(ct);

                // Migration 057: an approved line is checked against stock at once
                await NotifyShortageOnApprovalAsync(connection, transaction, lineId, ct);
            }

            if (status == "pending")
            {
                await NotificationWriter.NotifyPermissionAsync(connection, transaction, PermissionCodes.ApproveRequisition, "requisition_pending_approval", "requisition", requisitionId, null, ct);
            }

            await NotifyRequisitionCreatedAsync(connection, transaction, userId, requisitionId, status == "pending", ct);

            string metadata = $"{{\"status\":\"{status}\",\"qty_base\":{qty.ToString(CultureInfo.InvariantCulture)}}}";
            await LogAsync(connection, transaction, userId, "requisition_submitted", "requisition_line", lineId, metadata, ct);

            if (draftId is { } draft)
            {
                await using SqlCommand mark = Cmd(connection, transaction, """
                    UPDATE dbo.requisition_drafts
                    SET status = N'submitted', submitted_requisition_id = @requisitionId, updated_at = SYSDATETIMEOFFSET()
                    WHERE id = @draftId AND requester_id = @userId AND status = N'draft';
                    """);
                mark.Parameters.AddWithValue("@requisitionId", requisitionId);
                mark.Parameters.AddWithValue("@draftId", draft);
                mark.Parameters.AddWithValue("@userId", userId);

                if (await mark.ExecuteNonQueryAsync(ct) == 0)
                {
                    throw new DataAccessException("This draft no longer exists. Check the Drafts tab.");
                }
            }

            return new RequisitionSubmitResult(requisitionId, code, status);
        }, ct);
    }

    // ---------- approve (approver) ----------

    /// <summary>
    /// Approves or rejects a line that is waiting. An approver may decide their own request; that decision is flagged in the activity log.
    /// </summary>
    public Task<bool> DecideLineAsync(Guid userId, Guid lineId, bool approve, string? comment, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            string status;
            Guid requesterId;

            await using (SqlCommand read = Cmd(connection, transaction, """
                SELECT l.status, r.requester_id
                FROM dbo.requisition_lines l WITH (UPDLOCK, ROWLOCK)
                JOIN dbo.requisitions r ON r.id = l.requisition_id
                WHERE l.id = @lineId;
                """))
            {
                read.Parameters.AddWithValue("@lineId", lineId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);

                if (!await reader.ReadAsync(ct))
                {
                    throw new DataAccessException("This request line no longer exists.");
                }

                status = reader.GetString(0);
                requesterId = reader.GetGuid(1);
            }

            bool selfDecision = requesterId == userId;

            if (status != "pending")
            {
                throw new DataAccessException("This line is no longer waiting for approval.");
            }

            string decision = approve ? "approved" : "rejected";

            await using (SqlCommand update = Cmd(connection, transaction, """
                UPDATE dbo.requisition_lines SET status = @status WHERE id = @lineId;
                """))
            {
                update.Parameters.AddWithValue("@status", decision);
                update.Parameters.AddWithValue("@lineId", lineId);
                await update.ExecuteNonQueryAsync(ct);
            }

            await using (SqlCommand insert = Cmd(connection, transaction, """
                INSERT INTO dbo.requisition_approvals (id, requisition_line_id, decision, approver_id, decided_at, comment)
                VALUES (@id, @lineId, @decision, @userId, SYSDATETIMEOFFSET(), @comment);
                """))
            {
                insert.Parameters.AddWithValue("@id", Guid.NewGuid());
                insert.Parameters.AddWithValue("@lineId", lineId);
                insert.Parameters.AddWithValue("@decision", decision);
                insert.Parameters.AddWithValue("@userId", userId);
                insert.Parameters.AddWithValue("@comment", (object?)Clean(comment) ?? DBNull.Value);
                await insert.ExecuteNonQueryAsync(ct);
            }

            // Migration 057: an approved line is checked against stock at once
            if (approve)
            {
                await NotifyShortageOnApprovalAsync(connection, transaction, lineId, ct);
            }

            await LogAsync(connection, transaction, userId, "requisition_line_" + decision, "requisition_line", lineId, selfDecision ? "{\"self_approved\":true}" : null, ct);

            object? requisitionValue = await ScalarAsync(connection, transaction,
                "SELECT requisition_id FROM dbo.requisition_lines WHERE id = @id;",
                p => p.AddWithValue("@id", lineId), ct);

            if (requisitionValue is Guid decidedRequisition)
            {
                await NotificationWriter.NotifyUserAsync(connection, transaction, requesterId, "requisition_line_" + decision, "requisition", decidedRequisition, ct);
            }
            return true;
        }, ct);
    }

    // ---------- stock (fulfill_requisition) ----------

    /// <summary>Holds free stock for an approved line: batches first (earliest expiry first), then stock with no batch.</summary>
    public Task<bool> ReserveAsync(Guid userId, Guid lineId, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            LineStock line = await ReadLineForStockAsync(connection, transaction, lineId, ct);

            if (line.Status is not ("approved" or "partially_fulfilled"))
            {
                throw new DataAccessException("This line is not approved, so stock cannot be reserved.");
            }

            object? existing = await ScalarAsync(connection, transaction, """
                SELECT COUNT(1) FROM dbo.stock_reservations
                WHERE requisition_line_id = @lineId AND status = N'active';
                """, p => p.AddWithValue("@lineId", lineId), ct);

            if (Convert.ToInt32(existing, CultureInfo.InvariantCulture) > 0)
            {
                throw new DataAccessException("This line already has stock reserved.");
            }

            await LockItemAsync(connection, transaction, line.ItemId, ct);

            decimal need = line.Requested - line.Fulfilled;

            foreach ((Guid batchId, decimal free) in await FreeBatchesAsync(connection, transaction, line.ItemId, ct))
            {
                if (need <= 0)
                {
                    break;
                }

                decimal take = Math.Min(free, need);
                if (take > 0)
                {
                    await InsertReservationAsync(connection, transaction, lineId, line.ItemId, batchId, take, ct);
                    need -= take;
                }
            }

            if (need > 0)
            {
                decimal free = await BatchlessFreeAsync(connection, transaction, line.ItemId, ct);
                decimal take = Math.Min(free, need);

                if (take > 0)
                {
                    await InsertReservationAsync(connection, transaction, lineId, line.ItemId, null, take, ct);
                    need -= take;
                }
            }

            if (need > 0)
            {
                throw new DataAccessException("There is not enough free stock to reserve for this item.");
            }

            await LogAsync(connection, transaction, userId, "stock_reserved", "requisition_line", lineId, null, ct);
            return true;
        }, ct);
    }

    /// <summary>Releases the active holds on a line. Nothing is deleted; the holds are marked released.</summary>
    public Task<bool> ReleaseAsync(Guid lineId, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            await ReleaseHoldsAsync(connection, transaction, lineId, ct);
            return true;
        }, ct);
    }

    /// <summary>
    /// Issues goods on an approved line (migration 018 and 066). The line's own hold is released first, so its stock is free to issue.
    /// Issue movements are negative and linked to the line. Fails when the stock cannot cover the quantity.
    /// </summary>
    public Task<bool> IssueAsync(Guid userId, Guid lineId, decimal qty, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            LineStock line = await ReadLineForStockAsync(connection, transaction, lineId, ct);

            if (line.Status is not ("approved" or "partially_fulfilled"))
            {
                throw new DataAccessException("This line is not approved, so goods cannot be issued.");
            }

            decimal remaining = line.Requested - line.Fulfilled;
            if (qty > remaining)
            {
                throw new DataAccessException("The quantity is more than what is still needed on this request.");
            }

            await LockItemAsync(connection, transaction, line.ItemId, ct);
            await ReleaseHoldsAsync(connection, transaction, lineId, ct);

            decimal need = qty;

            foreach ((Guid batchId, decimal free) in await FreeBatchesAsync(connection, transaction, line.ItemId, ct))
            {
                if (need <= 0)
                {
                    break;
                }

                decimal take = Math.Min(free, need);
                if (take > 0)
                {
                    await InsertIssueMovementAsync(connection, transaction, line.ItemId, batchId, take, lineId, userId, ct);
                    need -= take;
                }
            }

            if (need > 0)
            {
                decimal free = await BatchlessFreeAsync(connection, transaction, line.ItemId, ct);
                decimal take = Math.Min(free, need);

                if (take > 0)
                {
                    await InsertIssueMovementAsync(connection, transaction, line.ItemId, null, take, lineId, userId, ct);
                    need -= take;
                }
            }

            if (need > 0)
            {
                throw new DataAccessException("There is not enough stock to issue this quantity.");
            }

            await using (SqlCommand fulfillment = Cmd(connection, transaction, """
                INSERT INTO dbo.requisition_fulfillments (id, requisition_line_id, qty_base, fulfilled_by, fulfilled_at)
                VALUES (@id, @lineId, @qty, @userId, SYSDATETIMEOFFSET());
                """))
            {
                fulfillment.Parameters.AddWithValue("@id", Guid.NewGuid());
                fulfillment.Parameters.AddWithValue("@lineId", lineId);
                AddDecimal(fulfillment.Parameters, "@qty", qty);
                fulfillment.Parameters.AddWithValue("@userId", userId);
                await fulfillment.ExecuteNonQueryAsync(ct);
            }

            await using (SqlCommand update = Cmd(connection, transaction, """
                UPDATE dbo.requisition_lines
                SET fulfilled_qty_base = fulfilled_qty_base + @qty,
                    status = CASE WHEN fulfilled_qty_base + @qty >= requested_qty_base THEN N'fulfilled' ELSE N'partially_fulfilled' END
                WHERE id = @lineId;
                """))
            {
                AddDecimal(update.Parameters, "@qty", qty);
                update.Parameters.AddWithValue("@lineId", lineId);
                await update.ExecuteNonQueryAsync(ct);
            }

            object? requesterValue = await ScalarAsync(connection, transaction, """
                SELECT r.requester_id
                FROM dbo.requisition_lines l
                JOIN dbo.requisitions r ON r.id = l.requisition_id
                WHERE l.id = @id;
                """, p => p.AddWithValue("@id", lineId), ct);

            await NotificationWriter.NotifyUserAsync(connection, transaction, requesterValue as Guid?, "requisition_ready_for_collection", "requisition", line.RequisitionId, ct);

            return true;
        }, ct);
    }

    // ---------- requester: revise and close (migration 056) ----------

    /// <summary>
    /// Ends a rejected or stock-short request and creates a draft with the same item and quantity.
    /// Only for a request with one line. Returns the new draft id.
    /// </summary>
    public Task<Guid> ReviseAsync(Guid userId, Guid requisitionId, CancellationToken ct = default)
    {
        return WriteAsync(async (connection, transaction) =>
        {
            await EndRequisitionAsync(connection, transaction, userId, requisitionId, "revised", "requisition_revised", ct);

            int lineCount = Convert.ToInt32(await ScalarAsync(connection, transaction,
                "SELECT COUNT(1) FROM dbo.requisition_lines WHERE requisition_id = @id;",
                p => p.AddWithValue("@id", requisitionId), ct), CultureInfo.InvariantCulture);

            if (lineCount != 1)
            {
                throw new DataAccessException("Only a request with one item can be revised.");
            }

            Guid itemId;
            decimal qty;

            await using (SqlCommand read = Cmd(connection, transaction, """
                SELECT item_id, requested_qty_base FROM dbo.requisition_lines WHERE requisition_id = @id;
                """))
            {
                read.Parameters.AddWithValue("@id", requisitionId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);
                await reader.ReadAsync(ct);
                itemId = reader.GetGuid(0);
                qty = reader.GetDecimal(1);
            }

            object? remarks = await ScalarAsync(connection, transaction,
                "SELECT remarks FROM dbo.requisitions WHERE id = @id;",
                p => p.AddWithValue("@id", requisitionId), ct);

            Guid draftId = Guid.NewGuid();

            await using SqlCommand insert = Cmd(connection, transaction, """
                INSERT INTO dbo.requisition_drafts (id, requester_id, item_id, qty_base, remarks, status, updated_at)
                VALUES (@id, @userId, @itemId, @qty, @remarks, N'draft', SYSDATETIMEOFFSET());
                """);
            insert.Parameters.AddWithValue("@id", draftId);
            insert.Parameters.AddWithValue("@userId", userId);
            insert.Parameters.AddWithValue("@itemId", itemId);
            AddDecimal(insert.Parameters, "@qty", qty);
            insert.Parameters.AddWithValue("@remarks", remarks ?? DBNull.Value);
            await insert.ExecuteNonQueryAsync(ct);

            return draftId;
        }, ct);
    }

    /// <summary>Closes a rejected or stock-short request. It is recorded as canceled and kept.</summary>
    public Task<bool> CloseAsync(Guid userId, Guid requisitionId, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            await EndRequisitionAsync(connection, transaction, userId, requisitionId, "canceled", "requisition_closed_by_requester", ct);
            return true;
        }, ct);
    }

    // ---------- cancellation (request and decision) ----------

    /// <summary>The requester asks the manager to cancel. The request is kept; nothing is deleted.</summary>
    public Task<bool> RequestCancellationAsync(Guid userId, Guid requisitionId, string reason, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            Guid requesterId = await RequesterOfAsync(connection, transaction, requisitionId, ct);

            if (requesterId != userId)
            {
                throw new DataAccessException("Only the requester can ask to cancel this request.");
            }

            await using SqlCommand insert = Cmd(connection, transaction, """
                INSERT INTO dbo.requisition_cancellations (id, requisition_id, requested_by, reason)
                VALUES (@id, @requisitionId, @userId, @reason);
                """);
            insert.Parameters.AddWithValue("@id", Guid.NewGuid());
            insert.Parameters.AddWithValue("@requisitionId", requisitionId);
            insert.Parameters.AddWithValue("@userId", userId);
            insert.Parameters.AddWithValue("@reason", reason);
            await insert.ExecuteNonQueryAsync(ct);

            await NotificationWriter.NotifyPermissionAsync(connection, transaction, PermissionCodes.ApproveRequisition, "requisition_cancellation_requested", "requisition", requisitionId, null, ct);

            return true;
        }, ct);
    }

    /// <summary>
    /// Approves or rejects a cancellation request. Approval is refused once stock has been issued. It releases holds
    /// and rejects the unfilled lines (migration 027). The requester cannot decide their own cancellation.
    /// </summary>
    public Task<bool> DecideCancellationAsync(Guid userId, Guid cancellationId, bool approve, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            Guid requisitionId;
            Guid? requestedBy;
            string? decision;

            await using (SqlCommand read = Cmd(connection, transaction, """
                SELECT requisition_id, requested_by, decision
                FROM dbo.requisition_cancellations WITH (UPDLOCK, ROWLOCK)
                WHERE id = @id;
                """))
            {
                read.Parameters.AddWithValue("@id", cancellationId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);

                if (!await reader.ReadAsync(ct))
                {
                    throw new DataAccessException("This cancellation request no longer exists.");
                }

                requisitionId = reader.GetGuid(0);
                requestedBy = reader.IsDBNull(1) ? null : reader.GetGuid(1);
                decision = reader.IsDBNull(2) ? null : reader.GetString(2);
            }

            if (decision is not null)
            {
                throw new DataAccessException("This cancellation request is not waiting for a decision.");
            }

            bool selfDecision = requestedBy == userId;

            string newDecision = approve ? "approved" : "rejected";

            if (approve)
            {
                int issued = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                    SELECT COUNT(1) FROM dbo.requisition_lines WHERE requisition_id = @id AND fulfilled_qty_base > 0;
                    """, p => p.AddWithValue("@id", requisitionId), ct), CultureInfo.InvariantCulture);

                if (issued > 0)
                {
                    throw new DataAccessException("Stock has already been issued for this request, so it cannot be cancelled.");
                }

                List<Guid> open = await ListIdsAsync(connection, transaction, """
                    SELECT id FROM dbo.requisition_lines
                    WHERE requisition_id = @id AND status IN (N'pending', N'approved');
                    """, requisitionId, ct);

                foreach (Guid lineId in open)
                {
                    await ReleaseHoldsAsync(connection, transaction, lineId, ct);

                    await using SqlCommand reject = Cmd(connection, transaction, """
                        UPDATE dbo.requisition_lines SET status = N'rejected' WHERE id = @id;
                        """);
                    reject.Parameters.AddWithValue("@id", lineId);
                    await reject.ExecuteNonQueryAsync(ct);
                }
            }

            await using (SqlCommand update = Cmd(connection, transaction, """
                UPDATE dbo.requisition_cancellations
                SET decision = @decision, decided_by = @userId, decided_at = SYSDATETIMEOFFSET()
                WHERE id = @id;
                """))
            {
                update.Parameters.AddWithValue("@decision", newDecision);
                update.Parameters.AddWithValue("@userId", userId);
                update.Parameters.AddWithValue("@id", cancellationId);
                await update.ExecuteNonQueryAsync(ct);
            }

            await NotificationWriter.NotifyUserAsync(connection, transaction, requestedBy, "requisition_cancellation_" + newDecision, "requisition", requisitionId, ct);
            await LogAsync(connection, transaction, userId, "requisition_cancellation_" + newDecision, "requisition", requisitionId, selfDecision ? "{\"self_approved\":true}" : null, ct);
            return true;
        }, ct);
    }

    // ---------- collection (migration 027 and 075) ----------

    /// <summary>
    /// The requester confirms they collected the goods. When everything is issued and signed for, a numbered IS/AR
    /// (ISAR-000001) is saved, its email is queued, and the request is marked done. Returns the IS/AR code, or null while still open.
    /// </summary>
    public Task<string?> ConfirmReceiptAsync(Guid userId, Guid requisitionId, CancellationToken ct = default)
    {
        return WriteAsync<string?>(async (connection, transaction) =>
        {
            Guid requesterId = await RequesterOfAsync(connection, transaction, requisitionId, ct);

            if (requesterId != userId)
            {
                throw new DataAccessException("Only the requester can confirm receipt.");
            }

            await using (SqlCommand confirm = Cmd(connection, transaction, """
                UPDATE f
                SET f.receipt_confirmed_at = SYSDATETIMEOFFSET()
                FROM dbo.requisition_fulfillments f
                JOIN dbo.requisition_lines l ON l.id = f.requisition_line_id
                WHERE l.requisition_id = @id AND f.receipt_confirmed_at IS NULL;
                """))
            {
                confirm.Parameters.AddWithValue("@id", requisitionId);

                if (await confirm.ExecuteNonQueryAsync(ct) == 0)
                {
                    throw new DataAccessException("Nothing is waiting for your confirmation.");
                }
            }

            await LogAsync(connection, transaction, userId, "requisition_receipt_confirmed", "requisition", requisitionId, null, ct);

            int open = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.requisition_lines l
                                         WHERE l.requisition_id = @id AND l.fulfilled_qty_base < l.requested_qty_base)
                              OR EXISTS (SELECT 1 FROM dbo.requisition_fulfillments f
                                         JOIN dbo.requisition_lines l ON l.id = f.requisition_line_id
                                         WHERE l.requisition_id = @id AND f.receipt_confirmed_at IS NULL)
                            THEN 1 ELSE 0 END;
                """, p => p.AddWithValue("@id", requisitionId), ct), CultureInfo.InvariantCulture);

            if (open == 1)
            {
                return null;
            }

            object? existingCode = await ScalarAsync(connection, transaction,
                "SELECT isar_code FROM dbo.requisition_isars WHERE requisition_id = @id;",
                p => p.AddWithValue("@id", requisitionId), ct);

            if (existingCode is string code)
            {
                return code;
            }

            object? sequence = await ScalarAsync(connection, transaction,
                "SELECT NEXT VALUE FOR dbo.requisition_isar_code_seq;", null, ct);
            string isarCode = "ISAR-" + Convert.ToInt64(sequence, CultureInfo.InvariantCulture).ToString("D6", CultureInfo.InvariantCulture);

            object? requestCode = await ScalarAsync(connection, transaction,
                "SELECT requisition_code FROM dbo.requisitions WHERE id = @id;",
                p => p.AddWithValue("@id", requisitionId), ct);
            string requestCodeText = requestCode as string ?? string.Empty;

            Guid isarId = Guid.NewGuid();

            await using (SqlCommand insertIsar = Cmd(connection, transaction, """
                INSERT INTO dbo.requisition_isars (id, isar_code, requisition_id, signed_by)
                VALUES (@id, @isarCode, @requisitionId, @userId);
                """))
            {
                insertIsar.Parameters.AddWithValue("@id", isarId);
                insertIsar.Parameters.AddWithValue("@isarCode", isarCode);
                insertIsar.Parameters.AddWithValue("@requisitionId", requisitionId);
                insertIsar.Parameters.AddWithValue("@userId", userId);
                await insertIsar.ExecuteNonQueryAsync(ct);
            }

            await using (SqlCommand queue = Cmd(connection, transaction, """
                INSERT INTO dbo.email_outbox (id, po_id, kind, to_email, subject, body, requisition_isar_id)
                VALUES (@id, NULL, N'requisition_isar', @to, @subject, @body, @isarId);
                """))
            {
                queue.Parameters.AddWithValue("@id", Guid.NewGuid());
                queue.Parameters.AddWithValue("@to", IsarMailbox);
                queue.Parameters.AddWithValue("@subject", $"{isarCode} · {requestCodeText}");
                queue.Parameters.AddWithValue("@body", $"IS/AR {isarCode} for Requisition Form {requestCodeText}");
                queue.Parameters.AddWithValue("@isarId", isarId);
                await queue.ExecuteNonQueryAsync(ct);
            }

            await using (SqlCommand done = Cmd(connection, transaction, """
                UPDATE dbo.requisitions SET status = N'done' WHERE id = @id;
                """))
            {
                done.Parameters.AddWithValue("@id", requisitionId);
                await done.ExecuteNonQueryAsync(ct);
            }

            return isarCode;
        }, ct);
    }

    /// <summary>Records a collection follow-up in the shared activity log. Nothing is sent automatically.</summary>
    public Task<bool> RecordFollowUpAsync(Guid userId, Guid requisitionId, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            int waiting = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                SELECT COUNT(1)
                FROM dbo.requisition_fulfillments f
                JOIN dbo.requisition_lines l ON l.id = f.requisition_line_id
                WHERE l.requisition_id = @id AND f.receipt_confirmed_at IS NULL;
                """, p => p.AddWithValue("@id", requisitionId), ct), CultureInfo.InvariantCulture);

            if (waiting == 0)
            {
                throw new DataAccessException("Nothing is waiting for collection.");
            }

            await LogAsync(connection, transaction, userId, "collection_follow_up", "requisition", requisitionId, null, ct);
            return true;
        }, ct);
    }

    // ---------- shared write helpers ----------

    /// <summary>Runs one unit of work in a transaction. Commits on success, rolls back on any failure.</summary>
    private async Task<T> WriteAsync<T>(Func<SqlConnection, SqlTransaction, Task<T>> work, CancellationToken ct)
    {
        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(ct);

            await using SqlTransaction transaction = connection.BeginTransaction();

            try
            {
                T result = await work(connection, transaction);
                await transaction.CommitAsync(ct);
                return result;
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
        }
        catch (SqlException ex)
        {
            throw new DataAccessException(SaveError, ex);
        }
    }

    /// <summary>Shared rule for revise and close (migration 056). Ends the request as the given status.</summary>
    private static async Task EndRequisitionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        Guid userId,
        Guid requisitionId,
        string newStatus,
        string action,
        CancellationToken ct)
    {
        string status;
        Guid requesterId;

        await using (SqlCommand read = Cmd(connection, transaction, """
            SELECT requester_id, status FROM dbo.requisitions WITH (UPDLOCK, ROWLOCK) WHERE id = @id;
            """))
        {
            read.Parameters.AddWithValue("@id", requisitionId);
            await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);

            if (!await reader.ReadAsync(ct))
            {
                throw new DataAccessException("This request was not found.");
            }

            requesterId = reader.GetGuid(0);
            status = reader.GetString(1);
        }

        if (requesterId != userId)
        {
            throw new DataAccessException("Only the requester can revise or close this request.");
        }

        if (status is "revised" or "canceled")
        {
            throw new DataAccessException("This request was already revised or closed.");
        }

        int lines = Convert.ToInt32(await ScalarAsync(connection, transaction,
            "SELECT COUNT(1) FROM dbo.requisition_lines WHERE requisition_id = @id;",
            p => p.AddWithValue("@id", requisitionId), ct), CultureInfo.InvariantCulture);

        if (lines == 0)
        {
            throw new DataAccessException("This request was not found.");
        }

        int issued = Convert.ToInt32(await ScalarAsync(connection, transaction, """
            SELECT COUNT(1) FROM dbo.requisition_lines WHERE requisition_id = @id AND fulfilled_qty_base > 0;
            """, p => p.AddWithValue("@id", requisitionId), ct), CultureInfo.InvariantCulture);

        if (issued > 0)
        {
            throw new DataAccessException("Stock has already been issued for this request.");
        }

        int waiting = Convert.ToInt32(await ScalarAsync(connection, transaction, """
            SELECT COUNT(1) FROM dbo.requisition_lines
            WHERE requisition_id = @id AND status NOT IN (N'rejected', N'approved');
            """, p => p.AddWithValue("@id", requisitionId), ct), CultureInfo.InvariantCulture);

        if (waiting > 0)
        {
            throw new DataAccessException("A request that is waiting for approval cannot be revised or closed here.");
        }

        int holds = Convert.ToInt32(await ScalarAsync(connection, transaction, """
            SELECT COUNT(1)
            FROM dbo.stock_reservations sr
            JOIN dbo.requisition_lines l ON l.id = sr.requisition_line_id
            WHERE l.requisition_id = @id AND sr.status = N'active';
            """, p => p.AddWithValue("@id", requisitionId), ct), CultureInfo.InvariantCulture);

        if (holds > 0)
        {
            throw new DataAccessException("Stock is already held for this request. Ask a manager to cancel it instead.");
        }

        await using (SqlCommand approvedToRejected = Cmd(connection, transaction, """
            UPDATE dbo.requisition_lines SET status = N'rejected' WHERE requisition_id = @id AND status = N'approved';
            """))
        {
            approvedToRejected.Parameters.AddWithValue("@id", requisitionId);
            await approvedToRejected.ExecuteNonQueryAsync(ct);
        }

        await using (SqlCommand update = Cmd(connection, transaction, """
            UPDATE dbo.requisitions SET status = @status WHERE id = @id;
            """))
        {
            update.Parameters.AddWithValue("@status", newStatus);
            update.Parameters.AddWithValue("@id", requisitionId);
            await update.ExecuteNonQueryAsync(ct);
        }

        await LogAsync(connection, transaction, userId, action, "requisition", requisitionId, null, ct);
    }

    /// <summary>
    /// "New requisition submitted" (migration 074). A request waiting for approval tells only the people who prepare items;
    /// an approved request also tells approvers. The requester is never told. Approvers are not told twice.
    /// </summary>
    private static async Task NotifyRequisitionCreatedAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        Guid requesterId,
        Guid requisitionId,
        bool pending,
        CancellationToken ct)
    {
        List<Guid> fulfillers = await NotificationWriter.HoldersAsync(connection, transaction, PermissionCodes.FulfillRequisition, ct);
        List<Guid> approvers = await NotificationWriter.HoldersAsync(connection, transaction, PermissionCodes.ApproveRequisition, ct);

        IEnumerable<Guid> recipients = pending
            ? fulfillers.Where(f => !approvers.Contains(f))
            : fulfillers.Concat(approvers).Distinct();

        await NotificationWriter.InsertAsync(connection, transaction, recipients.Where(r => r != requesterId), "requisition_created", "requisition", requisitionId, ct);
    }

    /// <summary>
    /// Migration 057: when a line is approved, available stock (usable batches and batchless stock, minus active holds)
    /// is checked at once. If it cannot cover what is still needed, the requester and adjust_stock holders are told,
    /// once per request per 24 hours (same rule as the 30-minute check, migration 028).
    /// </summary>
    private static async Task NotifyShortageOnApprovalAsync(SqlConnection connection, SqlTransaction transaction, Guid lineId, CancellationToken ct)
    {
        DateOnly today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).DateTime);

        await using SqlCommand command = Cmd(connection, transaction, """
            WITH usable AS (
                SELECT m.item_id, SUM(m.qty_base) AS qty
                FROM dbo.inventory_movements m
                LEFT JOIN dbo.inventory_batches b ON b.id = m.batch_id
                WHERE m.batch_id IS NULL
                   OR (b.status = N'available' AND (b.expiry_date IS NULL OR b.expiry_date >= @today))
                GROUP BY m.item_id
            ),
            reserved AS (
                SELECT item_id, SUM(qty_base) AS qty
                FROM dbo.stock_reservations
                WHERE status = N'active'
                GROUP BY item_id
            )
            SELECT l.requisition_id, r.requester_id, l.requested_qty_base - l.fulfilled_qty_base,
                   ISNULL(u.qty, 0) - ISNULL(rs.qty, 0)
            FROM dbo.requisition_lines l
            JOIN dbo.requisitions r ON r.id = l.requisition_id
            LEFT JOIN usable u ON u.item_id = l.item_id
            LEFT JOIN reserved rs ON rs.item_id = l.item_id
            WHERE l.id = @lineId;
            """);
        command.Parameters.AddWithValue("@lineId", lineId);
        command.Parameters.AddWithValue("@today", today.ToDateTime(TimeOnly.MinValue));

        Guid requisitionId;
        Guid requesterId;
        decimal remaining;
        decimal available;

        await using (SqlDataReader reader = await command.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct))
            {
                return;
            }

            requisitionId = reader.GetGuid(0);
            requesterId = reader.GetGuid(1);
            remaining = reader.GetDecimal(2);
            available = reader.GetDecimal(3);
        }

        if (remaining > 0
            && available < remaining
            && !await NotificationWriter.RecentlyNotifiedAsync(connection, transaction, "requisition_stock_shortage", requisitionId, ct))
        {
            await NotificationWriter.NotifyUserAsync(connection, transaction, requesterId, "requisition_stock_shortage", "requisition", requisitionId, ct);
            await NotificationWriter.NotifyPermissionAsync(connection, transaction, "adjust_stock", "requisition_stock_shortage", "requisition", requisitionId, null, ct);
        }
    }

    private static async Task RequireActiveItemAsync(SqlConnection connection, SqlTransaction transaction, Guid itemId, CancellationToken ct)
    {
        object? active = await ScalarAsync(connection, transaction,
            "SELECT active FROM dbo.inventory_items WHERE id = @id;",
            p => p.AddWithValue("@id", itemId), ct);

        if (active is not bool isActive || !isActive)
        {
            throw new DataAccessException("That item is not available. Choose another item.");
        }
    }

    private static async Task<Guid> RequesterOfAsync(SqlConnection connection, SqlTransaction transaction, Guid requisitionId, CancellationToken ct)
    {
        object? value = await ScalarAsync(connection, transaction,
            "SELECT requester_id FROM dbo.requisitions WHERE id = @id;",
            p => p.AddWithValue("@id", requisitionId), ct);

        return value is Guid requester
            ? requester
            : throw new DataAccessException("This request was not found.");
    }

    private static async Task<LineStock> ReadLineForStockAsync(SqlConnection connection, SqlTransaction transaction, Guid lineId, CancellationToken ct)
    {
        await using SqlCommand read = Cmd(connection, transaction, """
            SELECT item_id, status, requested_qty_base, fulfilled_qty_base, requisition_id
            FROM dbo.requisition_lines WITH (UPDLOCK, ROWLOCK)
            WHERE id = @lineId;
            """);
        read.Parameters.AddWithValue("@lineId", lineId);
        await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);

        if (!await reader.ReadAsync(ct))
        {
            throw new DataAccessException("This request line no longer exists.");
        }

        return new LineStock(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetDecimal(2),
            reader.GetDecimal(3),
            reader.GetGuid(4));
    }

    private static async Task LockItemAsync(SqlConnection connection, SqlTransaction transaction, Guid itemId, CancellationToken ct)
    {
        await using SqlCommand lockItem = Cmd(connection, transaction, """
            SELECT 1 FROM dbo.inventory_items WITH (UPDLOCK, ROWLOCK) WHERE id = @id;
            """);
        lockItem.Parameters.AddWithValue("@id", itemId);
        await lockItem.ExecuteScalarAsync(ct);
    }

    /// <summary>Releases every active hold on the line, so the stock is free again.</summary>
    private static async Task ReleaseHoldsAsync(SqlConnection connection, SqlTransaction transaction, Guid lineId, CancellationToken ct)
    {
        await using SqlCommand release = Cmd(connection, transaction, """
            UPDATE dbo.stock_reservations
            SET status = N'released', released_at = SYSDATETIMEOFFSET()
            WHERE requisition_line_id = @lineId AND status = N'active';
            """);
        release.Parameters.AddWithValue("@lineId", lineId);
        await release.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Batches with free stock today, earliest expiry first. Batches with no expiry sort last.</summary>
    private static async Task<List<(Guid BatchId, decimal Free)>> FreeBatchesAsync(SqlConnection connection, SqlTransaction transaction, Guid itemId, CancellationToken ct)
    {
        await using SqlCommand command = Cmd(connection, transaction, """
            SELECT b.id,
                   CAST(ISNULL((SELECT SUM(m.qty_base) FROM dbo.inventory_movements m WHERE m.batch_id = b.id), 0)
                      - ISNULL((SELECT SUM(sr.qty_base) FROM dbo.stock_reservations sr
                                WHERE sr.batch_id = b.id AND sr.status = N'active'), 0)
                   AS DECIMAL(12,4))
            FROM dbo.inventory_batches b
            WHERE b.item_id = @itemId
              AND b.status = N'available'
              AND (b.expiry_date IS NULL OR b.expiry_date >= @today)
            ORDER BY CASE WHEN b.expiry_date IS NULL THEN 1 ELSE 0 END, b.expiry_date, b.received_at;
            """);
        command.Parameters.AddWithValue("@itemId", itemId);
        command.Parameters.Add("@today", SqlDbType.Date).Value = PhilippineToday();

        var result = new List<(Guid, decimal)>();
        await using SqlDataReader reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add((reader.GetGuid(0), reader.GetDecimal(1)));
        }

        return result;
    }

    /// <summary>Free stock with no batch: movements with no batch, minus active holds on no-batch stock.</summary>
    private static async Task<decimal> BatchlessFreeAsync(SqlConnection connection, SqlTransaction transaction, Guid itemId, CancellationToken ct)
    {
        object? value = await ScalarAsync(connection, transaction, """
            SELECT CAST(ISNULL((SELECT SUM(m.qty_base) FROM dbo.inventory_movements m
                                WHERE m.item_id = @itemId AND m.batch_id IS NULL), 0)
                      - ISNULL((SELECT SUM(r.qty_base) FROM dbo.stock_reservations r
                                WHERE r.item_id = @itemId AND r.batch_id IS NULL AND r.status = N'active'), 0)
                   AS DECIMAL(12,4));
            """, p => p.AddWithValue("@itemId", itemId), ct);

        return Convert.ToDecimal(value ?? 0m, CultureInfo.InvariantCulture);
    }

    private static async Task InsertReservationAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        Guid lineId,
        Guid itemId,
        Guid? batchId,
        decimal qty,
        CancellationToken ct)
    {
        await using SqlCommand insert = Cmd(connection, transaction, """
            INSERT INTO dbo.stock_reservations (id, requisition_line_id, item_id, batch_id, qty_base, status)
            VALUES (@id, @lineId, @itemId, @batchId, @qty, N'active');
            """);
        insert.Parameters.AddWithValue("@id", Guid.NewGuid());
        insert.Parameters.AddWithValue("@lineId", lineId);
        insert.Parameters.AddWithValue("@itemId", itemId);
        insert.Parameters.AddWithValue("@batchId", (object?)batchId ?? DBNull.Value);
        AddDecimal(insert.Parameters, "@qty", qty);
        await insert.ExecuteNonQueryAsync(ct);
    }

    private static async Task InsertIssueMovementAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        Guid itemId,
        Guid? batchId,
        decimal qty,
        Guid lineId,
        Guid userId,
        CancellationToken ct)
    {
        await using SqlCommand insert = Cmd(connection, transaction, """
            INSERT INTO dbo.inventory_movements
                (id, item_id, batch_id, movement_type, qty_base, source_type, source_id, actor_id)
            VALUES (@id, @itemId, @batchId, N'issue', @qty, N'requisition_line', @lineId, @userId);
            """);
        insert.Parameters.AddWithValue("@id", Guid.NewGuid());
        insert.Parameters.AddWithValue("@itemId", itemId);
        insert.Parameters.AddWithValue("@batchId", (object?)batchId ?? DBNull.Value);
        AddDecimal(insert.Parameters, "@qty", -qty);
        insert.Parameters.AddWithValue("@lineId", lineId);
        insert.Parameters.AddWithValue("@userId", userId);
        await insert.ExecuteNonQueryAsync(ct);
    }

    private static async Task<List<Guid>> ListIdsAsync(SqlConnection connection, SqlTransaction transaction, string sql, Guid requisitionId, CancellationToken ct)
    {
        await using SqlCommand command = Cmd(connection, transaction, sql);
        command.Parameters.AddWithValue("@id", requisitionId);

        var ids = new List<Guid>();
        await using SqlDataReader reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    private static async Task LogAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        Guid actorId,
        string action,
        string entityType,
        Guid entityId,
        string? metadata,
        CancellationToken ct)
    {
        await using SqlCommand log = Cmd(connection, transaction, """
            INSERT INTO dbo.activity_logs (actor_id, action, entity_type, entity_id, metadata)
            VALUES (@actorId, @action, @entityType, @entityId, @metadata);
            """);
        log.Parameters.AddWithValue("@actorId", actorId);
        log.Parameters.AddWithValue("@action", action);
        log.Parameters.AddWithValue("@entityType", entityType);
        log.Parameters.AddWithValue("@entityId", entityId);
        log.Parameters.AddWithValue("@metadata", (object?)metadata ?? DBNull.Value);
        await log.ExecuteNonQueryAsync(ct);
    }

    private static async Task<object?> ScalarAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        string sql,
        Action<SqlParameterCollection>? addParameters,
        CancellationToken ct)
    {
        await using SqlCommand command = Cmd(connection, transaction, sql);
        addParameters?.Invoke(command.Parameters);
        return await command.ExecuteScalarAsync(ct);
    }

    private static async Task<decimal?> ScalarNullableDecimalAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        string sql,
        Action<SqlParameterCollection> addParameters,
        CancellationToken ct)
    {
        object? value = await ScalarAsync(connection, transaction, sql, addParameters, ct);

        if (value is null || value is DBNull)
        {
            return null;
        }

        return Convert.ToDecimal(value, CultureInfo.InvariantCulture);
    }

    private static SqlCommand Cmd(SqlConnection connection, SqlTransaction transaction, string sql)
    {
        return new SqlCommand(sql, connection, transaction);
    }

    /// <summary>Decimal parameter with the column precision (12,4). AddWithValue would infer a scale that can truncate.</summary>
    private static void AddDecimal(SqlParameterCollection parameters, string name, decimal value)
    {
        SqlParameter parameter = parameters.Add(name, SqlDbType.Decimal);
        parameter.Precision = 12;
        parameter.Scale = 4;
        parameter.Value = value;
    }

    /// <summary>Today's date in the Philippines (UTC+8), as the business date.</summary>
    private static DateTime PhilippineToday()
    {
        DateOnly today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).DateTime);
        return today.ToDateTime(TimeOnly.MinValue);
    }

    private static string? Clean(string? text)
    {
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static string Num(decimal value)
    {
        return value.ToString("#,##0.####", CultureInfo.InvariantCulture);
    }

    /// <summary>Label for a line, matching lineState in the web app (requisitionService.js).</summary>
    public static string StateLabel(string lineStatus, bool reserved, string requisitionStatus, bool cancelled)
    {
        if (requisitionStatus == "revised")
        {
            return "Revised";
        }

        if (requisitionStatus == "canceled" || cancelled)
        {
            return "Cancelled";
        }

        return lineStatus switch
        {
            "pending" => "Pending Approval",
            "rejected" => "Rejected",
            "approved" => reserved ? "Ready for Collection" : "Pending Stock",
            "partially_fulfilled" => "Partially Fulfilled",
            "fulfilled" => "Fulfilled",
            _ => lineStatus,
        };
    }
}
