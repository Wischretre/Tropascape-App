using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Tropascape.Data.Queries;
using Tropascape.Domain.Models;

namespace Tropascape.Data;

/// <summary>
/// Purchasing reads and transactional writes against TropascapeDb.
/// Translates the trusted functions from the web migrations (005, 023, 025, 029, 031, 038, 041, 043, 044, 045, 050, 053, 054, 064, 067, 071)
/// and the email builder (053 enqueue_po_email). Each write runs in one transaction.
/// Supplier scoring and offers follow migration 067 and 071: an offer counts only while it is current (ends on or after today).
/// </summary>
public sealed class PurchasingRepository
{
    private const string LoadError = "Could not load purchasing. Try again.";
    private const string SaveError = "Could not save. Try again.";
    private const string DefaultLocation = "Tropascape Café, Lapu-Lapu City, Cebu";
    private const string DuplicateName = "A supplier with this name already exists.";

    // Migration 053: approval and the order email need the supplier email; without one, Finance calls instead.
    private const string EmptyLinesMessage = "The order needs at least one product.";

    private readonly string _connectionString;

    public PurchasingRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    private sealed record OfferState(Guid SupplierId, Guid ItemId, decimal Price, DateOnly? EffectiveFrom, DateOnly? EffectiveTo);

    private sealed record DraftHeader(Guid Id, string Code, Guid SupplierId, string Supplier, bool IsUrgent, DateTimeOffset? ExpectedAt, string? Location, string? Notes, string RestockForms);

    // ---------- reads ----------

    public Task<IReadOnlyList<PurchaseOrderRow>> ListOrdersAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT po.id, po.po_code, s.name, po.status, po.issued_at, po.promised_at, po.is_urgent,
                   (SELECT COUNT(1) FROM dbo.purchase_order_lines l WHERE l.po_id = po.id),
                   ISNULL((SELECT SUM(l.ordered_qty_base * ISNULL(l.unit_price, 0)) FROM dbo.purchase_order_lines l WHERE l.po_id = po.id), 0),
                   ISNULL(STUFF((SELECT DISTINCT N', ' + rf.repf_code
                                 FROM dbo.purchase_order_lines pl
                                 JOIN dbo.replenishment_lines rl ON rl.id = pl.repf_line_id
                                 JOIN dbo.replenishment_forms rf ON rf.id = rl.repf_id
                                 WHERE pl.po_id = po.id
                                 FOR XML PATH(N'')), 1, 2, N''), N'')
            FROM dbo.purchase_orders po
            JOIN dbo.suppliers s ON s.id = po.supplier_id
            WHERE po.po_code LIKE N'PO-%'
            ORDER BY po.po_code DESC;
            """;

        return SqlQuery.ListAsync(_connectionString, sql, null,
            r => new PurchaseOrderRow(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4),
                r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5),
                r.GetBoolean(6),
                r.GetInt32(7),
                r.GetDecimal(8),
                r.GetString(9)),
            LoadError, ct);
    }

    /// <summary>Draft orders with their lines (status draft only).</summary>
    public async Task<IReadOnlyList<DraftOrderRow>> ListDraftsAsync(CancellationToken ct = default)
    {
        const string headerSql = """
            SELECT po.id, po.po_code, po.supplier_id, s.name, po.is_urgent, po.promised_at,
                   po.delivery_location, po.delivery_notes,
                   ISNULL(STUFF((SELECT DISTINCT N', ' + rf.repf_code
                                 FROM dbo.purchase_order_lines pl
                                 JOIN dbo.replenishment_lines rl ON rl.id = pl.repf_line_id
                                 JOIN dbo.replenishment_forms rf ON rf.id = rl.repf_id
                                 WHERE pl.po_id = po.id
                                 FOR XML PATH(N'')), 1, 2, N''), N'')
            FROM dbo.purchase_orders po
            JOIN dbo.suppliers s ON s.id = po.supplier_id
            WHERE po.status = N'draft'
            ORDER BY po.po_code DESC;
            """;

        const string lineSql = """
            SELECT pl.id, pl.po_id, pl.item_id, i.name, i.item_code, un.unit_code, pl.ordered_qty_base, ISNULL(pl.unit_price, 0)
            FROM dbo.purchase_order_lines pl
            JOIN dbo.purchase_orders po ON po.id = pl.po_id
            JOIN dbo.inventory_items i ON i.id = pl.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            WHERE po.status = N'draft'
            ORDER BY i.name;
            """;

        IReadOnlyList<DraftHeader> headers = await SqlQuery.ListAsync(_connectionString, headerSql, null,
            r => new DraftHeader(
                r.GetGuid(0),
                r.GetString(1),
                r.GetGuid(2),
                r.GetString(3),
                r.GetBoolean(4),
                r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5),
                r.IsDBNull(6) ? null : r.GetString(6),
                r.IsDBNull(7) ? null : r.GetString(7),
                r.GetString(8)),
            LoadError, ct);

        IReadOnlyList<(Guid PoId, DraftLineRow Line)> lines = await SqlQuery.ListAsync(_connectionString, lineSql, null,
            r => (r.GetGuid(1), new DraftLineRow(
                r.GetGuid(0),
                r.GetGuid(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetDecimal(6),
                r.GetDecimal(7))),
            LoadError, ct);

        return headers.Select(h => new DraftOrderRow(
            h.Id, h.Code, h.SupplierId, h.Supplier, h.IsUrgent, h.ExpectedAt, h.Location, h.Notes, h.RestockForms,
            lines.Where(l => l.PoId == h.Id).Select(l => l.Line).ToList())).ToList();
    }

    public async Task<PurchaseOrderDetail?> GetOrderDetailAsync(Guid poId, CancellationToken ct = default)
    {
        const string headerSql = """
            SELECT po.id, po.po_code, po.status, s.id, s.name, s.email, po.issued_at, po.promised_at,
                   po.delivery_location, po.delivery_notes
            FROM dbo.purchase_orders po
            JOIN dbo.suppliers s ON s.id = po.supplier_id
            WHERE po.id = @id;
            """;

        IReadOnlyList<PurchaseOrderDetail> headers = await SqlQuery.ListAsync(_connectionString, headerSql,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = poId,
            r => new PurchaseOrderDetail(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.GetGuid(3),
                r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5),
                r.IsDBNull(6) ? null : r.GetFieldValue<DateTimeOffset>(6),
                r.IsDBNull(7) ? null : r.GetFieldValue<DateTimeOffset>(7),
                r.IsDBNull(8) ? null : r.GetString(8),
                r.IsDBNull(9) ? null : r.GetString(9),
                Array.Empty<OrderLineRow>(),
                Array.Empty<OrderEventRow>(),
                Array.Empty<OrderChangeRow>()),
            LoadError, ct);

        if (headers.Count == 0)
        {
            return null;
        }

        PurchaseOrderDetail h = headers[0];

        IReadOnlyList<OrderLineRow> lines = await SqlQuery.ListAsync(_connectionString, """
            SELECT pl.id, i.name, i.item_code, un.unit_code, pl.ordered_qty_base, ISNULL(pl.unit_price, 0), pl.status
            FROM dbo.purchase_order_lines pl
            JOIN dbo.inventory_items i ON i.id = pl.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            WHERE pl.po_id = @id
            ORDER BY i.name;
            """,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = poId,
            r => new OrderLineRow(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetDecimal(5), r.GetString(6)),
            LoadError, ct);

        IReadOnlyList<OrderEventRow> events = await SqlQuery.ListAsync(_connectionString, """
            SELECT e.occurred_at, e.event_type, ISNULL(p.full_name, N'System'), e.details_ref
            FROM dbo.purchase_order_events e
            LEFT JOIN dbo.profiles p ON p.id = e.actor_id
            WHERE e.po_id = @id
            ORDER BY e.occurred_at DESC;
            """,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = poId,
            r => new OrderEventRow(
                r.GetFieldValue<DateTimeOffset>(0),
                r.GetString(1),
                r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3)),
            LoadError, ct);

        IReadOnlyList<OrderChangeRow> changes = await SqlQuery.ListAsync(_connectionString, """
            SELECT id, change_type, reason, requested_at, decision, decision_note,
                   proposed_expected, proposed_location, proposed_notes, CASE WHEN applied_at IS NULL THEN 0 ELSE 1 END
            FROM dbo.purchase_order_change_requests
            WHERE po_id = @id
            ORDER BY requested_at DESC;
            """,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = poId,
            r => new OrderChangeRow(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.GetFieldValue<DateTimeOffset>(3),
                r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5),
                r.IsDBNull(6) ? null : DateOnly.FromDateTime(r.GetDateTime(6)),
                r.IsDBNull(7) ? null : r.GetString(7),
                r.IsDBNull(8) ? null : r.GetString(8),
                r.GetInt32(9) == 1),
            LoadError, ct);

        return h with { Lines = lines, Events = events, Changes = changes };
    }

    public Task<IReadOnlyList<SupplierRow>> ListSuppliersAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT id, supplier_code, name, contact_person, phone_number, email, active
            FROM dbo.suppliers
            ORDER BY name;
            """;

        return SqlQuery.ListAsync(_connectionString, sql, null,
            r => new SupplierRow(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5),
                r.GetBoolean(6)),
            LoadError, ct);
    }

    /// <summary>Current offers of one supplier: the latest price per item, only while it is still offered (migration 067).</summary>
    public async Task<IReadOnlyList<SupplierOfferRow>> ListSupplierOffersAsync(Guid supplierId, DateOnly today, CancellationToken ct = default)
    {
        IReadOnlyList<(OfferState Offer, string Name, string Code, string Unit)> rows = await SqlQuery.ListAsync(_connectionString, """
            SELECT si.supplier_id, si.item_id, si.quoted_price, si.effective_from, si.effective_to, i.name, i.item_code, un.unit_code
            FROM dbo.supplier_items si
            JOIN dbo.inventory_items i ON i.id = si.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            WHERE si.supplier_id = @supplierId AND si.quoted_price IS NOT NULL
            ORDER BY i.name, CASE WHEN si.effective_from IS NULL THEN 1 ELSE 0 END, si.effective_from DESC;
            """,
            p => p.Add("@supplierId", SqlDbType.UniqueIdentifier).Value = supplierId,
            r => (ReadOffer(r), r.GetString(5), r.GetString(6), r.GetString(7)),
            LoadError, ct);

        return rows
            .GroupBy(r => r.Offer.ItemId)
            .Select(g => g.First())
            .Where(r => IsCurrent(r.Offer, today))
            .Select(r => new SupplierOfferRow(r.Offer.ItemId, r.Name, r.Code, r.Unit, r.Offer.Price, r.Offer.EffectiveFrom ?? today))
            .ToList();
    }

    public Task<IReadOnlyList<PurchasingItemOption>> ListActiveItemsAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT i.id, i.name, i.item_code, un.unit_code
            FROM dbo.inventory_items i
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            WHERE i.active = 1
            ORDER BY i.name;
            """;

        return SqlQuery.ListAsync(_connectionString, sql, null,
            r => new PurchasingItemOption(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3)),
            LoadError, ct);
    }

    /// <summary>Active suppliers that currently offer every item in the list.</summary>
    public async Task<IReadOnlyList<SupplierOption>> ListEligibleSuppliersAsync(IReadOnlyList<Guid> itemIds, DateOnly today, CancellationToken ct = default)
    {
        IReadOnlyList<SupplierOption> suppliers = await SqlQuery.ListAsync(_connectionString,
            "SELECT id, supplier_code, name FROM dbo.suppliers WHERE active = 1 ORDER BY name;",
            null,
            r => new SupplierOption(r.GetGuid(0), r.GetString(1), r.GetString(2)),
            LoadError, ct);

        await using SqlConnection connection = new(_connectionString);
        await connection.OpenAsync(ct);
        Dictionary<(Guid, Guid), OfferState> offers = await LatestOffersAsync(connection, null, ct);

        return suppliers
            .Where(s => itemIds.All(item => offers.TryGetValue((s.Id, item), out OfferState? o) && IsCurrent(o, today)))
            .ToList();
    }

    public async Task<IReadOnlyList<RestockFormRow>> ListRestockFormsAsync(CancellationToken ct = default)
    {
        return await SqlQuery.ListAsync(_connectionString, """
            SELECT f.id, f.repf_code, f.status, f.submitted_at,
                   (SELECT COUNT(1) FROM dbo.replenishment_lines l WHERE l.repf_id = f.id)
            FROM dbo.replenishment_forms f
            ORDER BY f.created_at DESC;
            """, null,
            r => new RestockFormRow(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.IsDBNull(3) ? null : r.GetFieldValue<DateTimeOffset>(3),
                r.GetInt32(4)),
            LoadError, ct);
    }

    public async Task<RestockFormDetail?> GetRestockFormAsync(Guid formId, CancellationToken ct = default)
    {
        IReadOnlyList<(Guid Id, string Code, string Status)> header = await SqlQuery.ListAsync(_connectionString,
            "SELECT id, repf_code, status FROM dbo.replenishment_forms WHERE id = @id;",
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = formId,
            r => (r.GetGuid(0), r.GetString(1), r.GetString(2)),
            LoadError, ct);

        if (header.Count == 0)
        {
            return null;
        }

        IReadOnlyList<RestockFormLineRow> lines = await SqlQuery.ListAsync(_connectionString, """
            SELECT l.id, i.name, i.item_code, un.unit_code, l.requested_qty_base, l.status, l.item_id
            FROM dbo.replenishment_lines l
            JOIN dbo.inventory_items i ON i.id = l.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            WHERE l.repf_id = @id
            ORDER BY i.name;
            """,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = formId,
            r => new RestockFormLineRow(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetString(5), 0m, r.GetGuid(6)),
            LoadError, ct);

        // Allocated per line: every purchase order allocation counts (web getRepF)
        IReadOnlyList<(Guid LineId, decimal Done)> allocated = await SqlQuery.ListAsync(_connectionString, """
            SELECT a.replenishment_line_id, SUM(a.allocated_qty_base)
            FROM dbo.replenishment_po_allocations a
            JOIN dbo.replenishment_lines l ON l.id = a.replenishment_line_id
            WHERE l.repf_id = @id
            GROUP BY a.replenishment_line_id;
            """,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = formId,
            r => (r.GetGuid(0), r.GetDecimal(1)),
            LoadError, ct);

        IReadOnlyList<RestockFormLineRow> withTotals = lines
            .Select(l => l with { Allocated = allocated.FirstOrDefault(a => a.LineId == l.Id).Done })
            .ToList();

        return new RestockFormDetail(header[0].Id, header[0].Code, header[0].Status, withTotals);
    }

    public Task<IReadOnlyList<PendingChangeRow>> ListPendingChangesAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT c.id, c.po_id, po.po_code, c.change_type, c.reason, c.requested_at
            FROM dbo.purchase_order_change_requests c
            JOIN dbo.purchase_orders po ON po.id = c.po_id
            WHERE c.decision = N'pending'
            ORDER BY c.requested_at DESC;
            """;

        return SqlQuery.ListAsync(_connectionString, sql, null,
            r => new PendingChangeRow(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetFieldValue<DateTimeOffset>(5)),
            LoadError, ct);
    }

    /// <summary>Scores for one item (for the supplier picker). Only current offers are scored.</summary>
    public async Task<IReadOnlyList<SupplierScore>> ScoreSuppliersAsync(Guid itemId, DateOnly today, CancellationToken ct = default)
    {
        await using SqlConnection connection = new(_connectionString);
        await connection.OpenAsync(ct);
        return await ScoreAsync(connection, null, itemId, today, ct);
    }

    // ---------- suppliers ----------

    /// <summary>Creates a supplier with the next SUP-### code. The name must be unique (case and spaces ignored).</summary>
    public Task<Guid> CreateSupplierAsync(string name, string? person, string? phone, string? email, CancellationToken ct = default)
    {
        return WriteAsync(async (connection, transaction) =>
        {
            await RequireUniqueSupplierNameAsync(connection, transaction, name, null, ct);

            string last = await ScalarStringAsync(connection, transaction, """
                SELECT TOP (1) supplier_code FROM dbo.suppliers WHERE supplier_code LIKE N'SUP-%' ORDER BY supplier_code DESC;
                """, null, ct) ?? "SUP-000";
            int number = int.TryParse(new string(last.Where(char.IsDigit).ToArray()), NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
            string code = "SUP-" + (number + 1).ToString("D3", CultureInfo.InvariantCulture);

            Guid id = Guid.NewGuid();
            await using SqlCommand insert = Cmd(connection, transaction, """
                INSERT INTO dbo.suppliers (id, supplier_code, name, contact_person, phone_number, email, contacts, active)
                VALUES (@id, @code, @name, @person, @phone, @email, @contacts, 1);
                """);
            insert.Parameters.AddWithValue("@id", id);
            insert.Parameters.AddWithValue("@code", code);
            insert.Parameters.AddWithValue("@name", name);
            insert.Parameters.AddWithValue("@person", Nullable(person));
            insert.Parameters.AddWithValue("@phone", Nullable(phone));
            insert.Parameters.AddWithValue("@email", Nullable(email));
            insert.Parameters.AddWithValue("@contacts", Nullable(ContactLine(person, phone)));
            await insert.ExecuteNonQueryAsync(ct);
            return id;
        }, ct);
    }

    public Task<bool> UpdateSupplierAsync(Guid supplierId, string name, string? person, string? phone, string? email, bool active, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            await RequireUniqueSupplierNameAsync(connection, transaction, name, supplierId, ct);

            await using SqlCommand update = Cmd(connection, transaction, """
                UPDATE dbo.suppliers
                SET name = @name, contact_person = @person, phone_number = @phone, email = @email,
                    contacts = @contacts, active = @active
                WHERE id = @id;
                """);
            update.Parameters.AddWithValue("@name", name);
            update.Parameters.AddWithValue("@person", Nullable(person));
            update.Parameters.AddWithValue("@phone", Nullable(phone));
            update.Parameters.AddWithValue("@email", Nullable(email));
            update.Parameters.AddWithValue("@contacts", Nullable(ContactLine(person, phone)));
            update.Parameters.AddWithValue("@active", active);
            update.Parameters.AddWithValue("@id", supplierId);

            if (await update.ExecuteNonQueryAsync(ct) == 0)
            {
                throw new DataAccessException("This supplier no longer exists.");
            }

            return true;
        }, ct);
    }

    /// <summary>Saves today's price for one item. Saving again today replaces that price and clears any end date (migration 067).</summary>
    public Task<bool> SetSupplierPriceAsync(Guid supplierId, Guid itemId, decimal price, DateOnly today, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            await RequireActiveSupplierAsync(connection, transaction, supplierId, ct);
            await RequireActiveItemAsync(connection, transaction, itemId, ct);

            await using SqlCommand update = Cmd(connection, transaction, """
                UPDATE dbo.supplier_items
                SET quoted_price = @price, effective_to = NULL
                WHERE supplier_id = @supplierId AND item_id = @itemId AND effective_from = @today;
                """);
            AddDecimal(update.Parameters, "@price", price);
            update.Parameters.AddWithValue("@supplierId", supplierId);
            update.Parameters.AddWithValue("@itemId", itemId);
            update.Parameters.Add("@today", SqlDbType.Date).Value = today.ToDateTime(TimeOnly.MinValue);

            if (await update.ExecuteNonQueryAsync(ct) == 0)
            {
                await using SqlCommand insert = Cmd(connection, transaction, """
                    INSERT INTO dbo.supplier_items (supplier_id, item_id, quoted_price, currency, effective_from)
                    VALUES (@supplierId, @itemId, @price, N'PHP', @today);
                    """);
                insert.Parameters.AddWithValue("@supplierId", supplierId);
                insert.Parameters.AddWithValue("@itemId", itemId);
                AddDecimal(insert.Parameters, "@price", price);
                insert.Parameters.Add("@today", SqlDbType.Date).Value = today.ToDateTime(TimeOnly.MinValue);
                await insert.ExecuteNonQueryAsync(ct);
            }

            return true;
        }, ct);
    }

    /// <summary>Ends the supplier's current offer for an item from yesterday. Past orders and prices are kept.</summary>
    public Task<bool> StopSupplierItemAsync(Guid supplierId, Guid itemId, DateOnly today, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            await using SqlCommand stop = Cmd(connection, transaction, """
                UPDATE dbo.supplier_items
                SET effective_to = @yesterday
                WHERE supplier_id = @supplierId AND item_id = @itemId
                  AND (effective_to IS NULL OR effective_to >= @today);
                """);
            stop.Parameters.Add("@yesterday", SqlDbType.Date).Value = today.AddDays(-1).ToDateTime(TimeOnly.MinValue);
            stop.Parameters.Add("@today", SqlDbType.Date).Value = today.ToDateTime(TimeOnly.MinValue);
            stop.Parameters.AddWithValue("@supplierId", supplierId);
            stop.Parameters.AddWithValue("@itemId", itemId);

            if (await stop.ExecuteNonQueryAsync(ct) == 0)
            {
                throw new DataAccessException("This supplier does not offer this item.");
            }

            await LogAsync(connection, transaction, null, "supplier_item_removed", "supplier", supplierId, ct);
            return true;
        }, ct);
    }

    // ---------- Restock Forms ----------

    /// <summary>
    /// Submits a Restock Form (migration 053). An item already on a submitted or ordered form cannot be added again.
    /// When the submitter can create orders (issue_po) and every item has a current price, draft orders are created here.
    /// </summary>
    public Task<RestockSubmitResult> SubmitRestockFormAsync(Guid userId, IReadOnlyList<(Guid ItemId, decimal Qty)> lines, bool createDrafts, DateOnly today, CancellationToken ct = default)
    {
        return WriteAsync(async (connection, transaction) =>
        {
            var seen = new HashSet<Guid>();

            foreach ((Guid itemId, decimal qty) in lines)
            {
                if (qty <= 0)
                {
                    throw new DataAccessException("Quantity must be greater than zero.");
                }

                if (!seen.Add(itemId))
                {
                    throw new DataAccessException("The same item appears more than once. Remove one of them.");
                }

                await RequireActiveItemAsync(connection, transaction, itemId, ct);

                int open = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                    SELECT COUNT(1) FROM dbo.replenishment_lines rl
                    JOIN dbo.replenishment_forms rf ON rf.id = rl.repf_id
                    WHERE rl.item_id = @itemId AND rf.status IN (N'submitted', N'ordered');
                    """, p => p.AddWithValue("@itemId", itemId), ct), CultureInfo.InvariantCulture);

                if (open > 0)
                {
                    throw new DataAccessException("An item already on an open Restock Form cannot be added again. Wait until that form is completed.");
                }
            }

            object? sequence = await ScalarAsync(connection, transaction, "SELECT NEXT VALUE FOR dbo.repf_code_seq;", null, ct);
            string code = "REPF-" + Convert.ToInt64(sequence, CultureInfo.InvariantCulture).ToString("D4", CultureInfo.InvariantCulture);
            Guid formId = Guid.NewGuid();

            await using (SqlCommand form = Cmd(connection, transaction, """
                INSERT INTO dbo.replenishment_forms (id, repf_code, created_by, status, submitted_at)
                VALUES (@id, @code, @userId, N'submitted', SYSDATETIMEOFFSET());
                """))
            {
                form.Parameters.AddWithValue("@id", formId);
                form.Parameters.AddWithValue("@code", code);
                form.Parameters.AddWithValue("@userId", userId);
                await form.ExecuteNonQueryAsync(ct);
            }

            foreach ((Guid itemId, decimal qty) in lines)
            {
                await using SqlCommand line = Cmd(connection, transaction, """
                    INSERT INTO dbo.replenishment_lines (id, repf_id, item_id, requested_qty_base, status)
                    VALUES (@id, @formId, @itemId, @qty, N'pending');
                    """);
                line.Parameters.AddWithValue("@id", Guid.NewGuid());
                line.Parameters.AddWithValue("@formId", formId);
                line.Parameters.AddWithValue("@itemId", itemId);
                AddDecimal(line.Parameters, "@qty", qty);
                await line.ExecuteNonQueryAsync(ct);
            }

            await LogAsync(connection, transaction, userId, "repf_submitted", "replenishment_form", formId, ct);

            // Migrations 035, 042, 046: procurement is told, except the person who submitted the form.
            await NotificationWriter.NotifyPermissionAsync(connection, transaction, "issue_po", "repf_submitted", "replenishment_form", formId, userId, ct);

            if (!createDrafts)
            {
                return new RestockSubmitResult(formId, code, 0, "Procurement must create the draft orders from this form.");
            }

            foreach ((Guid itemId, _) in lines)
            {
                if ((await ScoreAsync(connection, transaction, itemId, today, ct)).Count == 0)
                {
                    string name = await ScalarStringAsync(connection, transaction,
                        "SELECT name FROM dbo.inventory_items WHERE id = @id;",
                        p => p.AddWithValue("@id", itemId), ct) ?? "an item";

                    // Migration 043 trg_repf_auto_drafts: procurement is told the form needs a supplier price. The form is kept.
                    await NotificationWriter.NotifyPermissionAsync(connection, transaction, "issue_po", "repf_needs_prices", "replenishment_form", formId, null, ct);

                    return new RestockSubmitResult(formId, code, 0,
                        $"No active supplier has a price for {name} yet. Add one under Supplier prices, then create the draft orders.");
                }
            }

            int drafts = await CreateDraftOrdersAsync(connection, transaction, userId, formId, false, today, ct);
            return new RestockSubmitResult(formId, code, drafts, null);
        }, ct);
    }

    /// <summary>
    /// Creates one draft order per best-scored supplier for the form's pending lines (migrations 038 and 041).
    /// Lines that already sit on a live order are skipped.
    /// </summary>
    public Task<int> CreateDraftOrdersAsync(Guid userId, Guid formId, bool urgent, DateOnly today, CancellationToken ct = default)
    {
        return WriteAsync(async (connection, transaction) =>
        {
            return await CreateDraftOrdersAsync(connection, transaction, userId, formId, urgent, today, ct);
        }, ct);
    }

    private static async Task<int> CreateDraftOrdersAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        Guid userId,
        Guid formId,
        bool urgent,
        DateOnly today,
        CancellationToken ct)
    {
        string? status = await ScalarStringAsync(connection, transaction,
            "SELECT status FROM dbo.replenishment_forms WHERE id = @id;",
            p => p.AddWithValue("@id", formId), ct);

        if (status is null)
        {
            throw new DataAccessException("Restock Form not found.");
        }

        if (status != "submitted")
        {
            throw new DataAccessException("Only a submitted Restock Form can be turned into purchase orders.");
        }

        IReadOnlyList<(Guid LineId, Guid ItemId, decimal Qty)> pending = await ListSimpleAsync(connection, transaction, """
            SELECT rl.id, rl.item_id, rl.requested_qty_base
            FROM dbo.replenishment_lines rl
            WHERE rl.repf_id = @id AND rl.status = N'pending'
              AND NOT EXISTS (SELECT 1 FROM dbo.purchase_order_lines pl
                              JOIN dbo.purchase_orders po ON po.id = pl.po_id
                              WHERE pl.repf_line_id = rl.id AND po.status <> N'cancelled')
            ORDER BY rl.id;
            """, formId, r => (r.GetGuid(0), r.GetGuid(1), r.GetDecimal(2)), ct);

        if (pending.Count == 0)
        {
            throw new DataAccessException("Every line of this Restock Form already has an order.");
        }

        var groups = new Dictionary<Guid, List<(Guid LineId, Guid ItemId, decimal Qty, decimal Price)>>();

        foreach ((Guid lineId, Guid itemId, decimal qty) in pending)
        {
            IReadOnlyList<SupplierScore> scores = await ScoreAsync(connection, transaction, itemId, today, ct);
            SupplierScore? best = scores.FirstOrDefault(s => s.Rank == 1);

            if (best is null)
            {
                string name = await ScalarStringAsync(connection, transaction,
                    "SELECT name FROM dbo.inventory_items WHERE id = @id;",
                    p => p.AddWithValue("@id", itemId), ct) ?? "an item";
                throw new DataAccessException($"No active supplier has a price for {name} yet. Add one under Supplier prices.");
            }

            if (!groups.TryGetValue(best.SupplierId, out var list))
            {
                list = new List<(Guid, Guid, decimal, decimal)>();
                groups[best.SupplierId] = list;
            }

            list.Add((lineId, itemId, qty, best.Price));
        }

        int count = 0;

        foreach ((Guid supplierId, var list) in groups)
        {
            int next = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                SELECT ISNULL(MAX(TRY_CAST(SUBSTRING(po_code, 4, 20) AS INT)), 0) + 1
                FROM dbo.purchase_orders WHERE po_code LIKE N'PO-%';
                """, null, ct), CultureInfo.InvariantCulture);
            string code = "PO-" + next.ToString("D4", CultureInfo.InvariantCulture);
            Guid poId = Guid.NewGuid();

            await using (SqlCommand po = Cmd(connection, transaction, """
                INSERT INTO dbo.purchase_orders (id, po_code, supplier_id, status, created_by, is_urgent)
                VALUES (@id, @code, @supplierId, N'draft', @userId, @urgent);
                """))
            {
                po.Parameters.AddWithValue("@id", poId);
                po.Parameters.AddWithValue("@code", code);
                po.Parameters.AddWithValue("@supplierId", supplierId);
                po.Parameters.AddWithValue("@userId", userId);
                po.Parameters.AddWithValue("@urgent", urgent);
                await po.ExecuteNonQueryAsync(ct);
            }

            foreach ((Guid lineId, Guid itemId, decimal qty, decimal price) in list)
            {
                await using SqlCommand line = Cmd(connection, transaction, """
                    INSERT INTO dbo.purchase_order_lines
                        (id, po_id, item_id, ordered_qty_base, unit_price, currency, status, repf_line_id)
                    VALUES (@id, @poId, @itemId, @qty, @price, N'PHP', N'open', @repfLineId);
                    """);
                line.Parameters.AddWithValue("@id", Guid.NewGuid());
                line.Parameters.AddWithValue("@poId", poId);
                line.Parameters.AddWithValue("@itemId", itemId);
                AddDecimal(line.Parameters, "@qty", qty);
                AddDecimal(line.Parameters, "@price", price);
                line.Parameters.AddWithValue("@repfLineId", lineId);
                await line.ExecuteNonQueryAsync(ct);
            }

            await NotificationWriter.NotifyPermissionAsync(connection, transaction, "review_invoice", "purchase_order_draft_for_approval", "purchase_order", poId, null, ct);

            count++;
        }

        await LogAsync(connection, transaction, userId, "draft_orders_created", "replenishment_form", formId, ct);
        return count;
    }

    /// <summary>Finance closes an ordered Restock Form short, with a note (migration 053).</summary>
    public Task<bool> CloseFormShortAsync(Guid userId, Guid formId, string note, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            string? status = await ScalarStringAsync(connection, transaction,
                "SELECT status FROM dbo.replenishment_forms WHERE id = @id;",
                p => p.AddWithValue("@id", formId), ct);

            if (status != "ordered")
            {
                throw new DataAccessException("Only an ordered Restock Form can be closed short.");
            }

            await using SqlCommand close = Cmd(connection, transaction, """
                UPDATE dbo.replenishment_forms
                SET status = N'completed', completed_at = SYSDATETIMEOFFSET(), closed_short = 1, closed_note = @note
                WHERE id = @id;
                """);
            close.Parameters.AddWithValue("@note", note);
            close.Parameters.AddWithValue("@id", formId);
            await close.ExecuteNonQueryAsync(ct);

            await LogAsync(connection, transaction, userId, "form_closed_short", "replenishment_form", formId, ct);
            return true;
        }, ct);
    }

    /// <summary>Open purchase order lines for one item, on orders that have been issued (web listOpenPoLinesForItem).</summary>
    public Task<IReadOnlyList<RestockPoLineOption>> ListOpenPoLinesForItemAsync(Guid itemId, CancellationToken ct = default)
    {
        const string sql = """
            SELECT pl.id, po.po_code, pl.ordered_qty_base
            FROM dbo.purchase_order_lines pl
            JOIN dbo.purchase_orders po ON po.id = pl.po_id
            WHERE pl.item_id = @itemId
              AND po.status IN (N'issued', N'supplier_confirmed', N'partially_delivered')
            ORDER BY po.po_code;
            """;

        return SqlQuery.ListAsync(_connectionString, sql,
            p => p.Add("@itemId", SqlDbType.UniqueIdentifier).Value = itemId,
            r => new RestockPoLineOption(r.GetGuid(0), r.GetString(1), r.GetDecimal(2)),
            LoadError, ct);
    }

    /// <summary>
    /// Allocates part or all of a Restock Form line to an issued purchase order line. Same rules as migration 031 (allocate_repf_line).
    /// Under migration 053 the form never becomes Completed here: it stays Ordered, and Completed comes only from a full receipt.
    /// </summary>
    public Task<bool> AllocateRestockLineAsync(Guid userId, Guid lineId, Guid poLineId, decimal qty, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            Guid itemId;
            decimal requested;
            string lineStatus;
            Guid formId;

            await using (SqlCommand read = Cmd(connection, transaction, """
                SELECT item_id, requested_qty_base, status, repf_id
                FROM dbo.replenishment_lines WITH (UPDLOCK, ROWLOCK)
                WHERE id = @id;
                """))
            {
                read.Parameters.AddWithValue("@id", lineId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    throw new DataAccessException("The Restock Form line was not found.");
                }

                itemId = reader.GetGuid(0);
                requested = reader.GetDecimal(1);
                lineStatus = reader.GetString(2);
                formId = reader.GetGuid(3);
            }

            if (lineStatus == "allocated")
            {
                throw new DataAccessException("This Restock Form line is already fully allocated.");
            }

            Guid poItem;
            string poStatus;

            await using (SqlCommand readPo = Cmd(connection, transaction, """
                SELECT pl.item_id, po.status
                FROM dbo.purchase_order_lines pl
                JOIN dbo.purchase_orders po ON po.id = pl.po_id
                WHERE pl.id = @id;
                """))
            {
                readPo.Parameters.AddWithValue("@id", poLineId);
                await using SqlDataReader poReader = await readPo.ExecuteReaderAsync(ct);
                if (!await poReader.ReadAsync(ct))
                {
                    throw new DataAccessException("The purchase order line was not found.");
                }

                poItem = poReader.GetGuid(0);
                poStatus = poReader.GetString(1);
            }

            if (poItem != itemId)
            {
                throw new DataAccessException("That purchase order line is for a different item.");
            }

            if (poStatus is not ("issued" or "supplier_confirmed" or "partially_delivered"))
            {
                throw new DataAccessException("Choose a purchase order that has been issued.");
            }

            if (qty <= 0)
            {
                throw new DataAccessException("Quantity must be greater than zero.");
            }

            decimal allocatedSoFar = await ScalarDecimalAsync(connection, transaction,
                "SELECT ISNULL(SUM(allocated_qty_base), 0) FROM dbo.replenishment_po_allocations WHERE replenishment_line_id = @id;",
                p => p.AddWithValue("@id", lineId), ct);

            decimal remaining = requested - allocatedSoFar;
            if (qty > remaining)
            {
                throw new DataAccessException($"Quantity is more than the remaining request ({Num(remaining)}).");
            }

            await using (SqlCommand insert = Cmd(connection, transaction, """
                INSERT INTO dbo.replenishment_po_allocations (id, replenishment_line_id, po_line_id, allocated_qty_base)
                VALUES (@id, @lineId, @poLineId, @qty);
                """))
            {
                insert.Parameters.AddWithValue("@id", Guid.NewGuid());
                insert.Parameters.AddWithValue("@lineId", lineId);
                insert.Parameters.AddWithValue("@poLineId", poLineId);
                AddDecimal(insert.Parameters, "@qty", qty);
                await insert.ExecuteNonQueryAsync(ct);
            }

            if (allocatedSoFar + qty >= requested)
            {
                await using SqlCommand markAllocated = Cmd(connection, transaction,
                    "UPDATE dbo.replenishment_lines SET status = N'allocated' WHERE id = @id;");
                markAllocated.Parameters.AddWithValue("@id", lineId);
                await markAllocated.ExecuteNonQueryAsync(ct);
            }

            await LogAsync(connection, transaction, userId, "repf_line_allocated", "replenishment_form", formId, ct);
            return true;
        }, ct);
    }

    // ---------- draft orders ----------

    /// <summary>
    /// Saves a draft: supplier, lines (qty and price), expected date, location, notes, and urgent flag, in one transaction.
    /// The supplier must currently offer every item at the given price rules (migrations 050, 053, 054, 071).
    /// </summary>
    public Task<bool> UpdateDraftAsync(
        Guid userId,
        Guid poId,
        Guid supplierId,
        IReadOnlyList<(Guid LineId, decimal Qty, decimal Price)> lines,
        bool urgent,
        DateOnly expected,
        string? location,
        string? notes,
        DateOnly today,
        CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            await RequireDraftAsync(connection, transaction, poId, ct);
            await RequireActiveSupplierAsync(connection, transaction, supplierId, ct);

            string? cleanLocation = Clean(location);
            string? cleanNotes = Clean(notes);

            if (cleanLocation is { Length: > 120 })
            {
                throw new DataAccessException("Delivery location must be 120 characters or fewer.");
            }

            if (cleanNotes is { Length: > 300 })
            {
                throw new DataAccessException("Notes must be 300 characters or fewer.");
            }

            if (lines.Count == 0)
            {
                throw new DataAccessException(EmptyLinesMessage);
            }

            Dictionary<(Guid, Guid), OfferState> offers = await LatestOffersAsync(connection, transaction, ct);

            foreach ((Guid lineId, decimal qty, decimal price) in lines)
            {
                if (qty <= 0)
                {
                    throw new DataAccessException("Quantity must be greater than zero.");
                }

                if (price <= 0)
                {
                    throw new DataAccessException("Price must be greater than zero.");
                }

                Guid itemId = await LineItemAsync(connection, transaction, lineId, poId, ct);

                if (!offers.TryGetValue((supplierId, itemId), out OfferState? offer) || !IsCurrent(offer, today))
                {
                    throw new DataAccessException("That supplier has no current price for one of the items.");
                }

                await using SqlCommand update = Cmd(connection, transaction, """
                    UPDATE dbo.purchase_order_lines SET ordered_qty_base = @qty, unit_price = @price WHERE id = @id;
                    """);
                AddDecimal(update.Parameters, "@qty", qty);
                AddDecimal(update.Parameters, "@price", price);
                update.Parameters.AddWithValue("@id", lineId);
                await update.ExecuteNonQueryAsync(ct);
            }

            await using (SqlCommand header = Cmd(connection, transaction, """
                UPDATE dbo.purchase_orders
                SET supplier_id = @supplierId,
                    is_urgent = @urgent,
                    promised_at = @expected,
                    delivery_location = @location,
                    delivery_notes = @notes,
                    notes = @notes
                WHERE id = @id;
                """))
            {
                header.Parameters.AddWithValue("@supplierId", supplierId);
                header.Parameters.AddWithValue("@urgent", urgent);
                header.Parameters.AddWithValue("@expected", ExpectedAt(expected));
                header.Parameters.AddWithValue("@location", cleanLocation ?? DefaultLocation);
                header.Parameters.AddWithValue("@notes", (object?)cleanNotes ?? DBNull.Value);
                header.Parameters.AddWithValue("@id", poId);
                await header.ExecuteNonQueryAsync(ct);
            }

            await LogEventAsync(connection, transaction, poId, "draft_edited", userId, null, ct);
            await LogEventAsync(connection, transaction, poId, "draft_details_set", userId, "expected date, location, notes", ct);
            return true;
        }, ct);
    }

    /// <summary>
    /// Finance approves a draft and issues it (migrations 038, 043, 044, 053, 071). A different supplier can be picked first:
    /// it takes its own prices. Approval needs an expected date. Each line is allocated to its Restock Form line.
    /// The order email is queued when the supplier has an email; otherwise the result says Finance must call.
    /// </summary>
    public Task<OrderApprovalResult> ApproveDraftAsync(Guid userId, Guid poId, Guid? pickedSupplierId, DateOnly today, CancellationToken ct = default)
    {
        return WriteAsync(async (connection, transaction) =>
        {
            string code;
            Guid supplierId;
            string? status;
            DateTimeOffset? promised;

            await using (SqlCommand read = Cmd(connection, transaction, """
                SELECT po.po_code, po.supplier_id, po.status, po.promised_at
                FROM dbo.purchase_orders po WITH (UPDLOCK, ROWLOCK)
                WHERE po.id = @id;
                """))
            {
                read.Parameters.AddWithValue("@id", poId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    throw new DataAccessException("Purchase order not found.");
                }

                code = reader.GetString(0);
                supplierId = reader.GetGuid(1);
                status = reader.GetString(2);
                promised = reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3);
            }

            if (status != "draft")
            {
                throw new DataAccessException("This purchase order is no longer a draft.");
            }

            IReadOnlyList<(Guid LineId, Guid ItemId, decimal Qty, Guid? RepfLineId)> lines = await ListSimpleAsync(connection, transaction, """
                SELECT id, item_id, ordered_qty_base, repf_line_id FROM dbo.purchase_order_lines WHERE po_id = @id;
                """, poId, r => (r.GetGuid(0), r.GetGuid(1), r.GetDecimal(2), r.IsDBNull(3) ? (Guid?)null : r.GetGuid(3)), ct);

            if (lines.Count == 0)
            {
                throw new DataAccessException(EmptyLinesMessage);
            }

            Dictionary<(Guid, Guid), OfferState> offers = await LatestOffersAsync(connection, transaction, ct);

            Guid finalSupplier = supplierId;
            if (pickedSupplierId is { } picked && picked != supplierId)
            {
                if (!await IsActiveSupplierAsync(connection, transaction, picked, ct))
                {
                    throw new DataAccessException("Supplier is not active.");
                }

                foreach ((Guid lineId, Guid itemId, _, _) in lines)
                {
                    if (!offers.TryGetValue((picked, itemId), out OfferState? offer) || !IsCurrent(offer, today))
                    {
                        throw new DataAccessException("That supplier has no current price for one of the items.");
                    }

                    await using SqlCommand price = Cmd(connection, transaction, """
                        UPDATE dbo.purchase_order_lines SET unit_price = @price WHERE id = @id;
                        """);
                    AddDecimal(price.Parameters, "@price", offer.Price);
                    price.Parameters.AddWithValue("@id", lineId);
                    await price.ExecuteNonQueryAsync(ct);
                }

                finalSupplier = picked;
                await using SqlCommand setSupplier = Cmd(connection, transaction,
                    "UPDATE dbo.purchase_orders SET supplier_id = @supplierId WHERE id = @id;");
                setSupplier.Parameters.AddWithValue("@supplierId", picked);
                setSupplier.Parameters.AddWithValue("@id", poId);
                await setSupplier.ExecuteNonQueryAsync(ct);

                await LogEventAsync(connection, transaction, poId, "supplier_picked_by_finance", userId, "Finance picked this supplier", ct);
            }

            // Migration 071: the final supplier must currently offer every item
            foreach ((Guid _, Guid itemId, _, _) in lines)
            {
                if (!offers.TryGetValue((finalSupplier, itemId), out OfferState? offer) || !IsCurrent(offer, today))
                {
                    string name = await ScalarStringAsync(connection, transaction,
                        "SELECT name FROM dbo.inventory_items WHERE id = @id;",
                        p => p.AddWithValue("@id", itemId), ct) ?? "an item";
                    throw new DataAccessException($"This supplier does not currently offer {name} (no current price). Choose a supplier that offers every item on the order.");
                }
            }

            if (promised is null)
            {
                throw new DataAccessException("Set the expected delivery date before approving this order.");
            }

            await using (SqlCommand issue = Cmd(connection, transaction, """
                UPDATE dbo.purchase_orders SET status = N'issued', issued_at = SYSDATETIMEOFFSET() WHERE id = @id;
                """))
            {
                issue.Parameters.AddWithValue("@id", poId);
                await issue.ExecuteNonQueryAsync(ct);
            }

            await LogEventAsync(connection, transaction, poId, "issued", userId, "approved by Finance", ct);

            var affectedForms = new HashSet<Guid>();

            foreach ((Guid lineId, Guid _, decimal qty, Guid? repfLineId) in lines)
            {
                if (repfLineId is not { } rl)
                {
                    continue;
                }

                decimal requested = await ScalarDecimalAsync(connection, transaction,
                    "SELECT requested_qty_base FROM dbo.replenishment_lines WHERE id = @id;",
                    p => p.AddWithValue("@id", rl), ct);

                decimal covered = await ScalarDecimalAsync(connection, transaction, """
                    SELECT ISNULL(SUM(a.allocated_qty_base), 0)
                    FROM dbo.replenishment_po_allocations a
                    JOIN dbo.purchase_order_lines pl2 ON pl2.id = a.po_line_id
                    JOIN dbo.purchase_orders po2 ON po2.id = pl2.po_id
                    WHERE a.replenishment_line_id = @id AND po2.status <> N'cancelled';
                    """, p => p.AddWithValue("@id", rl), ct);

                if (qty > requested - covered)
                {
                    throw new DataAccessException("A Restock Form line is already covered by another order that is not cancelled.");
                }

                await using (SqlCommand alloc = Cmd(connection, transaction, """
                    INSERT INTO dbo.replenishment_po_allocations (id, replenishment_line_id, po_line_id, allocated_qty_base)
                    VALUES (@id, @repfLine, @poLine, @qty);
                    """))
                {
                    alloc.Parameters.AddWithValue("@id", Guid.NewGuid());
                    alloc.Parameters.AddWithValue("@repfLine", rl);
                    alloc.Parameters.AddWithValue("@poLine", lineId);
                    AddDecimal(alloc.Parameters, "@qty", qty);
                    await alloc.ExecuteNonQueryAsync(ct);
                }

                await using (SqlCommand allocated = Cmd(connection, transaction,
                    "UPDATE dbo.replenishment_lines SET status = N'allocated' WHERE id = @id;"))
                {
                    allocated.Parameters.AddWithValue("@id", rl);
                    await allocated.ExecuteNonQueryAsync(ct);
                }

                affectedForms.Add(await ScalarGuidAsync(connection, transaction,
                    "SELECT repf_id FROM dbo.replenishment_lines WHERE id = @id;",
                    p => p.AddWithValue("@id", rl), ct));
            }

            // A form becomes Ordered once every line is allocated (migration 053 keeps it Ordered until receipt)
            foreach (Guid formId in affectedForms)
            {
                await using SqlCommand ordered = Cmd(connection, transaction, """
                    UPDATE dbo.replenishment_forms SET status = N'ordered'
                    WHERE id = @id AND status = N'submitted'
                      AND NOT EXISTS (SELECT 1 FROM dbo.replenishment_lines x
                                      WHERE x.repf_id = @id AND x.status NOT IN (N'allocated', N'cancelled'));
                    """);
                ordered.Parameters.AddWithValue("@id", formId);
                await ordered.ExecuteNonQueryAsync(ct);
            }

            bool queued = await EnqueueOrderEmailAsync(connection, transaction, poId, "order", ct);

            // Migration 053: no supplier email on file, so review_invoice holders are asked to call the supplier.
            // The order email is queued only when the supplier has an email (queued = false means no email).
            if (!queued)
            {
                await NotificationWriter.NotifyPermissionAsync(connection, transaction, "review_invoice", "purchase_order_call_supplier", "purchase_order", poId, null, ct);
            }
            string supplierName = await ScalarStringAsync(connection, transaction,
                "SELECT name FROM dbo.suppliers WHERE id = @id;",
                p => p.AddWithValue("@id", finalSupplier), ct) ?? string.Empty;

            return new OrderApprovalResult(code, supplierName, queued);
        }, ct);
    }

    /// <summary>
    /// Discards a draft (migration 071). Only drafts whose Restock Form lines are still pending can be discarded.
    /// Those lines are cancelled, and a form with no live lines is cancelled too. Nothing is deleted.
    /// </summary>
    public Task<bool> DiscardDraftAsync(Guid userId, Guid poId, string reason, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            await RequireDraftAsync(connection, transaction, poId, ct);

            int used = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                SELECT COUNT(1) FROM dbo.purchase_order_lines pl
                JOIN dbo.replenishment_lines rl ON rl.id = pl.repf_line_id
                WHERE pl.po_id = @id AND rl.status <> N'pending';
                """, p => p.AddWithValue("@id", poId), ct), CultureInfo.InvariantCulture);

            if (used > 0)
            {
                throw new DataAccessException("This draft cannot be discarded: some of its Restock Form items are already allocated or received.");
            }

            await using (SqlCommand cancel = Cmd(connection, transaction,
                "UPDATE dbo.purchase_orders SET status = N'cancelled' WHERE id = @id;"))
            {
                cancel.Parameters.AddWithValue("@id", poId);
                await cancel.ExecuteNonQueryAsync(ct);
            }

            IReadOnlyList<Guid> repfLines = await ListSimpleAsync(connection, transaction, """
                SELECT repf_line_id FROM dbo.purchase_order_lines WHERE po_id = @id AND repf_line_id IS NOT NULL;
                """, poId, r => r.GetGuid(0), ct);

            var forms = new HashSet<Guid>();
            foreach (Guid lineId in repfLines)
            {
                await using SqlCommand cancelLine = Cmd(connection, transaction,
                    "UPDATE dbo.replenishment_lines SET status = N'cancelled' WHERE id = @id;");
                cancelLine.Parameters.AddWithValue("@id", lineId);
                await cancelLine.ExecuteNonQueryAsync(ct);

                forms.Add(await ScalarGuidAsync(connection, transaction,
                    "SELECT repf_id FROM dbo.replenishment_lines WHERE id = @id;",
                    p => p.AddWithValue("@id", lineId), ct));
            }

            foreach (Guid formId in forms)
            {
                await using SqlCommand formCancel = Cmd(connection, transaction, """
                    UPDATE dbo.replenishment_forms SET status = N'cancelled'
                    WHERE id = @id
                      AND NOT EXISTS (SELECT 1 FROM dbo.replenishment_lines x WHERE x.repf_id = @id AND x.status <> N'cancelled');
                    """);
                formCancel.Parameters.AddWithValue("@id", formId);
                await formCancel.ExecuteNonQueryAsync(ct);
            }

            await LogEventAsync(connection, transaction, poId, "draft_discarded", userId, reason.Trim(), ct);
            await LogAsync(connection, transaction, userId, "draft_discarded_restock_items_cancelled", "purchase_order", poId, ct);
            return true;
        }, ct);
    }

    /// <summary>Records that the supplier confirmed an issued order (migration 023).</summary>
    public Task<bool> RecordSupplierConfirmationAsync(Guid userId, Guid poId, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            await using SqlCommand command = Cmd(connection, transaction, """
                UPDATE dbo.purchase_orders SET status = N'supplier_confirmed'
                WHERE id = @id AND status = N'issued';
                """);
            command.Parameters.AddWithValue("@id", poId);

            if (await command.ExecuteNonQueryAsync(ct) == 0)
            {
                throw new DataAccessException("This purchase order is not waiting for supplier confirmation.");
            }

            await LogEventAsync(connection, transaction, poId, "supplier_confirmed", userId, null, ct);

            List<Guid> everyone = new();
            await using (SqlCommand active = Cmd(connection, transaction, "SELECT id FROM dbo.profiles WHERE account_status = N'active';"))
            await using (SqlDataReader activeReader = await active.ExecuteReaderAsync(ct))
            {
                while (await activeReader.ReadAsync(ct))
                {
                    everyone.Add(activeReader.GetGuid(0));
                }
            }

            await NotificationWriter.InsertAsync(connection, transaction, everyone, "purchase_order_confirmed", "purchase_order", poId, ct);
            return true;
        }, ct);
    }

    // ---------- change requests (migrations 025, 029, 064) ----------

    public Task<bool> RequestChangeAsync(
        Guid userId,
        Guid poId,
        string changeType,
        string reason,
        DateOnly? expected,
        string? location,
        string? notes,
        CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            string? status = await ScalarStringAsync(connection, transaction,
                "SELECT status FROM dbo.purchase_orders WHERE id = @id;",
                p => p.AddWithValue("@id", poId), ct);

            if (status is null)
            {
                throw new DataAccessException("Purchase order not found.");
            }

            if (status is "draft" or "closed" or "cancelled")
            {
                throw new DataAccessException("This purchase order cannot be changed in its current status.");
            }

            if (changeType == "cancellation" && status is not ("issued" or "supplier_confirmed"))
            {
                throw new DataAccessException("A cancellation is only allowed before goods are delivered.");
            }

            string? cleanLocation = Clean(location);
            string? cleanNotes = Clean(notes);

            if (changeType == "details")
            {
                if (expected is null && cleanLocation is null && cleanNotes is null)
                {
                    throw new DataAccessException("Change at least one of expected date, delivery location, or notes.");
                }

                if (cleanLocation is { Length: > 120 })
                {
                    throw new DataAccessException("Delivery location can be up to 120 characters.");
                }

                if (cleanNotes is { Length: > 300 })
                {
                    throw new DataAccessException("Notes can be up to 300 characters.");
                }
            }

            int pending = Convert.ToInt32(await ScalarAsync(connection, transaction,
                "SELECT COUNT(1) FROM dbo.purchase_order_change_requests WHERE po_id = @id AND decision = N'pending';",
                p => p.AddWithValue("@id", poId), ct), CultureInfo.InvariantCulture);

            if (pending > 0)
            {
                throw new DataAccessException("This order already has a change waiting for the Finance Manager.");
            }

            await using (SqlCommand insert = Cmd(connection, transaction, """
                INSERT INTO dbo.purchase_order_change_requests
                    (id, po_id, change_type, reason, requested_by, proposed_expected, proposed_location, proposed_notes)
                VALUES (@id, @poId, @type, @reason, @userId, @expected, @location, @notes);
                """))
            {
                insert.Parameters.AddWithValue("@id", Guid.NewGuid());
                insert.Parameters.AddWithValue("@poId", poId);
                insert.Parameters.AddWithValue("@type", changeType);
                insert.Parameters.AddWithValue("@reason", reason.Trim());
                insert.Parameters.AddWithValue("@userId", userId);
                insert.Parameters.Add("@expected", SqlDbType.Date).Value = changeType == "details" && expected is { } e
                    ? (object)e.ToDateTime(TimeOnly.MinValue)
                    : DBNull.Value;
                insert.Parameters.AddWithValue("@location", changeType == "details" ? (object?)cleanLocation ?? DBNull.Value : DBNull.Value);
                insert.Parameters.AddWithValue("@notes", changeType == "details" ? (object?)cleanNotes ?? DBNull.Value : DBNull.Value);
                await insert.ExecuteNonQueryAsync(ct);
            }

            await NotificationWriter.NotifyPermissionAsync(connection, transaction, "review_invoice", "purchase_order_change_requested", "purchase_order", poId, null, ct);
            await LogEventAsync(connection, transaction, poId, "change_requested", userId, changeType, ct);
            return true;
        }, ct);
    }

    /// <summary>Finance approves or rejects a change. Approved cancellation cancels the order; approved details update it and queue an email.</summary>
    public Task<bool> DecideChangeAsync(Guid userId, Guid requestId, bool approve, string? note, DateOnly today, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            Guid poId;
            string changeType;
            DateOnly? expected;
            string? location;
            string? proposedNotes;
            Guid? requestedBy;

            await using (SqlCommand read = Cmd(connection, transaction, """
                SELECT po_id, change_type, proposed_expected, proposed_location, proposed_notes, requested_by
                FROM dbo.purchase_order_change_requests WITH (UPDLOCK, ROWLOCK)
                WHERE id = @id AND decision = N'pending';
                """))
            {
                read.Parameters.AddWithValue("@id", requestId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    throw new DataAccessException("This change request is not pending.");
                }

                poId = reader.GetGuid(0);
                changeType = reader.GetString(1);
                expected = reader.IsDBNull(2) ? null : DateOnly.FromDateTime(reader.GetDateTime(2));
                location = reader.IsDBNull(3) ? null : reader.GetString(3);
                proposedNotes = reader.IsDBNull(4) ? null : reader.GetString(4);
                requestedBy = reader.IsDBNull(5) ? null : reader.GetGuid(5);
            }

            // An approver may decide their own change request. The requester stays on the request row for the audit trail.

            string? status = await ScalarStringAsync(connection, transaction,
                "SELECT status FROM dbo.purchase_orders WHERE id = @id;",
                p => p.AddWithValue("@id", poId), ct);

            if (approve && changeType == "cancellation" && status is not ("issued" or "supplier_confirmed"))
            {
                throw new DataAccessException("The order has moved on, so this cancellation can no longer be approved.");
            }

            if (approve && changeType == "details" && status is not ("issued" or "supplier_confirmed" or "partially_delivered"))
            {
                throw new DataAccessException("The order has moved on, so these details can no longer be changed.");
            }

            await using (SqlCommand decide = Cmd(connection, transaction, """
                UPDATE dbo.purchase_order_change_requests
                SET decision = @decision, decided_by = @userId, decided_at = SYSDATETIMEOFFSET(), decision_note = @note
                WHERE id = @id;
                """))
            {
                decide.Parameters.AddWithValue("@decision", approve ? "approved" : "rejected");
                decide.Parameters.AddWithValue("@userId", userId);
                decide.Parameters.AddWithValue("@note", (object?)Clean(note) ?? DBNull.Value);
                decide.Parameters.AddWithValue("@id", requestId);
                await decide.ExecuteNonQueryAsync(ct);
            }

            if (approve && changeType == "cancellation")
            {
                await using SqlCommand cancel = Cmd(connection, transaction,
                    "UPDATE dbo.purchase_orders SET status = N'cancelled' WHERE id = @id;");
                cancel.Parameters.AddWithValue("@id", poId);
                await cancel.ExecuteNonQueryAsync(ct);
            }

            if (approve && changeType == "details")
            {
                await using SqlCommand details = Cmd(connection, transaction, """
                    UPDATE dbo.purchase_orders
                    SET promised_at = ISNULL(@expected, promised_at),
                        delivery_location = ISNULL(@location, delivery_location),
                        delivery_notes = ISNULL(@notes, delivery_notes)
                    WHERE id = @id;
                    """);
                details.Parameters.AddWithValue("@expected", expected is { } e ? (object)ExpectedAt(e) : DBNull.Value);
                details.Parameters.AddWithValue("@location", (object?)location ?? DBNull.Value);
                details.Parameters.AddWithValue("@notes", (object?)proposedNotes ?? DBNull.Value);
                details.Parameters.AddWithValue("@id", poId);
                await details.ExecuteNonQueryAsync(ct);

                await LogEventAsync(connection, transaction, poId, "details_changed", userId, "expected date, location or notes changed", ct);
                await EnqueueOrderEmailAsync(connection, transaction, poId, "update", ct);
            }

            await NotificationWriter.NotifyUserAsync(connection, transaction, requestedBy, approve ? "purchase_order_change_approved" : "purchase_order_change_rejected", "purchase_order", poId, ct);
            await LogEventAsync(connection, transaction, poId, approve ? "change_approved" : "change_rejected", userId, changeType, ct);
            return true;
        }, ct);
    }

    /// <summary>Applies an approved amendment: new quantities and prices, never below what was already accepted (migration 029).</summary>
    public Task<bool> ApplyAmendmentAsync(Guid userId, Guid requestId, IReadOnlyList<(Guid LineId, decimal Qty, decimal Price)> lines, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            Guid poId;

            await using (SqlCommand read = Cmd(connection, transaction, """
                SELECT po_id FROM dbo.purchase_order_change_requests
                WHERE id = @id AND change_type = N'amendment' AND decision = N'approved' AND applied_at IS NULL;
                """))
            {
                read.Parameters.AddWithValue("@id", requestId);
                object? value = await read.ExecuteScalarAsync(ct);
                if (value is not Guid found)
                {
                    throw new DataAccessException("No approved amendment is waiting to be applied.");
                }

                poId = found;
            }

            string? status = await ScalarStringAsync(connection, transaction,
                "SELECT status FROM dbo.purchase_orders WHERE id = @id;",
                p => p.AddWithValue("@id", poId), ct);

            if (status is not ("issued" or "supplier_confirmed"))
            {
                throw new DataAccessException("Amendments can only be applied to issued or confirmed orders.");
            }

            if (lines.Count == 0)
            {
                throw new DataAccessException("No lines to change.");
            }

            foreach ((Guid lineId, decimal qty, decimal price) in lines)
            {
                if (qty <= 0)
                {
                    throw new DataAccessException("Quantity must be greater than zero.");
                }

                if (price < 0)
                {
                    throw new DataAccessException("Price must be zero or more.");
                }

                await LineItemAsync(connection, transaction, lineId, poId, ct);

                decimal accepted = await ScalarDecimalAsync(connection, transaction,
                    "SELECT ISNULL(SUM(qty_accepted_base), 0) FROM dbo.delivery_lines WHERE po_line_id = @id;",
                    p => p.AddWithValue("@id", lineId), ct);

                if (qty < accepted)
                {
                    throw new DataAccessException($"Quantity cannot be less than what was already accepted ({accepted.ToString("#,##0.####", CultureInfo.InvariantCulture)}).");
                }

                await using SqlCommand update = Cmd(connection, transaction,
                    "UPDATE dbo.purchase_order_lines SET ordered_qty_base = @qty, unit_price = @price WHERE id = @id;");
                AddDecimal(update.Parameters, "@qty", qty);
                AddDecimal(update.Parameters, "@price", price);
                update.Parameters.AddWithValue("@id", lineId);
                await update.ExecuteNonQueryAsync(ct);
            }

            await using (SqlCommand mark = Cmd(connection, transaction,
                "UPDATE dbo.purchase_order_change_requests SET applied_at = SYSDATETIMEOFFSET() WHERE id = @id;"))
            {
                mark.Parameters.AddWithValue("@id", requestId);
                await mark.ExecuteNonQueryAsync(ct);
            }

            await LogEventAsync(connection, transaction, poId, "amendment_applied", userId, null, ct);
            return true;
        }, ct);
    }

    // ---------- shared helpers ----------

    private static async Task<bool> EnqueueOrderEmailAsync(SqlConnection connection, SqlTransaction transaction, Guid poId, string kind, CancellationToken ct)
    {
        await using SqlCommand read = Cmd(connection, transaction, """
            SELECT po.po_code, po.promised_at, po.delivery_location, po.delivery_notes,
                   s.name, s.email, s.contact_person
            FROM dbo.purchase_orders po
            JOIN dbo.suppliers s ON s.id = po.supplier_id
            WHERE po.id = @id;
            """);
        read.Parameters.AddWithValue("@id", poId);

        string code;
        DateTimeOffset? promised;
        string? location;
        string? deliveryNotes;
        string supplierName;
        string? supplierEmail;
        string? contactPerson;

        await using (SqlDataReader reader = await read.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct))
            {
                return false;
            }

            code = reader.GetString(0);
            promised = reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1);
            location = reader.IsDBNull(2) ? null : reader.GetString(2);
            deliveryNotes = reader.IsDBNull(3) ? null : reader.GetString(3);
            supplierName = reader.GetString(4);
            supplierEmail = reader.IsDBNull(5) ? null : reader.GetString(5);
            contactPerson = reader.IsDBNull(6) ? null : reader.GetString(6);
        }

        if (string.IsNullOrWhiteSpace(supplierEmail))
        {
            return false;
        }

        IReadOnlyList<(string Name, decimal Qty, string Unit, decimal Price)> items = await ListSimpleAsync(connection, transaction, """
            SELECT i.name, pl.ordered_qty_base, ISNULL(un.unit_code, N''), ISNULL(pl.unit_price, 0)
            FROM dbo.purchase_order_lines pl
            JOIN dbo.inventory_items i ON i.id = pl.item_id
            LEFT JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            WHERE pl.po_id = @id
            ORDER BY i.name;
            """, poId, r => (r.GetString(0), r.GetDecimal(1), r.GetString(2), r.GetDecimal(3)), ct);

        decimal total = items.Sum(i => i.Qty * i.Price);
        string itemLines = items.Count == 0
            ? "- (none)"
            : string.Join("\n", items.Select(i =>
                $"- {i.Name}: {Num(i.Qty)} {i.Unit} at PHP {i.Price.ToString("#,##0.00", CultureInfo.InvariantCulture)} each"));

        string when = promised is { } p
            ? p.ToOffset(TimeSpan.FromHours(8)).ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)
            : "to be confirmed";

        string subject = kind == "reminder"
            ? "Reminder: please confirm purchase order " + code
            : "Purchase order " + code + " from Tropascape Café";

        string opening = kind == "reminder"
            ? $"We have not yet received your confirmation of purchase order {code}. Please confirm by replying to this email."
            : $"Please find our purchase order {code} below. Kindly confirm by replying to this email.";

        string body = $"Dear {contactPerson ?? supplierName},\n\n{opening}\n\nItems:\n{itemLines}\n\n"
            + $"Total: PHP {total.ToString("#,##0.00", CultureInfo.InvariantCulture)}\n"
            + $"Expected delivery: {when}\n"
            + $"Deliver to: {location ?? DefaultLocation}\n"
            + (string.IsNullOrWhiteSpace(deliveryNotes) ? string.Empty : $"Notes: {deliveryNotes}\n")
            + "\nThank you,\nTropascape Café";

        await using SqlCommand queue = Cmd(connection, transaction, """
            INSERT INTO dbo.email_outbox (id, po_id, kind, to_email, subject, body)
            VALUES (@id, @poId, @kind, @to, @subject, @body);
            """);
        queue.Parameters.AddWithValue("@id", Guid.NewGuid());
        queue.Parameters.AddWithValue("@poId", poId);
        queue.Parameters.AddWithValue("@kind", kind);
        queue.Parameters.AddWithValue("@to", supplierEmail.Trim().ToLowerInvariant());
        queue.Parameters.AddWithValue("@subject", subject);
        queue.Parameters.AddWithValue("@body", body);
        await queue.ExecuteNonQueryAsync(ct);
        return true;
    }

    /// <summary>Latest offer per supplier and item, before any end-date filter (migration 041 and 044 rules).</summary>
    private static async Task<Dictionary<(Guid, Guid), OfferState>> LatestOffersAsync(SqlConnection connection, SqlTransaction? transaction, CancellationToken ct)
    {
        const string sql = """
            SELECT supplier_id, item_id, quoted_price, effective_from, effective_to
            FROM dbo.supplier_items
            WHERE quoted_price IS NOT NULL
            ORDER BY supplier_id, item_id, CASE WHEN effective_from IS NULL THEN 1 ELSE 0 END, effective_from DESC;
            """;

        var map = new Dictionary<(Guid, Guid), OfferState>();

        await using SqlCommand command = Cmd(connection, transaction, sql);
        await using SqlDataReader reader = await command.ExecuteReaderAsync(ct);

        while (await reader.ReadAsync(ct))
        {
            var key = (reader.GetGuid(0), reader.GetGuid(1));
            if (!map.ContainsKey(key))
            {
                map[key] = new OfferState(
                    key.Item1,
                    key.Item2,
                    reader.GetDecimal(2),
                    reader.IsDBNull(3) ? null : DateOnly.FromDateTime(reader.GetDateTime(3)),
                    reader.IsDBNull(4) ? null : DateOnly.FromDateTime(reader.GetDateTime(4)));
            }
        }

        return map;
    }

    /// <summary>Scores each active supplier that currently offers the item. Lowest price scores 100; rank 1 is the default.</summary>
    private static async Task<IReadOnlyList<SupplierScore>> ScoreAsync(SqlConnection connection, SqlTransaction? transaction, Guid itemId, DateOnly today, CancellationToken ct)
    {
        IReadOnlyList<(OfferState Offer, string Name)> rows = await ListSimpleAsync(connection, transaction, """
            SELECT si.supplier_id, si.item_id, si.quoted_price, si.effective_from, si.effective_to, s.name
            FROM dbo.supplier_items si
            JOIN dbo.suppliers s ON s.id = si.supplier_id AND s.active = 1
            WHERE si.item_id = @id AND si.quoted_price IS NOT NULL AND si.quoted_price > 0
            ORDER BY si.supplier_id, CASE WHEN si.effective_from IS NULL THEN 1 ELSE 0 END, si.effective_from DESC;
            """, itemId, r => (ReadOffer(r), r.GetString(5)), ct);

        var current = rows
            .GroupBy(r => r.Offer.SupplierId)
            .Select(g => g.First())
            .Where(r => IsCurrent(r.Offer, today))
            .ToList();

        if (current.Count == 0)
        {
            return Array.Empty<SupplierScore>();
        }

        decimal min = current.Min(r => r.Offer.Price);

        return current
            .Select(r => new
            {
                r.Offer.SupplierId,
                r.Name,
                Price = r.Offer.Price,
                Score = Math.Round(min / r.Offer.Price * 100m, 2, MidpointRounding.AwayFromZero),
            })
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Price)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .Select((x, index) => new SupplierScore(x.SupplierId, x.Name, x.Price, x.Score, index + 1))
            .ToList();
    }

    private static OfferState ReadOffer(SqlDataReader r) => new(
        r.GetGuid(0),
        r.GetGuid(1),
        r.GetDecimal(2),
        r.IsDBNull(3) ? null : DateOnly.FromDateTime(r.GetDateTime(3)),
        r.IsDBNull(4) ? null : DateOnly.FromDateTime(r.GetDateTime(4)));

    private static bool IsCurrent(OfferState offer, DateOnly today)
    {
        return offer.Price > 0 && (offer.EffectiveTo is null || offer.EffectiveTo >= today);
    }

    private static async Task RequireDraftAsync(SqlConnection connection, SqlTransaction transaction, Guid poId, CancellationToken ct)
    {
        string? status = await ScalarStringAsync(connection, transaction,
            "SELECT status FROM dbo.purchase_orders WITH (UPDLOCK, ROWLOCK) WHERE id = @id;",
            p => p.AddWithValue("@id", poId), ct);

        if (status is null)
        {
            throw new DataAccessException("Purchase order not found.");
        }

        if (status != "draft")
        {
            throw new DataAccessException("Only a draft can be changed.");
        }
    }

    private static async Task RequireActiveSupplierAsync(SqlConnection connection, SqlTransaction transaction, Guid supplierId, CancellationToken ct)
    {
        if (!await IsActiveSupplierAsync(connection, transaction, supplierId, ct))
        {
            throw new DataAccessException("Supplier is not active.");
        }
    }

    private static async Task<bool> IsActiveSupplierAsync(SqlConnection connection, SqlTransaction transaction, Guid supplierId, CancellationToken ct)
    {
        object? value = await ScalarAsync(connection, transaction,
            "SELECT active FROM dbo.suppliers WHERE id = @id;",
            p => p.AddWithValue("@id", supplierId), ct);
        return value is bool active && active;
    }

    private static async Task RequireActiveItemAsync(SqlConnection connection, SqlTransaction transaction, Guid itemId, CancellationToken ct)
    {
        object? value = await ScalarAsync(connection, transaction,
            "SELECT active FROM dbo.inventory_items WHERE id = @id;",
            p => p.AddWithValue("@id", itemId), ct);

        if (value is not bool active || !active)
        {
            throw new DataAccessException("Item not found or inactive.");
        }
    }

    private static async Task RequireUniqueSupplierNameAsync(SqlConnection connection, SqlTransaction transaction, string name, Guid? excludeId, CancellationToken ct)
    {
        object? value = await ScalarAsync(connection, transaction, """
            SELECT TOP (1) 1 FROM dbo.suppliers
            WHERE LOWER(LTRIM(RTRIM(name))) = LOWER(LTRIM(RTRIM(@name)))
              AND (@id IS NULL OR id <> @id);
            """, p =>
            {
                p.AddWithValue("@name", name);
                p.AddWithValue("@id", (object?)excludeId ?? DBNull.Value);
            }, ct);

        if (value is not null)
        {
            throw new DataAccessException(DuplicateName);
        }
    }

    /// <summary>The item on a PO line, after checking the line belongs to the order.</summary>
    private static async Task<Guid> LineItemAsync(SqlConnection connection, SqlTransaction transaction, Guid lineId, Guid poId, CancellationToken ct)
    {
        object? value = await ScalarAsync(connection, transaction,
            "SELECT item_id FROM dbo.purchase_order_lines WHERE id = @id AND po_id = @poId;",
            p =>
            {
                p.AddWithValue("@id", lineId);
                p.AddWithValue("@poId", poId);
            }, ct);

        return value is Guid item
            ? item
            : throw new DataAccessException("A line does not belong to this order.");
    }

    private static async Task LogEventAsync(SqlConnection connection, SqlTransaction transaction, Guid poId, string type, Guid? actorId, string? detail, CancellationToken ct)
    {
        await using SqlCommand command = Cmd(connection, transaction, """
            INSERT INTO dbo.purchase_order_events (id, po_id, event_type, actor_id, details_ref)
            VALUES (@id, @poId, @type, @actorId, @detail);
            """);
        command.Parameters.AddWithValue("@id", Guid.NewGuid());
        command.Parameters.AddWithValue("@poId", poId);
        command.Parameters.AddWithValue("@type", type);
        command.Parameters.AddWithValue("@actorId", (object?)actorId ?? DBNull.Value);
        command.Parameters.AddWithValue("@detail", (object?)detail ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task LogAsync(SqlConnection connection, SqlTransaction transaction, Guid? actorId, string action, string entityType, Guid entityId, CancellationToken ct)
    {
        await using SqlCommand command = Cmd(connection, transaction, """
            INSERT INTO dbo.activity_logs (actor_id, action, entity_type, entity_id)
            VALUES (@actorId, @action, @entityType, @entityId);
            """);
        command.Parameters.AddWithValue("@actorId", (object?)actorId ?? DBNull.Value);
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@entityType", entityType);
        command.Parameters.AddWithValue("@entityId", entityId);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<IReadOnlyList<T>> ListSimpleAsync<T>(
        SqlConnection connection,
        SqlTransaction? transaction,
        string sql,
        Guid id,
        Func<SqlDataReader, T> map,
        CancellationToken ct)
    {
        await using SqlCommand command = Cmd(connection, transaction, sql);
        command.Parameters.AddWithValue("@id", id);
        var rows = new List<T>();
        await using SqlDataReader reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    private static async Task<object?> ScalarAsync(SqlConnection connection, SqlTransaction? transaction, string sql, Action<SqlParameterCollection>? add, CancellationToken ct)
    {
        await using SqlCommand command = Cmd(connection, transaction, sql);
        add?.Invoke(command.Parameters);
        return await command.ExecuteScalarAsync(ct);
    }

    private static async Task<string?> ScalarStringAsync(SqlConnection connection, SqlTransaction? transaction, string sql, Action<SqlParameterCollection>? add, CancellationToken ct)
    {
        return await ScalarAsync(connection, transaction, sql, add, ct) as string;
    }

    private static async Task<Guid> ScalarGuidAsync(SqlConnection connection, SqlTransaction transaction, string sql, Action<SqlParameterCollection> add, CancellationToken ct)
    {
        object? value = await ScalarAsync(connection, transaction, sql, add, ct);
        return value is Guid id ? id : throw new DataAccessException(SaveError);
    }

    private static async Task<decimal> ScalarDecimalAsync(SqlConnection connection, SqlTransaction transaction, string sql, Action<SqlParameterCollection> add, CancellationToken ct)
    {
        object? value = await ScalarAsync(connection, transaction, sql, add, ct);
        return Convert.ToDecimal(value ?? 0m, CultureInfo.InvariantCulture);
    }

    private static SqlCommand Cmd(SqlConnection connection, SqlTransaction? transaction, string sql)
    {
        return new SqlCommand(sql, connection, transaction);
    }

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

    private static void AddDecimal(SqlParameterCollection parameters, string name, decimal value)
    {
        SqlParameter parameter = parameters.Add(name, SqlDbType.Decimal);
        parameter.Precision = 12;
        parameter.Scale = 4;
        parameter.Value = value;
    }

    /// <summary>The expected date as a timestamp at midnight in the Philippines (migration 053).</summary>
    private static DateTimeOffset ExpectedAt(DateOnly date)
    {
        return new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8));
    }

    private static string? ContactLine(string? person, string? phone)
    {
        string joined = string.Join(" · ", new[] { Clean(person), Clean(phone) }.Where(x => x is not null));
        return joined.Length == 0 ? null : joined;
    }

    private static object Nullable(string? value)
    {
        return (object?)Clean(value) ?? DBNull.Value;
    }

    private static string? Clean(string? text)
    {
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static string Num(decimal value) => value.ToString("#,##0.####", CultureInfo.InvariantCulture);
}
