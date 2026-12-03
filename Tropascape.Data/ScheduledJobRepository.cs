using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Tropascape.Data.Queries;

namespace Tropascape.Data;

/// <summary>
/// Background jobs that replace the web's pg_cron schedules, run by the desktop app while it is open.
/// Ported from migrations 024 and 038 (purchase order timers), 028 (stock and collection checks), 072 and 073 (receipt photo cleanup),
/// and 058 (email sending). The expiry and waiting Restock Form checks were removed to match the web app (owner decision 2026-12-05).
/// Each job writes its notifications in the same transaction as the check that found them.
/// </summary>
public sealed class ScheduledJobRepository
{
    private const string LoadError = "A background check could not read the database. It will try again.";
    private const string SaveError = "A background check could not save. It will try again.";

    /// <summary>Free stock per item: usable batch stock (and batchless stock) per migration 049, then active holds.</summary>
    private const string UsableCte = """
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
        """ + "\n";

    private readonly string _connectionString;

    public ScheduledJobRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    private sealed record PoCandidate(Guid Id, DateTimeOffset IssuedAt, bool Urgent, Guid SupplierId, Guid? CreatedBy);

    private sealed record BestOffer(Guid SupplierId, decimal Price);

    public sealed record OutboxEmail(Guid Id, string To, string Subject, string Body, int Attempts);

    // ---------- purchase order timers (024 and 038) ----------

    /// <summary>
    /// 12 hours: remind procurement (not for urgent orders). 24 hours: alert Finance. 48 hours: cancel, notify, and draft
    /// the next-best supplier for Finance to approve. Each reminder is sent once. Only issued orders are checked.
    /// </summary>
    public async Task RunPurchaseOrderTimersAsync(DateOnly today, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<PoCandidate> candidates = await SqlQuery.ListAsync(
            _connectionString,
            """
            SELECT id, issued_at, is_urgent, supplier_id, created_by
            FROM dbo.purchase_orders
            WHERE status = N'issued' AND issued_at IS NOT NULL;
            """,
            null,
            r => new PoCandidate(
                r.GetGuid(0),
                r.GetFieldValue<DateTimeOffset>(1),
                r.GetBoolean(2),
                r.GetGuid(3),
                r.IsDBNull(4) ? (Guid?)null : r.GetGuid(4)),
            LoadError,
            ct);

        foreach (PoCandidate po in candidates)
        {
            ct.ThrowIfCancellationRequested();

            // One order per transaction: a failure on one order does not undo the others.
            await WriteAsync(async (c, t) =>
            {
                await HandleOrderTimersAsync(c, t, po, today, now, ct);
                return true;
            }, ct);
        }
    }

    private static async Task HandleOrderTimersAsync(SqlConnection c, SqlTransaction t, PoCandidate po, DateOnly today, DateTimeOffset now, CancellationToken ct)
    {
        TimeSpan age = now - po.IssuedAt;

        if (age >= TimeSpan.FromHours(48))
        {
            int moved = await ExecuteAsync(c, t, """
                UPDATE dbo.purchase_orders SET status = N'cancelled' WHERE id = @id AND status = N'issued';
                """, p => p.AddWithValue("@id", po.Id), ct);

            if (moved == 0)
            {
                return;
            }

            await AddOrderEventAsync(c, t, po.Id, "auto_cancelled", "48 hours without supplier confirmation", ct);

            List<Guid> procurement = await NotificationWriter.HoldersAsync(c, t, "issue_po", ct);
            List<Guid> finance = await NotificationWriter.HoldersAsync(c, t, "review_invoice", ct);
            await NotificationWriter.InsertAsync(c, t, procurement.Union(finance), "purchase_order_auto_cancelled", "purchase_order", po.Id, ct);

            int created = await RerouteCancelledOrderAsync(c, t, po, today, ct);

            if (created > 0)
            {
                await AddOrderEventAsync(c, t, po.Id, "next_best_drafted", $"{created} draft order(s) for Finance to approve", ct);
                await NotificationWriter.NotifyPermissionAsync(c, t, "review_invoice", "purchase_order_next_best_draft", "purchase_order", po.Id, null, ct);
            }
            else
            {
                await NotificationWriter.NotifyPermissionAsync(c, t, "review_invoice", "purchase_order_no_alternative_supplier", "purchase_order", po.Id, null, ct);
            }
        }
        else if (age >= TimeSpan.FromHours(24) && !await OrderEventExistsAsync(c, t, po.Id, "alert_24h", ct))
        {
            await AddOrderEventAsync(c, t, po.Id, "alert_24h", "No supplier reply after 24 hours", ct);
            await NotificationWriter.NotifyPermissionAsync(c, t, "review_invoice", "purchase_order_alert_24h", "purchase_order", po.Id, null, ct);
        }
        else if (age >= TimeSpan.FromHours(12) && !po.Urgent && !await OrderEventExistsAsync(c, t, po.Id, "reminder_12h", ct))
        {
            await AddOrderEventAsync(c, t, po.Id, "reminder_12h", "No supplier reply after 12 hours", ct);
            await NotificationWriter.NotifyPermissionAsync(c, t, "issue_po", "purchase_order_reminder_12h", "purchase_order", po.Id, null, ct);
        }
    }

    /// <summary>Creates one draft per next-best supplier for the cancelled order's lines (migration 038, reroute_cancelled_order).</summary>
    private static async Task<int> RerouteCancelledOrderAsync(SqlConnection c, SqlTransaction t, PoCandidate po, DateOnly today, CancellationToken ct)
    {
        var lines = await QueryWithinAsync(c, t,
            "SELECT item_id, ordered_qty_base, repf_line_id FROM dbo.purchase_order_lines WHERE po_id = @id;",
            p => p.AddWithValue("@id", po.Id),
            r => (ItemId: r.GetGuid(0), Qty: r.GetDecimal(1), RepfLineId: r.IsDBNull(2) ? (Guid?)null : r.GetGuid(2)),
            ct);

        var groups = new Dictionary<Guid, List<(Guid ItemId, decimal Qty, decimal Price, Guid? RepfLineId)>>();

        foreach (var line in lines)
        {
            BestOffer? best = await BestOfferAsync(c, t, line.ItemId, today, po.SupplierId, ct);
            if (best is null)
            {
                continue;
            }

            if (!groups.TryGetValue(best.SupplierId, out var list))
            {
                list = new List<(Guid, decimal, decimal, Guid?)>();
                groups[best.SupplierId] = list;
            }

            list.Add((line.ItemId, line.Qty, best.Price, line.RepfLineId));
        }

        int count = 0;

        foreach ((Guid supplierId, var items) in groups)
        {
            int next = Convert.ToInt32(await ScalarWithinAsync(c, t, """
                SELECT ISNULL(MAX(TRY_CAST(SUBSTRING(po_code, 4, 20) AS INT)), 0) + 1
                FROM dbo.purchase_orders WHERE po_code LIKE N'PO-%';
                """, null, ct), CultureInfo.InvariantCulture);

            Guid draftId = Guid.NewGuid();

            await using (SqlCommand insert = new("""
                INSERT INTO dbo.purchase_orders (id, po_code, supplier_id, status, created_by, is_urgent)
                VALUES (@id, @code, @supplierId, N'draft', @createdBy, @urgent);
                """, c, t))
            {
                insert.Parameters.AddWithValue("@id", draftId);
                insert.Parameters.AddWithValue("@code", "PO-" + next.ToString("D4", CultureInfo.InvariantCulture));
                insert.Parameters.AddWithValue("@supplierId", supplierId);
                insert.Parameters.Add("@createdBy", SqlDbType.UniqueIdentifier).Value = (object?)po.CreatedBy ?? DBNull.Value;
                insert.Parameters.AddWithValue("@urgent", po.Urgent);
                await insert.ExecuteNonQueryAsync(ct);
            }

            foreach ((Guid itemId, decimal qty, decimal price, Guid? repfLineId) in items)
            {
                await using SqlCommand line = new("""
                    INSERT INTO dbo.purchase_order_lines
                        (id, po_id, item_id, ordered_qty_base, unit_price, currency, status, repf_line_id)
                    VALUES (@id, @poId, @itemId, @qty, @price, N'PHP', N'open', @repfLineId);
                    """, c, t);
                line.Parameters.AddWithValue("@id", Guid.NewGuid());
                line.Parameters.AddWithValue("@poId", draftId);
                line.Parameters.AddWithValue("@itemId", itemId);
                AddDecimal(line.Parameters, "@qty", qty);
                AddDecimal(line.Parameters, "@price", price);
                line.Parameters.Add("@repfLineId", SqlDbType.UniqueIdentifier).Value = (object?)repfLineId ?? DBNull.Value;
                await line.ExecuteNonQueryAsync(ct);
            }

            count++;
        }

        return count;
    }

    /// <summary>Lowest current price among active suppliers (other than the excluded one). Ties go to the supplier name.</summary>
    private static async Task<BestOffer?> BestOfferAsync(SqlConnection c, SqlTransaction t, Guid itemId, DateOnly today, Guid? excludeSupplierId, CancellationToken ct)
    {
        await using SqlCommand command = new("""
            WITH latest AS (
                SELECT si.supplier_id, si.quoted_price, si.effective_to,
                       ROW_NUMBER() OVER (PARTITION BY si.supplier_id
                                          ORDER BY CASE WHEN si.effective_from IS NULL THEN 1 ELSE 0 END, si.effective_from DESC) AS rn
                FROM dbo.supplier_items si
                JOIN dbo.suppliers s ON s.id = si.supplier_id AND s.active = 1
                WHERE si.item_id = @itemId AND si.quoted_price IS NOT NULL AND si.quoted_price > 0
            )
            SELECT TOP (1) l.supplier_id, l.quoted_price
            FROM latest l
            JOIN dbo.suppliers s ON s.id = l.supplier_id
            WHERE l.rn = 1
              AND (l.effective_to IS NULL OR l.effective_to >= @today)
              AND (@exclude IS NULL OR l.supplier_id <> @exclude)
            ORDER BY l.quoted_price ASC, s.name ASC;
            """, c, t);
        command.Parameters.AddWithValue("@itemId", itemId);
        command.Parameters.Add("@today", SqlDbType.Date).Value = today.ToDateTime(TimeOnly.MinValue);
        command.Parameters.Add("@exclude", SqlDbType.UniqueIdentifier).Value = (object?)excludeSupplierId ?? DBNull.Value;

        await using SqlDataReader reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        return new BestOffer(reader.GetGuid(0), reader.GetDecimal(1));
    }

    // ---------- stock and collection checks (028, every 30 minutes) ----------

    public Task RunStockChecksAsync(DateOnly today, DateTimeOffset now, CancellationToken ct)
    {
        return WriteAsync(async (c, t) =>
        {
            // Low stock: free stock at or below a non-zero minimum. Notified once per item per 24 hours.
            var lowStock = await QueryWithinAsync(c, t, UsableCte + """
                SELECT t.item_id, t.minimum_qty_base, ISNULL(u.qty, 0) - ISNULL(r.qty, 0)
                FROM dbo.inventory_thresholds t
                JOIN dbo.inventory_items i ON i.id = t.item_id AND i.active = 1
                LEFT JOIN usable u ON u.item_id = t.item_id
                LEFT JOIN reserved r ON r.item_id = t.item_id
                WHERE t.minimum_qty_base > 0;
                """,
                p => AddToday(p, today),
                r => (ItemId: r.GetGuid(0), Minimum: r.GetDecimal(1), Free: r.GetDecimal(2)),
                ct);

            foreach (var item in lowStock)
            {
                if (item.Free <= item.Minimum
                    && !await NotificationWriter.RecentlyNotifiedAsync(c, t, "inventory_low_stock", item.ItemId, ct))
                {
                    await NotificationWriter.NotifyPermissionAsync(c, t, "adjust_stock", "inventory_low_stock", "inventory_item", item.ItemId, null, ct);
                }
            }

            // Shortage: an approved line has no hold, and free stock cannot cover what is still needed.
            var shortages = await QueryWithinAsync(c, t, UsableCte + """
                SELECT l.requisition_id, r.requester_id, l.requested_qty_base - l.fulfilled_qty_base, ISNULL(u.qty, 0) - ISNULL(rs.qty, 0)
                FROM dbo.requisition_lines l
                JOIN dbo.requisitions r ON r.id = l.requisition_id
                LEFT JOIN usable u ON u.item_id = l.item_id
                LEFT JOIN reserved rs ON rs.item_id = l.item_id
                WHERE l.status IN (N'approved', N'partially_fulfilled')
                  AND NOT EXISTS (SELECT 1 FROM dbo.stock_reservations s
                                  WHERE s.requisition_line_id = l.id AND s.status = N'active');
                """,
                p => AddToday(p, today),
                r => (RequisitionId: r.GetGuid(0), Requester: r.GetGuid(1), Remaining: r.GetDecimal(2), Free: r.GetDecimal(3)),
                ct);

            foreach (var line in shortages)
            {
                if (line.Remaining > 0
                    && line.Free < line.Remaining
                    && !await NotificationWriter.RecentlyNotifiedAsync(c, t, "requisition_stock_shortage", line.RequisitionId, ct))
                {
                    await NotificationWriter.NotifyUserAsync(c, t, line.Requester, "requisition_stock_shortage", "requisition", line.RequisitionId, ct);
                    await NotificationWriter.NotifyPermissionAsync(c, t, "adjust_stock", "requisition_stock_shortage", "requisition", line.RequisitionId, null, ct);
                }
            }

            // Overdue collection: issued more than 24 hours ago and not yet confirmed as collected.
            var overdue = await QueryWithinAsync(c, t, """
                SELECT l.requisition_id
                FROM dbo.requisition_fulfillments f
                JOIN dbo.requisition_lines l ON l.id = f.requisition_line_id
                WHERE f.receipt_confirmed_at IS NULL
                GROUP BY l.requisition_id
                HAVING MIN(f.fulfilled_at) < DATEADD(HOUR, -24, @now);
                """,
                p => p.Add("@now", SqlDbType.DateTimeOffset).Value = now,
                r => r.GetGuid(0),
                ct);

            foreach (Guid requisitionId in overdue)
            {
                if (!await NotificationWriter.RecentlyNotifiedAsync(c, t, "requisition_collection_overdue", requisitionId, ct))
                {
                    await NotificationWriter.NotifyPermissionAsync(c, t, "fulfill_requisition", "requisition_collection_overdue", "requisition", requisitionId, null, ct);
                }
            }

            return true;
        }, ct);
    }

    // ---------- receipt photo cleanup (072, kept at 7 days) ----------

    /// <summary>
    /// Deletes receipt photos uploaded before the cutoff, straight from SQL Server. The photo bytes live in the same row,
    /// so there are no files to remove. Returns how many photos were deleted.
    /// </summary>
    public Task<int> DeleteExpiredReceiptPhotosAsync(DateTimeOffset cutoff, CancellationToken ct)
    {
        return WriteAsync(async (c, t) => await ExecuteAsync(c, t,
            "DELETE FROM dbo.delivery_receipt_photos WHERE uploaded_at < @cutoff;",
            p => p.Add("@cutoff", SqlDbType.DateTimeOffset).Value = cutoff,
            ct),
            ct);
    }

    // ---------- email outbox (058) ----------

    /// <summary>The SMTP settings JSON from system_settings, or null when not configured.</summary>
    public async Task<string?> ReadSmtpSettingsAsync(CancellationToken ct)
    {
        IReadOnlyList<string> rows = await SqlQuery.ListAsync(
            _connectionString,
            "SELECT value FROM dbo.system_settings WHERE [key] = N'smtp';",
            null,
            r => r.GetString(0),
            LoadError,
            ct);

        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>After a restart, emails left in 'sending' are sent again, since no send can still be running.</summary>
    public Task<bool> ResetStuckEmailsAsync(CancellationToken ct)
    {
        return WriteAsync(async (c, t) =>
        {
            await ExecuteAsync(c, t, "UPDATE dbo.email_outbox SET status = N'pending' WHERE status = N'sending';", null, ct);
            return true;
        }, ct);
    }

    /// <summary>Claims up to a batch of pending emails by marking them 'sending', so one email is never sent twice.</summary>
    public Task<IReadOnlyList<OutboxEmail>> ClaimEmailsAsync(int take, CancellationToken ct)
    {
        return SqlQuery.ListAsync(
            _connectionString,
            """
            WITH next_batch AS (
                SELECT TOP (@take) id
                FROM dbo.email_outbox WITH (READPAST, UPDLOCK)
                WHERE status = N'pending'
                ORDER BY created_at
            )
            UPDATE e
            SET status = N'sending', attempts = e.attempts + 1
            OUTPUT inserted.id, inserted.to_email, inserted.subject, inserted.body, inserted.attempts
            FROM dbo.email_outbox e
            JOIN next_batch n ON n.id = e.id;
            """,
            p => p.Add("@take", SqlDbType.Int).Value = take,
            r => new OutboxEmail(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4)),
            LoadError,
            ct);
    }

    public Task<bool> MarkEmailAsync(Guid id, string status, string? error, CancellationToken ct)
    {
        return WriteAsync(async (c, t) =>
        {
            await ExecuteAsync(c, t, """
                UPDATE dbo.email_outbox
                SET status = @status,
                    last_error = @error,
                    sent_at = CASE WHEN @status = N'sent' THEN SYSDATETIMEOFFSET() ELSE sent_at END
                WHERE id = @id;
                """, p =>
                {
                    p.AddWithValue("@status", status);
                    p.Add("@error", SqlDbType.NVarChar, 1000).Value = (object?)error ?? DBNull.Value;
                    p.AddWithValue("@id", id);
                }, ct);
            return true;
        }, ct);
    }

    // ---------- helpers ----------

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

    private static async Task<List<T>> QueryWithinAsync<T>(
        SqlConnection c,
        SqlTransaction t,
        string sql,
        Action<SqlParameterCollection>? add,
        Func<SqlDataReader, T> map,
        CancellationToken ct)
    {
        await using SqlCommand command = new(sql, c, t);
        add?.Invoke(command.Parameters);

        var rows = new List<T>();
        await using SqlDataReader reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    private static async Task<object?> ScalarWithinAsync(SqlConnection c, SqlTransaction t, string sql, Action<SqlParameterCollection>? add, CancellationToken ct)
    {
        await using SqlCommand command = new(sql, c, t);
        add?.Invoke(command.Parameters);
        return await command.ExecuteScalarAsync(ct);
    }

    private static async Task<int> ExecuteAsync(SqlConnection c, SqlTransaction t, string sql, Action<SqlParameterCollection>? add, CancellationToken ct)
    {
        await using SqlCommand command = new(sql, c, t);
        add?.Invoke(command.Parameters);
        return await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<bool> OrderEventExistsAsync(SqlConnection c, SqlTransaction t, Guid poId, string eventType, CancellationToken ct)
    {
        object? count = await ScalarWithinAsync(c, t,
            "SELECT COUNT(1) FROM dbo.purchase_order_events WHERE po_id = @id AND event_type = @type;",
            p =>
            {
                p.AddWithValue("@id", poId);
                p.AddWithValue("@type", eventType);
            },
            ct);

        return Convert.ToInt32(count, CultureInfo.InvariantCulture) > 0;
    }

    private static Task AddOrderEventAsync(SqlConnection c, SqlTransaction t, Guid poId, string eventType, string detail, CancellationToken ct)
    {
        return ExecuteAsync(c, t, """
            INSERT INTO dbo.purchase_order_events (id, po_id, event_type, actor_id, details_ref)
            VALUES (@id, @poId, @type, NULL, @detail);
            """,
            p =>
            {
                p.AddWithValue("@id", Guid.NewGuid());
                p.AddWithValue("@poId", poId);
                p.AddWithValue("@type", eventType);
                p.AddWithValue("@detail", detail);
            },
            ct);
    }

    private static void AddToday(SqlParameterCollection parameters, DateOnly today)
    {
        parameters.Add("@today", SqlDbType.Date).Value = today.ToDateTime(TimeOnly.MinValue);
    }

    private static void AddDecimal(SqlParameterCollection parameters, string name, decimal value)
    {
        SqlParameter parameter = parameters.Add(name, SqlDbType.Decimal);
        parameter.Precision = 12;
        parameter.Scale = 4;
        parameter.Value = value;
    }
}
