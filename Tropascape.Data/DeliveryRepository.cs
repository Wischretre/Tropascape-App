using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Tropascape.Data.Queries;
using Tropascape.Domain.Models;

namespace Tropascape.Data;

/// <summary>
/// Delivery reads and transactional writes against TropascapeDb.
/// Translates the trusted functions from the web migrations: 019 (discrepancies), 026 (finalize, corrections),
/// 037 and 051 and 063 (record a delivery line, batch numbers, PO progress), 051 (resolve with type, redelivery, write-off),
/// 052 (correction lines and adjustments), 053 (form completion), 072 and 073 (receipt photos, finalize email).
/// Each write runs in one transaction. Receipt photo bytes are stored in dbo.delivery_receipt_photos.photo_bytes;
/// lists load metadata only, and GetPhotoAsync loads the bytes of a single photo when it is viewed.
/// </summary>
public sealed class DeliveryRepository
{
    private const string LoadError = "Could not load deliveries. Try again.";
    private const string SaveError = "Could not save. Try again.";
    private const string DefaultLocation = "Tropascape Café, Lapu-Lapu City, Cebu";

    // Test mailbox from migration 072, kept so the flow matches the web app. Replace before deployment.
    private const string FinalizeMailbox = "snacccarl@gmail.com";

    private static readonly string[] OpenStatuses = ["receiving", "inspection"];
    private static readonly string[] ReceivableStatuses = ["issued", "supplier_confirmed", "partially_delivered"];

    private readonly string _connectionString;

    public DeliveryRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    private sealed record Header(Guid Id, string Code, string Status, Guid PoId, string PoCode, string Supplier);

    // ---------- reads ----------

    public Task<IReadOnlyList<DeliveryRow>> ListDeliveriesAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT d.id, d.delivery_code, po.po_code, s.name, d.status, d.received_at, ISNULL(p.full_name, N'Not recorded'),
                   (SELECT COUNT(1) FROM dbo.delivery_lines dl WHERE dl.delivery_id = d.id),
                   (SELECT COUNT(1) FROM dbo.delivery_receipt_photos ph WHERE ph.delivery_id = d.id),
                   (SELECT COUNT(1) FROM dbo.delivery_discrepancies dd
                      JOIN dbo.delivery_lines dl ON dl.id = dd.delivery_line_id
                     WHERE dl.delivery_id = d.id AND dd.status = N'open')
            FROM dbo.deliveries d
            JOIN dbo.purchase_orders po ON po.id = d.po_id
            JOIN dbo.suppliers s ON s.id = po.supplier_id
            LEFT JOIN dbo.profiles p ON p.id = d.received_by
            ORDER BY d.received_at DESC;
            """;

        return SqlQuery.ListAsync(_connectionString, sql, null,
            r => new DeliveryRow(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetFieldValue<DateTimeOffset>(5),
                r.GetString(6),
                r.GetInt32(7),
                r.GetInt32(8),
                r.GetInt32(9)),
            LoadError, ct);
    }

    /// <summary>Orders that can take goods and have no delivery still open.</summary>
    public Task<IReadOnlyList<WaitingOrderRow>> ListWaitingOrdersAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT po.id, po.po_code, s.name, po.status, po.promised_at,
                   (SELECT COUNT(1) FROM dbo.purchase_order_lines pl
                     WHERE pl.po_id = po.id
                       AND ISNULL((SELECT SUM(dl.qty_accepted_base) FROM dbo.delivery_lines dl WHERE dl.po_line_id = pl.id), 0) < pl.ordered_qty_base)
            FROM dbo.purchase_orders po
            JOIN dbo.suppliers s ON s.id = po.supplier_id
            WHERE po.status IN (N'issued', N'supplier_confirmed', N'partially_delivered')
              AND NOT EXISTS (SELECT 1 FROM dbo.deliveries d WHERE d.po_id = po.id AND d.status IN (N'receiving', N'inspection'))
            ORDER BY po.promised_at, po.po_code;
            """;

        return SqlQuery.ListAsync(_connectionString, sql, null,
            r => new WaitingOrderRow(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.IsDBNull(4) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(4),
                r.GetInt32(5)),
            LoadError, ct);
    }

    public Task<IReadOnlyList<DiscrepancyRow>> ListDiscrepanciesAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT dd.id, dd.delivery_line_id, d.delivery_code, po.po_code, i.name, i.item_code, un.unit_code,
                   dd.discrepancy_type, dd.qty_base, dd.status, dd.resolution_type, dd.description,
                   (SELECT TOP (1) a.actor_id FROM dbo.activity_logs a
                     WHERE a.entity_id = dd.id AND a.action = N'discrepancy_recorded' ORDER BY a.occurred_at)
            FROM dbo.delivery_discrepancies dd
            JOIN dbo.delivery_lines dl ON dl.id = dd.delivery_line_id
            JOIN dbo.deliveries d ON d.id = dl.delivery_id
            JOIN dbo.purchase_orders po ON po.id = d.po_id
            JOIN dbo.inventory_items i ON i.id = dl.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            ORDER BY CASE WHEN dd.status = N'open' THEN 0 ELSE 1 END, d.delivery_code DESC;
            """;

        return SqlQuery.ListAsync(_connectionString, sql, null,
            r => new DiscrepancyRow(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetString(6),
                r.GetString(7),
                r.GetDecimal(8),
                r.GetString(9),
                r.IsDBNull(10) ? null : r.GetString(10),
                r.IsDBNull(11) ? null : r.GetString(11),
                r.IsDBNull(12) ? (Guid?)null : r.GetGuid(12)),
            LoadError, ct);
    }

    public Task<IReadOnlyList<DeliveryCorrectionRow>> ListCorrectionsAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT c.id, c.delivery_id, d.delivery_code, c.reason, c.decision, c.requested_by,
                   ISNULL(p.full_name, N'Not recorded'), c.decided_at
            FROM dbo.delivery_corrections c
            JOIN dbo.deliveries d ON d.id = c.delivery_id
            LEFT JOIN dbo.profiles p ON p.id = c.requested_by
            ORDER BY c.id DESC;
            """;

        return SqlQuery.ListAsync(_connectionString, sql, null, MapCorrection, LoadError, ct);
    }

    /// <summary>Everything the detail dialog needs for one delivery. Null when the delivery does not exist.</summary>
    public async Task<DeliveryDetail?> GetDetailAsync(Guid deliveryId, CancellationToken ct = default)
    {
        const string headerSql = """
            SELECT d.id, d.delivery_code, d.status, po.id, po.po_code, s.name
            FROM dbo.deliveries d
            JOIN dbo.purchase_orders po ON po.id = d.po_id
            JOIN dbo.suppliers s ON s.id = po.supplier_id
            WHERE d.id = @id;
            """;

        IReadOnlyList<Header> headers = await SqlQuery.ListAsync(_connectionString, headerSql,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = deliveryId,
            r => new Header(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetGuid(3), r.GetString(4), r.GetString(5)),
            LoadError, ct);

        if (headers.Count == 0)
        {
            return null;
        }

        Header h = headers[0];

        IReadOnlyList<PoLineStatus> poLines = await SqlQuery.ListAsync(_connectionString, """
            SELECT pl.id, pl.item_id, i.name, i.item_code, un.unit_code, pl.ordered_qty_base,
                   ISNULL((SELECT SUM(dl.qty_accepted_base) FROM dbo.delivery_lines dl WHERE dl.po_line_id = pl.id), 0),
                   CASE WHEN EXISTS (SELECT 1 FROM dbo.delivery_lines dl WHERE dl.po_line_id = pl.id AND dl.delivery_id = @id)
                        THEN 1 ELSE 0 END
            FROM dbo.purchase_order_lines pl
            JOIN dbo.inventory_items i ON i.id = pl.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            WHERE pl.po_id = @poId
            ORDER BY i.name;
            """,
            p =>
            {
                p.Add("@id", SqlDbType.UniqueIdentifier).Value = deliveryId;
                p.Add("@poId", SqlDbType.UniqueIdentifier).Value = h.PoId;
            },
            r =>
            {
                decimal ordered = r.GetDecimal(5);
                decimal accepted = r.GetDecimal(6);
                return new PoLineStatus(
                    r.GetGuid(0),
                    r.GetGuid(1),
                    r.GetString(2),
                    r.GetString(3),
                    r.GetString(4),
                    ordered,
                    accepted,
                    Math.Max(ordered - accepted, 0),
                    r.GetInt32(7) == 1);
            },
            LoadError, ct);

        IReadOnlyList<DeliveryLineRow> lines = await SqlQuery.ListAsync(_connectionString, """
            SELECT dl.id, dl.po_line_id, dl.item_id, i.name, i.item_code, un.unit_code,
                   dl.qty_received_base, dl.qty_accepted_base, dl.qty_rejected_base,
                   b.batch_number, b.expiry_date,
                   dl.qty_accepted_base - ISNULL((SELECT SUM(cl.qty_base)
                                                    FROM dbo.delivery_correction_lines cl
                                                    JOIN dbo.delivery_corrections c ON c.id = cl.correction_id
                                                   WHERE cl.delivery_line_id = dl.id
                                                     AND (c.decision IS NULL OR c.decision = N'approved')), 0),
                   ISNULL((SELECT COUNT(1) FROM dbo.delivery_discrepancies dd
                            WHERE dd.delivery_line_id = dl.id AND dd.status = N'open'), 0)
            FROM dbo.delivery_lines dl
            JOIN dbo.inventory_items i ON i.id = dl.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            LEFT JOIN dbo.inventory_batches b ON b.id = dl.batch_id
            WHERE dl.delivery_id = @id
            ORDER BY i.name;
            """,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = deliveryId,
            r => new DeliveryLineRow(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetGuid(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetDecimal(6),
                r.GetDecimal(7),
                r.GetDecimal(8),
                r.IsDBNull(9) ? null : r.GetString(9),
                r.IsDBNull(10) ? (DateOnly?)null : DateOnly.FromDateTime(r.GetDateTime(10)),
                Math.Max(r.GetDecimal(11), 0),
                r.GetInt32(12)),
            LoadError, ct);

        IReadOnlyList<ReceiptPhotoRow> photos = await SqlQuery.ListAsync(_connectionString, """
            SELECT ph.id, ph.file_path, ph.uploaded_by, ISNULL(p.full_name, N'Not recorded'), ph.uploaded_at,
                   CASE WHEN ph.photo_bytes IS NULL THEN 0 ELSE 1 END
            FROM dbo.delivery_receipt_photos ph
            LEFT JOIN dbo.profiles p ON p.id = ph.uploaded_by
            WHERE ph.delivery_id = @id
            ORDER BY ph.uploaded_at;
            """,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = deliveryId,
            r => new ReceiptPhotoRow(
                r.GetGuid(0),
                r.GetString(1),
                r.GetGuid(2),
                r.GetString(3),
                r.GetFieldValue<DateTimeOffset>(4),
                r.GetInt32(5) == 1),
            LoadError, ct);

        IReadOnlyList<DeliveryCorrectionRow> corrections = await SqlQuery.ListAsync(_connectionString, """
            SELECT c.id, c.delivery_id, d.delivery_code, c.reason, c.decision, c.requested_by,
                   ISNULL(p.full_name, N'Not recorded'), c.decided_at
            FROM dbo.delivery_corrections c
            JOIN dbo.deliveries d ON d.id = c.delivery_id
            LEFT JOIN dbo.profiles p ON p.id = c.requested_by
            WHERE c.delivery_id = @id
            ORDER BY c.id DESC;
            """,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = deliveryId,
            MapCorrection,
            LoadError, ct);

        return new DeliveryDetail(h.Id, h.Code, h.Status, h.PoId, h.PoCode, h.Supplier, poLines, lines, photos, corrections);
    }

    private static DeliveryCorrectionRow MapCorrection(SqlDataReader r) => new(
        r.GetGuid(0),
        r.GetGuid(1),
        r.GetString(2),
        r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4),
        r.GetGuid(5),
        r.GetString(6),
        r.IsDBNull(7) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(7));

    // ---------- start and record ----------

    /// <summary>Starts receiving for one order (migration 070 and 051 guards). Returns the new delivery id and code.</summary>
    public Task<(Guid Id, string Code)> StartReceivingAsync(Guid userId, Guid poId, CancellationToken ct = default)
    {
        return WriteAsync(async (connection, transaction) =>
        {
            string? status = await ScalarStringAsync(connection, transaction,
                "SELECT status FROM dbo.purchase_orders WITH (UPDLOCK, ROWLOCK) WHERE id = @id;",
                p => p.AddWithValue("@id", poId), ct);

            if (status is null)
            {
                throw new DataAccessException("Purchase order not found.");
            }

            if (!ReceivableStatuses.Contains(status))
            {
                throw new DataAccessException($"This purchase order is {Humanize(status)}, so goods cannot be received on it.");
            }

            int open = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                SELECT COUNT(1) FROM dbo.deliveries WHERE po_id = @id AND status IN (N'receiving', N'inspection');
                """, p => p.AddWithValue("@id", poId), ct), CultureInfo.InvariantCulture);

            if (open > 0)
            {
                throw new DataAccessException("Another delivery on this purchase order is still open. Finish it first.");
            }

            int next = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                SELECT ISNULL(MAX(TRY_CAST(SUBSTRING(delivery_code, 4, 20) AS INT)), 0) + 1
                FROM dbo.deliveries WHERE delivery_code LIKE N'DL-%';
                """, null, ct), CultureInfo.InvariantCulture);

            string code = "DL-" + next.ToString("D4", CultureInfo.InvariantCulture);
            Guid id = Guid.NewGuid();

            await using SqlCommand insert = Cmd(connection, transaction, """
                INSERT INTO dbo.deliveries (id, delivery_code, po_id, received_by, received_at, status)
                VALUES (@id, @code, @poId, @userId, SYSDATETIMEOFFSET(), N'receiving');
                """);
            insert.Parameters.AddWithValue("@id", id);
            insert.Parameters.AddWithValue("@code", code);
            insert.Parameters.AddWithValue("@poId", poId);
            insert.Parameters.AddWithValue("@userId", userId);
            await insert.ExecuteNonQueryAsync(ct);

            return (id, code);
        }, ct);
    }

    /// <summary>
    /// Records one received line (migrations 037, 051, 063). Accepted plus rejected must equal received. Accepted goods get
    /// an automatic batch number (ITEMCODE-YYYYMMDD-001, Philippine date), a receipt movement, and PO progress is updated.
    /// Rejected goods do not use up the order limit.
    /// </summary>
    public Task<bool> RecordLineAsync(
        Guid userId,
        Guid deliveryId,
        Guid poLineId,
        decimal received,
        decimal accepted,
        decimal rejected,
        DateOnly? expiry,
        CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            string? deliveryStatus;
            Guid deliveryPoId;

            await using (SqlCommand read = Cmd(connection, transaction, """
                SELECT status, po_id FROM dbo.deliveries WITH (UPDLOCK, ROWLOCK) WHERE id = @id;
                """))
            {
                read.Parameters.AddWithValue("@id", deliveryId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    throw new DataAccessException("Delivery not found.");
                }

                deliveryStatus = reader.GetString(0);
                deliveryPoId = reader.GetGuid(1);
            }

            if (!OpenStatuses.Contains(deliveryStatus))
            {
                throw new DataAccessException($"This delivery is already {Humanize(deliveryStatus!)}.");
            }

            Guid itemId;
            decimal ordered;
            Guid linePoId;

            await using (SqlCommand line = Cmd(connection, transaction, """
                SELECT item_id, ordered_qty_base, po_id FROM dbo.purchase_order_lines WHERE id = @id;
                """))
            {
                line.Parameters.AddWithValue("@id", poLineId);
                await using SqlDataReader reader = await line.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    throw new DataAccessException("Purchase order line not found.");
                }

                itemId = reader.GetGuid(0);
                ordered = reader.GetDecimal(1);
                linePoId = reader.GetGuid(2);
            }

            if (linePoId != deliveryPoId)
            {
                throw new DataAccessException("This line does not belong to the purchase order of this delivery.");
            }

            string? poStatus = await ScalarStringAsync(connection, transaction,
                "SELECT status FROM dbo.purchase_orders WHERE id = @id;",
                p => p.AddWithValue("@id", deliveryPoId), ct);

            if (!ReceivableStatuses.Contains(poStatus ?? string.Empty))
            {
                throw new DataAccessException($"This purchase order is {Humanize(poStatus ?? "unknown")}, so goods cannot be recorded on it.");
            }

            int saved = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                SELECT COUNT(1) FROM dbo.delivery_lines WHERE delivery_id = @d AND po_line_id = @l;
                """, p =>
                {
                    p.AddWithValue("@d", deliveryId);
                    p.AddWithValue("@l", poLineId);
                }, ct), CultureInfo.InvariantCulture);

            if (saved > 0)
            {
                throw new DataAccessException("This line is already saved on this delivery.");
            }

            decimal alreadyAccepted = await ScalarDecimalAsync(connection, transaction,
                "SELECT ISNULL(SUM(qty_accepted_base), 0) FROM dbo.delivery_lines WHERE po_line_id = @id;",
                p => p.AddWithValue("@id", poLineId), ct);

            if (alreadyAccepted + accepted > ordered)
            {
                throw new DataAccessException("Overdelivery beyond the purchase order is not accepted.");
            }

            Guid? batchId = null;

            if (accepted > 0)
            {
                string itemCode = await ScalarStringAsync(connection, transaction,
                    "SELECT item_code FROM dbo.inventory_items WHERE id = @id;",
                    p => p.AddWithValue("@id", itemId), ct) ?? string.Empty;

                string prefix = itemCode + "-" + PhilippineToday().ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "-";

                int next = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                    SELECT ISNULL(MAX(TRY_CAST(SUBSTRING(batch_number, LEN(@prefix) + 1, 20) AS INT)), 0) + 1
                    FROM dbo.inventory_batches
                    WHERE item_id = @itemId AND batch_number LIKE @prefix + N'%';
                    """, p =>
                {
                    p.AddWithValue("@prefix", prefix);
                    p.AddWithValue("@itemId", itemId);
                }, ct), CultureInfo.InvariantCulture);

                string batchNumber = prefix + next.ToString("D3", CultureInfo.InvariantCulture);
                batchId = Guid.NewGuid();

                await using SqlCommand batch = Cmd(connection, transaction, """
                    INSERT INTO dbo.inventory_batches (id, item_id, batch_number, expiry_date)
                    VALUES (@id, @itemId, @batchNumber, @expiry);
                    """);
                batch.Parameters.AddWithValue("@id", batchId.Value);
                batch.Parameters.AddWithValue("@itemId", itemId);
                batch.Parameters.AddWithValue("@batchNumber", batchNumber);
                batch.Parameters.Add("@expiry", SqlDbType.Date).Value = expiry is { } e
                    ? (object)e.ToDateTime(TimeOnly.MinValue)
                    : DBNull.Value;
                await batch.ExecuteNonQueryAsync(ct);
            }

            Guid lineId = Guid.NewGuid();

            await using (SqlCommand insertLine = Cmd(connection, transaction, """
                INSERT INTO dbo.delivery_lines
                    (id, delivery_id, po_line_id, item_id, qty_received_base, qty_accepted_base, qty_rejected_base, batch_id)
                VALUES (@id, @deliveryId, @poLineId, @itemId, @received, @accepted, @rejected, @batchId);
                """))
            {
                insertLine.Parameters.AddWithValue("@id", lineId);
                insertLine.Parameters.AddWithValue("@deliveryId", deliveryId);
                insertLine.Parameters.AddWithValue("@poLineId", poLineId);
                insertLine.Parameters.AddWithValue("@itemId", itemId);
                AddDecimal(insertLine.Parameters, "@received", received);
                AddDecimal(insertLine.Parameters, "@accepted", accepted);
                AddDecimal(insertLine.Parameters, "@rejected", rejected);
                insertLine.Parameters.AddWithValue("@batchId", (object?)batchId ?? DBNull.Value);
                await insertLine.ExecuteNonQueryAsync(ct);
            }

            if (accepted > 0)
            {
                await using SqlCommand movement = Cmd(connection, transaction, """
                    INSERT INTO dbo.inventory_movements
                        (id, item_id, batch_id, movement_type, qty_base, source_type, source_id, actor_id)
                    VALUES (@id, @itemId, @batchId, N'receipt', @qty, N'delivery_line', @lineId, @userId);
                    """);
                movement.Parameters.AddWithValue("@id", Guid.NewGuid());
                movement.Parameters.AddWithValue("@itemId", itemId);
                movement.Parameters.AddWithValue("@batchId", (object?)batchId ?? DBNull.Value);
                AddDecimal(movement.Parameters, "@qty", accepted);
                movement.Parameters.AddWithValue("@lineId", lineId);
                movement.Parameters.AddWithValue("@userId", userId);
                await movement.ExecuteNonQueryAsync(ct);
            }

            await SyncPurchaseOrderProgressAsync(connection, transaction, deliveryPoId, ct);
            return true;
        }, ct);
    }

    // ---------- receipt photos ----------

    /// <summary>Stores one compressed photo (JPEG bytes) for a delivery. The label is a readable name only; no file is written.</summary>
    public Task<Guid> AddPhotoAsync(Guid userId, Guid deliveryId, string label, byte[] bytes, CancellationToken ct = default)
    {
        return WriteAsync(async (connection, transaction) =>
        {
            Guid id = Guid.NewGuid();

            await using SqlCommand insert = Cmd(connection, transaction, """
                INSERT INTO dbo.delivery_receipt_photos (id, delivery_id, file_path, uploaded_by, uploaded_at, photo_bytes)
                VALUES (@id, @deliveryId, @label, @userId, SYSDATETIMEOFFSET(), @bytes);
                """);
            insert.Parameters.AddWithValue("@id", id);
            insert.Parameters.AddWithValue("@deliveryId", deliveryId);
            insert.Parameters.AddWithValue("@label", label);
            insert.Parameters.AddWithValue("@userId", userId);
            insert.Parameters.Add("@bytes", SqlDbType.VarBinary, -1).Value = bytes;
            await insert.ExecuteNonQueryAsync(ct);

            return id;
        }, ct);
    }

    /// <summary>Loads the bytes of one photo, for viewing. Null when the photo does not exist.</summary>
    public async Task<ReceiptPhotoFile?> GetPhotoAsync(Guid photoId, CancellationToken ct = default)
    {
        IReadOnlyList<ReceiptPhotoFile> rows = await SqlQuery.ListAsync(_connectionString, """
            SELECT file_path, photo_bytes FROM dbo.delivery_receipt_photos WHERE id = @id;
            """,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = photoId,
            r => new ReceiptPhotoFile(
                r.GetString(0),
                r.IsDBNull(1) ? Array.Empty<byte>() : r.GetFieldValue<byte[]>(1)),
            LoadError, ct);

        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>
    /// Removes a photo record. Only the uploader can remove it, and only while the delivery is still open (migration 073).
    /// </summary>
    public Task<bool> RemovePhotoAsync(Guid userId, Guid photoId, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            Guid uploader;
            string? status;

            await using (SqlCommand read = Cmd(connection, transaction, """
                SELECT ph.uploaded_by, d.status
                FROM dbo.delivery_receipt_photos ph
                JOIN dbo.deliveries d ON d.id = ph.delivery_id
                WHERE ph.id = @id;
                """))
            {
                read.Parameters.AddWithValue("@id", photoId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    throw new DataAccessException("This photo no longer exists.");
                }

                uploader = reader.GetGuid(0);
                status = reader.GetString(1);
            }

            if (uploader != userId)
            {
                throw new DataAccessException("Only the person who added this photo can remove it.");
            }

            if (!OpenStatuses.Contains(status))
            {
                throw new DataAccessException("Photos can only be removed while the delivery is still open.");
            }

            await using SqlCommand delete = Cmd(connection, transaction, "DELETE FROM dbo.delivery_receipt_photos WHERE id = @id;");
            delete.Parameters.AddWithValue("@id", photoId);
            await delete.ExecuteNonQueryAsync(ct);

            return true;
        }, ct);
    }

    // ---------- finalize ----------

    /// <summary>
    /// Finalizes a delivery (migration 026, 051, 053, 072). Refused with open discrepancies or without a receipt photo.
    /// Queues the finalize email and completes any Restock Form whose lines are all accepted and free of open problems.
    /// </summary>
    public Task<bool> FinalizeAsync(Guid userId, Guid deliveryId, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            Header h = await LoadHeaderForUpdateAsync(connection, transaction, deliveryId, ct);

            if (!OpenStatuses.Contains(h.Status))
            {
                throw new DataAccessException($"This delivery is already {Humanize(h.Status)}.");
            }

            string? poStatus = await ScalarStringAsync(connection, transaction,
                "SELECT status FROM dbo.purchase_orders WHERE id = @id;",
                p => p.AddWithValue("@id", h.PoId), ct);

            if (poStatus is "cancelled" or "draft")
            {
                throw new DataAccessException($"This purchase order is {Humanize(poStatus)}, so the delivery cannot be finalized.");
            }

            int lines = Convert.ToInt32(await ScalarAsync(connection, transaction,
                "SELECT COUNT(1) FROM dbo.delivery_lines WHERE delivery_id = @id;",
                p => p.AddWithValue("@id", deliveryId), ct), CultureInfo.InvariantCulture);

            if (lines == 0)
            {
                throw new DataAccessException("Record at least one line before finalizing.");
            }

            int open = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                SELECT COUNT(1) FROM dbo.delivery_discrepancies dd
                JOIN dbo.delivery_lines dl ON dl.id = dd.delivery_line_id
                WHERE dl.delivery_id = @id AND dd.status = N'open';
                """, p => p.AddWithValue("@id", deliveryId), ct), CultureInfo.InvariantCulture);

            if (open > 0)
            {
                throw new DataAccessException("Resolve every open discrepancy before finalizing.");
            }

            int photos = Convert.ToInt32(await ScalarAsync(connection, transaction,
                "SELECT COUNT(1) FROM dbo.delivery_receipt_photos WHERE delivery_id = @id;",
                p => p.AddWithValue("@id", deliveryId), ct), CultureInfo.InvariantCulture);

            if (photos == 0)
            {
                throw new DataAccessException("Add at least one receipt photo before finalizing this delivery.");
            }

            await using (SqlCommand finalize = Cmd(connection, transaction, """
                UPDATE dbo.deliveries
                SET status = N'finalized', finalized_at = SYSDATETIMEOFFSET(), finalized_by = @userId
                WHERE id = @id;
                """))
            {
                finalize.Parameters.AddWithValue("@userId", userId);
                finalize.Parameters.AddWithValue("@id", deliveryId);
                await finalize.ExecuteNonQueryAsync(ct);
            }

            await LogAsync(connection, transaction, userId, "delivery_finalized", "delivery", deliveryId, null, ct);

            string body = await BuildFinalizeBodyAsync(connection, transaction, deliveryId, h.Code, h.PoCode, ct);
            await using (SqlCommand queue = Cmd(connection, transaction, """
                INSERT INTO dbo.email_outbox (id, po_id, delivery_id, kind, to_email, subject, body)
                VALUES (@id, @poId, @deliveryId, N'finalize', @to, @subject, @body);
                """))
            {
                queue.Parameters.AddWithValue("@id", Guid.NewGuid());
                queue.Parameters.AddWithValue("@poId", h.PoId);
                queue.Parameters.AddWithValue("@deliveryId", deliveryId);
                queue.Parameters.AddWithValue("@to", FinalizeMailbox);
                queue.Parameters.AddWithValue("@subject", $"Delivery {h.Code} finalized for {h.PoCode}");
                queue.Parameters.AddWithValue("@body", body);
                await queue.ExecuteNonQueryAsync(ct);
            }

            await CompleteRestockFormsAsync(connection, transaction, h.PoId, ct);
            await SyncPurchaseOrderProgressAsync(connection, transaction, h.PoId, ct);
            return true;
        }, ct);
    }

    // ---------- discrepancies ----------

    /// <summary>Records a problem against a saved delivery line. It starts open, and the recorder is logged (migration 019).</summary>
    public Task<bool> RecordDiscrepancyAsync(Guid userId, Guid deliveryLineId, string type, decimal qty, string? description, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            decimal received;
            Guid deliveryId;

            await using (SqlCommand read = Cmd(connection, transaction, """
                SELECT qty_received_base, delivery_id FROM dbo.delivery_lines WHERE id = @id;
                """))
            {
                read.Parameters.AddWithValue("@id", deliveryLineId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    throw new DataAccessException("Delivery line not found.");
                }

                received = reader.GetDecimal(0);
                deliveryId = reader.GetGuid(1);
            }

            if (qty > received)
            {
                throw new DataAccessException("The discrepancy quantity is more than the quantity received.");
            }

            Guid id = Guid.NewGuid();

            await using (SqlCommand insert = Cmd(connection, transaction, """
                INSERT INTO dbo.delivery_discrepancies (id, delivery_line_id, discrepancy_type, qty_base, status, description)
                VALUES (@id, @lineId, @type, @qty, N'open', @description);
                """))
            {
                insert.Parameters.AddWithValue("@id", id);
                insert.Parameters.AddWithValue("@lineId", deliveryLineId);
                insert.Parameters.AddWithValue("@type", type);
                AddDecimal(insert.Parameters, "@qty", qty);
                insert.Parameters.AddWithValue("@description", (object?)description ?? DBNull.Value);
                await insert.ExecuteNonQueryAsync(ct);
            }

            await LogAsync(connection, transaction, userId, "discrepancy_recorded", "delivery_discrepancy", id,
                $"{{\"type\":\"{type}\",\"qty_base\":{qty.ToString(CultureInfo.InvariantCulture)}}}", ct);

            await NotificationWriter.NotifyPermissionAsync(connection, transaction, "review_invoice", "delivery_discrepancy_recorded", "delivery", deliveryId, null, ct);
            return true;
        }, ct);
    }

    /// <summary>
    /// Resolves an open discrepancy (migration 051). Redelivery creates a draft order for the discrepancy quantity at the
    /// current supplier price. Written off creates a pending adjustment (stock changes only after approval). The recorder may resolve it too; a self-resolution is flagged in the activity log.
    /// Returns the redelivery order code, or null.
    /// </summary>
    public Task<string?> ResolveDiscrepancyAsync(Guid userId, Guid discrepancyId, string note, string resolutionType, DateOnly today, CancellationToken ct = default)
    {
        return WriteAsync(async (connection, transaction) =>
        {
            string status;
            decimal qty;
            Guid itemId;
            Guid? batchId;
            decimal accepted;
            Guid poId;

            await using (SqlCommand read = Cmd(connection, transaction, """
                SELECT dd.status, dd.qty_base, dl.item_id, dl.batch_id, dl.qty_accepted_base, d.po_id
                FROM dbo.delivery_discrepancies dd WITH (UPDLOCK, ROWLOCK)
                JOIN dbo.delivery_lines dl ON dl.id = dd.delivery_line_id
                JOIN dbo.deliveries d ON d.id = dl.delivery_id
                WHERE dd.id = @id;
                """))
            {
                read.Parameters.AddWithValue("@id", discrepancyId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    throw new DataAccessException("Discrepancy not found.");
                }

                status = reader.GetString(0);
                qty = reader.GetDecimal(1);
                itemId = reader.GetGuid(2);
                batchId = reader.IsDBNull(3) ? null : reader.GetGuid(3);
                accepted = reader.GetDecimal(4);
                poId = reader.GetGuid(5);
            }

            if (status != "open")
            {
                throw new DataAccessException("This discrepancy is not open.");
            }

            int recorded = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                SELECT COUNT(1) FROM dbo.activity_logs
                WHERE entity_id = @id AND action = N'discrepancy_recorded' AND actor_id = @userId;
                """, p =>
            {
                p.AddWithValue("@id", discrepancyId);
                p.AddWithValue("@userId", userId);
            }, ct), CultureInfo.InvariantCulture);

            bool selfResolution = recorded > 0;
            string selfFlag = selfResolution ? ",\"self_approved\":true" : string.Empty;

            Guid? redeliveryPoId = null;
            string? redeliveryCode = null;

            if (resolutionType == "redelivery_needed")
            {
                (Guid newPo, string newCode) = await CreateRedeliveryOrderAsync(connection, transaction, userId, poId, itemId, qty, today, ct);
                redeliveryPoId = newPo;
                redeliveryCode = newCode;
            }

            if (resolutionType == "written_off" && batchId is { } batch && accepted > 0)
            {
                await using SqlCommand adjustment = Cmd(connection, transaction, """
                    INSERT INTO dbo.inventory_adjustments
                        (id, item_id, batch_id, qty_delta_base, reason, requested_by, status, adjustment_type)
                    VALUES (@id, @itemId, @batchId, @qty, @reason, @userId, N'pending', N'manual_adjustment');
                    """);
                adjustment.Parameters.AddWithValue("@id", Guid.NewGuid());
                adjustment.Parameters.AddWithValue("@itemId", itemId);
                adjustment.Parameters.AddWithValue("@batchId", batch);
                AddDecimal(adjustment.Parameters, "@qty", -qty);
                adjustment.Parameters.AddWithValue("@reason", "Written off after discrepancy: " + note);
                adjustment.Parameters.AddWithValue("@userId", userId);
                await adjustment.ExecuteNonQueryAsync(ct);
            }

            await using (SqlCommand update = Cmd(connection, transaction, """
                UPDATE dbo.delivery_discrepancies
                SET status = N'resolved',
                    resolved_at = SYSDATETIMEOFFSET(),
                    resolved_by = @userId,
                    resolution_type = @type,
                    redelivery_po_id = @redeliveryPo,
                    description = ISNULL(description, N'') + N' | resolved (' + @type + N'): ' + @note
                WHERE id = @id;
                """))
            {
                update.Parameters.AddWithValue("@userId", userId);
                update.Parameters.AddWithValue("@type", resolutionType);
                update.Parameters.AddWithValue("@redeliveryPo", (object?)redeliveryPoId ?? DBNull.Value);
                update.Parameters.AddWithValue("@note", note);
                update.Parameters.AddWithValue("@id", discrepancyId);
                await update.ExecuteNonQueryAsync(ct);
            }

            // Migration 076: a resolved discrepancy (for example a redelivery) can complete the order
            await SyncPurchaseOrderProgressAsync(connection, transaction, poId, ct);
            await LogAsync(connection, transaction, userId, "discrepancy_resolved", "delivery_discrepancy", discrepancyId,
                $"{{\"note\":\"{Escape(note)}\",\"resolution_type\":\"{resolutionType}\"{selfFlag}}}", ct);

            return redeliveryCode;
        }, ct);
    }

    // ---------- corrections (migrations 026 and 052) ----------

    /// <summary>
    /// Asks for a correction on a finalized delivery. Each line may not exceed the accepted quantity still open on it,
    /// counting pending and approved corrections (migration 052).
    /// </summary>
    public Task<bool> RequestCorrectionAsync(Guid userId, Guid deliveryId, string reason, IReadOnlyList<(Guid DeliveryLineId, decimal Qty)> lines, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            string? status = await ScalarStringAsync(connection, transaction,
                "SELECT status FROM dbo.deliveries WITH (UPDLOCK, ROWLOCK) WHERE id = @id;",
                p => p.AddWithValue("@id", deliveryId), ct);

            if (status is null)
            {
                throw new DataAccessException("Delivery not found.");
            }

            if (status != "finalized")
            {
                throw new DataAccessException("Only a finalized delivery can be corrected.");
            }

            int pending = Convert.ToInt32(await ScalarAsync(connection, transaction,
                "SELECT COUNT(1) FROM dbo.delivery_corrections WHERE delivery_id = @id AND decision IS NULL;",
                p => p.AddWithValue("@id", deliveryId), ct), CultureInfo.InvariantCulture);

            if (pending > 0)
            {
                throw new DataAccessException("This delivery already has a correction waiting for approval.");
            }

            if (lines.Count == 0)
            {
                throw new DataAccessException("Add at least one item to correct.");
            }

            var checks = new List<(Guid LineId, Guid ItemId, Guid? BatchId, decimal Qty)>();

            foreach ((Guid lineId, decimal qty) in lines)
            {
                if (qty <= 0)
                {
                    throw new DataAccessException("Correction quantity must be greater than zero.");
                }

                Guid itemId;
                Guid? batchId;
                decimal accepted;
                Guid belongsTo;

                await using (SqlCommand read = Cmd(connection, transaction, """
                    SELECT item_id, batch_id, qty_accepted_base, delivery_id FROM dbo.delivery_lines WHERE id = @id;
                    """))
                {
                    read.Parameters.AddWithValue("@id", lineId);
                    await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);
                    if (!await reader.ReadAsync(ct))
                    {
                        throw new DataAccessException("A line does not belong to this delivery.");
                    }

                    itemId = reader.GetGuid(0);
                    batchId = reader.IsDBNull(1) ? null : reader.GetGuid(1);
                    accepted = reader.GetDecimal(2);
                    belongsTo = reader.GetGuid(3);
                }

                if (belongsTo != deliveryId)
                {
                    throw new DataAccessException("A line does not belong to this delivery.");
                }

                decimal taken = await ScalarDecimalAsync(connection, transaction, """
                    SELECT ISNULL(SUM(cl.qty_base), 0)
                    FROM dbo.delivery_correction_lines cl
                    JOIN dbo.delivery_corrections c ON c.id = cl.correction_id
                    WHERE cl.delivery_line_id = @id AND (c.decision IS NULL OR c.decision = N'approved');
                    """, p => p.AddWithValue("@id", lineId), ct);

                if (taken + qty > accepted)
                {
                    throw new DataAccessException("The correction is more than the accepted quantity still open on this line.");
                }

                checks.Add((lineId, itemId, batchId, qty));
            }

            Guid correctionId = Guid.NewGuid();

            await using (SqlCommand insert = Cmd(connection, transaction, """
                INSERT INTO dbo.delivery_corrections (id, delivery_id, requested_by, reason)
                VALUES (@id, @deliveryId, @userId, @reason);
                """))
            {
                insert.Parameters.AddWithValue("@id", correctionId);
                insert.Parameters.AddWithValue("@deliveryId", deliveryId);
                insert.Parameters.AddWithValue("@userId", userId);
                insert.Parameters.AddWithValue("@reason", reason.Trim());
                await insert.ExecuteNonQueryAsync(ct);
            }

            foreach ((Guid lineId, Guid itemId, Guid? batchId, decimal qty) in checks)
            {
                await using SqlCommand line = Cmd(connection, transaction, """
                    INSERT INTO dbo.delivery_correction_lines (id, correction_id, delivery_line_id, item_id, batch_id, qty_base)
                    VALUES (@id, @correctionId, @lineId, @itemId, @batchId, @qty);
                    """);
                line.Parameters.AddWithValue("@id", Guid.NewGuid());
                line.Parameters.AddWithValue("@correctionId", correctionId);
                line.Parameters.AddWithValue("@lineId", lineId);
                line.Parameters.AddWithValue("@itemId", itemId);
                line.Parameters.AddWithValue("@batchId", (object?)batchId ?? DBNull.Value);
                AddDecimal(line.Parameters, "@qty", qty);
                await line.ExecuteNonQueryAsync(ct);
            }

            await NotificationWriter.NotifyPermissionAsync(connection, transaction, "approve_correction", "delivery_correction_requested", "delivery", deliveryId, null, ct);
            return true;
        }, ct);
    }

    /// <summary>
    /// Approves or rejects a correction (migration 052). Approval creates one pending adjustment per line; stock changes only
    /// when an approver decides that adjustment. An approver may decide their own correction; it is flagged in the activity log (audit trail).
    /// </summary>
    public Task<bool> DecideCorrectionAsync(Guid userId, Guid correctionId, bool approve, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            Guid requestedBy;
            string? decision;
            string reason;
            Guid deliveryId;

            await using (SqlCommand read = Cmd(connection, transaction, """
                SELECT requested_by, decision, reason, delivery_id FROM dbo.delivery_corrections WITH (UPDLOCK, ROWLOCK) WHERE id = @id;
                """))
            {
                read.Parameters.AddWithValue("@id", correctionId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    throw new DataAccessException("This correction no longer exists.");
                }

                requestedBy = reader.GetGuid(0);
                decision = reader.IsDBNull(1) ? null : reader.GetString(1);
                reason = reader.GetString(2);
                deliveryId = reader.GetGuid(3);
            }

            if (decision is not null)
            {
                throw new DataAccessException("This correction is not waiting for a decision.");
            }

            bool selfDecision = requestedBy == userId;

            string newDecision = approve ? "approved" : "rejected";

            await using (SqlCommand update = Cmd(connection, transaction, """
                UPDATE dbo.delivery_corrections
                SET decision = @decision, decision_by = @userId, decided_at = SYSDATETIMEOFFSET()
                WHERE id = @id;
                """))
            {
                update.Parameters.AddWithValue("@decision", newDecision);
                update.Parameters.AddWithValue("@userId", userId);
                update.Parameters.AddWithValue("@id", correctionId);
                await update.ExecuteNonQueryAsync(ct);
            }

            if (approve)
            {
                var lines = new List<(Guid Id, Guid ItemId, Guid? BatchId, decimal Qty)>();

                await using (SqlCommand list = Cmd(connection, transaction, """
                    SELECT id, item_id, batch_id, qty_base FROM dbo.delivery_correction_lines
                    WHERE correction_id = @id AND adjustment_id IS NULL;
                    """))
                {
                    list.Parameters.AddWithValue("@id", correctionId);
                    await using SqlDataReader reader = await list.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        lines.Add((reader.GetGuid(0), reader.GetGuid(1), reader.IsDBNull(2) ? null : reader.GetGuid(2), reader.GetDecimal(3)));
                    }
                }

                foreach ((Guid lineId, Guid itemId, Guid? batchId, decimal qty) in lines)
                {
                    Guid adjustmentId = Guid.NewGuid();

                    await using (SqlCommand adjustment = Cmd(connection, transaction, """
                        INSERT INTO dbo.inventory_adjustments
                            (id, item_id, batch_id, qty_delta_base, reason, requested_by, status, adjustment_type)
                        VALUES (@id, @itemId, @batchId, @qty, @reason, @requestedBy, N'pending', N'manual_adjustment');
                        """))
                    {
                        adjustment.Parameters.AddWithValue("@id", adjustmentId);
                        adjustment.Parameters.AddWithValue("@itemId", itemId);
                        adjustment.Parameters.AddWithValue("@batchId", (object?)batchId ?? DBNull.Value);
                        AddDecimal(adjustment.Parameters, "@qty", -qty);
                        adjustment.Parameters.AddWithValue("@reason", "Delivery correction: " + reason);
                        adjustment.Parameters.AddWithValue("@requestedBy", requestedBy);
                        await adjustment.ExecuteNonQueryAsync(ct);
                    }

                    await using SqlCommand link = Cmd(connection, transaction, """
                        UPDATE dbo.delivery_correction_lines SET adjustment_id = @adjustment WHERE id = @id;
                        """);
                    link.Parameters.AddWithValue("@adjustment", adjustmentId);
                    link.Parameters.AddWithValue("@id", lineId);
                    await link.ExecuteNonQueryAsync(ct);
                }
            }

            await LogAsync(connection, transaction, userId, "delivery_correction_" + newDecision, "delivery_correction", correctionId, selfDecision ? "{\"self_approved\":true}" : null, ct);
            await NotificationWriter.NotifyUserAsync(connection, transaction, requestedBy, "delivery_correction_" + newDecision, "delivery", deliveryId, ct);
            return true;
        }, ct);
    }

    // ---------- shared helpers ----------

    private static async Task<Header> LoadHeaderForUpdateAsync(SqlConnection connection, SqlTransaction transaction, Guid deliveryId, CancellationToken ct)
    {
        await using SqlCommand read = Cmd(connection, transaction, """
            SELECT d.id, d.delivery_code, d.status, po.id, po.po_code, s.name
            FROM dbo.deliveries d WITH (UPDLOCK, ROWLOCK)
            JOIN dbo.purchase_orders po ON po.id = d.po_id
            JOIN dbo.suppliers s ON s.id = po.supplier_id
            WHERE d.id = @id;
            """);
        read.Parameters.AddWithValue("@id", deliveryId);
        await using SqlDataReader reader = await read.ExecuteReaderAsync(ct);

        if (!await reader.ReadAsync(ct))
        {
            throw new DataAccessException("Delivery not found.");
        }

        return new Header(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetGuid(3), reader.GetString(4), reader.GetString(5));
    }

    /// <summary>
    /// Keeps the PO status and the Restock Form lines in step with accepted quantities (migration 051):
    /// Closed when every line is fully accepted, Partially Delivered when some is, and the allocated form lines become Received.
    /// </summary>
    private static async Task SyncPurchaseOrderProgressAsync(SqlConnection connection, SqlTransaction transaction, Guid poId, CancellationToken ct)
    {
        string? status = await ScalarStringAsync(connection, transaction,
            "SELECT status FROM dbo.purchase_orders WHERE id = @id;",
            p => p.AddWithValue("@id", poId), ct);

        if (status is not ("issued" or "supplier_confirmed" or "partially_delivered" or "closed"))
        {
            return;
        }

        var lines = new List<(Guid Id, decimal Ordered, decimal Accepted, decimal Covered)>();

        await using (SqlCommand list = Cmd(connection, transaction, """
            SELECT pl.id, pl.ordered_qty_base,
                   ISNULL((SELECT SUM(dl.qty_accepted_base) FROM dbo.delivery_lines dl WHERE dl.po_line_id = pl.id), 0),
                   ISNULL((SELECT SUM(dd.qty_base) FROM dbo.delivery_discrepancies dd
                            JOIN dbo.delivery_lines dl2 ON dl2.id = dd.delivery_line_id
                           WHERE dl2.po_line_id = pl.id AND dd.status = N'resolved' AND dd.resolution_type = N'redelivery_needed'), 0)
            FROM dbo.purchase_order_lines pl
            WHERE pl.po_id = @id;
            """))
        {
            list.Parameters.AddWithValue("@id", poId);
            await using SqlDataReader reader = await list.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                // Covered = accepted plus the shortfall handed to a redelivery order (migration 076)
                decimal accepted = reader.GetDecimal(2);
                decimal handed = reader.GetDecimal(3);
                lines.Add((reader.GetGuid(0), reader.GetDecimal(1), accepted, accepted + handed));
            }
        }

        bool allAccepted = lines.Count > 0 && lines.All(l => l.Covered >= l.Ordered);
        bool anyAccepted = lines.Any(l => l.Accepted > 0);
        string next = allAccepted ? "closed" : anyAccepted ? "partially_delivered" : status;

        if (next != status)
        {
            await using SqlCommand update = Cmd(connection, transaction, "UPDATE dbo.purchase_orders SET status = @status WHERE id = @id;");
            update.Parameters.AddWithValue("@status", next);
            update.Parameters.AddWithValue("@id", poId);
            await update.ExecuteNonQueryAsync(ct);
        }

        foreach (Guid lineId in lines.Where(l => l.Covered >= l.Ordered).Select(l => l.Id))
        {
            await using SqlCommand received = Cmd(connection, transaction, """
                UPDATE rl SET rl.status = N'received'
                FROM dbo.replenishment_lines rl
                JOIN dbo.replenishment_po_allocations a ON a.replenishment_line_id = rl.id
                WHERE a.po_line_id = @lineId AND rl.status <> N'received';
                """);
            received.Parameters.AddWithValue("@lineId", lineId);
            await received.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>
    /// Completes each Ordered Restock Form whose every live line is covered by accepted goods of finalized deliveries,
    /// with no open discrepancy on those order lines (migration 053 and 071).
    /// </summary>
    private static async Task CompleteRestockFormsAsync(SqlConnection connection, SqlTransaction transaction, Guid poId, CancellationToken ct)
    {
        var forms = new List<Guid>();

        await using (SqlCommand list = Cmd(connection, transaction, """
            SELECT DISTINCT rl.repf_id
            FROM dbo.replenishment_po_allocations a
            JOIN dbo.purchase_order_lines pl ON pl.id = a.po_line_id
            JOIN dbo.replenishment_lines rl ON rl.id = a.replenishment_line_id
            JOIN dbo.replenishment_forms f ON f.id = rl.repf_id AND f.status = N'ordered'
            WHERE pl.po_id = @id;
            """))
        {
            list.Parameters.AddWithValue("@id", poId);
            await using SqlDataReader reader = await list.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                forms.Add(reader.GetGuid(0));
            }
        }

        foreach (Guid formId in forms)
        {
            var lines = new List<Guid>();

            await using (SqlCommand live = Cmd(connection, transaction, """
                SELECT id FROM dbo.replenishment_lines WHERE repf_id = @id AND status <> N'cancelled';
                """))
            {
                live.Parameters.AddWithValue("@id", formId);
                await using SqlDataReader reader = await live.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    lines.Add(reader.GetGuid(0));
                }
            }

            bool complete = lines.Count > 0;

            foreach (Guid lineId in lines)
            {
                var covers = new List<(Guid PoLineId, decimal Allocated)>();

                await using (SqlCommand alloc = Cmd(connection, transaction, """
                    SELECT po_line_id, allocated_qty_base FROM dbo.replenishment_po_allocations WHERE replenishment_line_id = @id;
                    """))
                {
                    alloc.Parameters.AddWithValue("@id", lineId);
                    await using SqlDataReader reader = await alloc.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        covers.Add((reader.GetGuid(0), reader.GetDecimal(1)));
                    }
                }

                if (covers.Count == 0)
                {
                    complete = false;
                    break;
                }

                foreach ((Guid poLineId, decimal allocated) in covers)
                {
                    decimal accepted = await ScalarDecimalAsync(connection, transaction, """
                        SELECT ISNULL(SUM(dl.qty_accepted_base), 0)
                        FROM dbo.delivery_lines dl
                        JOIN dbo.deliveries d ON d.id = dl.delivery_id AND d.status = N'finalized'
                        WHERE dl.po_line_id = @id;
                        """, p => p.AddWithValue("@id", poLineId), ct);

                    int open = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                        SELECT COUNT(1) FROM dbo.delivery_discrepancies dd
                        JOIN dbo.delivery_lines dl ON dl.id = dd.delivery_line_id
                        WHERE dl.po_line_id = @id AND dd.status = N'open';
                        """, p => p.AddWithValue("@id", poLineId), ct), CultureInfo.InvariantCulture);

                    if (accepted < allocated || open > 0)
                    {
                        complete = false;
                    }
                }

                if (!complete)
                {
                    break;
                }
            }

            if (complete)
            {
                await using SqlCommand done = Cmd(connection, transaction, """
                    UPDATE dbo.replenishment_forms
                    SET status = N'completed', completed_at = SYSDATETIMEOFFSET()
                    WHERE id = @id AND status = N'ordered';
                    """);
                done.Parameters.AddWithValue("@id", formId);
                await done.ExecuteNonQueryAsync(ct);
            }
        }
    }

    /// <summary>Creates a draft order for the discrepancy quantity at the current supplier price (migration 051).</summary>
    private static async Task<(Guid Id, string Code)> CreateRedeliveryOrderAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        Guid userId,
        Guid poId,
        Guid itemId,
        decimal qty,
        DateOnly today,
        CancellationToken ct)
    {
        Guid supplierId = await ScalarGuidAsync(connection, transaction,
            "SELECT supplier_id FROM dbo.purchase_orders WHERE id = @id;",
            p => p.AddWithValue("@id", poId), ct);

        string? poCode = await ScalarStringAsync(connection, transaction,
            "SELECT po_code FROM dbo.purchase_orders WHERE id = @id;",
            p => p.AddWithValue("@id", poId), ct);

        decimal? price = null;
        string currency = "PHP";

        await using (SqlCommand current = Cmd(connection, transaction, """
            SELECT TOP (1) quoted_price, currency FROM dbo.supplier_items
            WHERE supplier_id = @supplierId AND item_id = @itemId AND quoted_price IS NOT NULL
              AND (effective_to IS NULL OR effective_to >= @today)
            ORDER BY CASE WHEN effective_from IS NULL THEN 1 ELSE 0 END, effective_from DESC;
            """))
        {
            current.Parameters.AddWithValue("@supplierId", supplierId);
            current.Parameters.AddWithValue("@itemId", itemId);
            current.Parameters.Add("@today", SqlDbType.Date).Value = today.ToDateTime(TimeOnly.MinValue);
            await using SqlDataReader reader = await current.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                price = reader.GetDecimal(0);
                currency = reader.IsDBNull(1) ? "PHP" : reader.GetString(1);
            }
        }

        if (price is null)
        {
            throw new DataAccessException("No current supplier price for this item. Add the price in Suppliers first.");
        }

        int next = Convert.ToInt32(await ScalarAsync(connection, transaction, """
            SELECT ISNULL(MAX(TRY_CAST(SUBSTRING(po_code, 4, 20) AS INT)), 0) + 1
            FROM dbo.purchase_orders WHERE po_code LIKE N'PO-%';
            """, null, ct), CultureInfo.InvariantCulture);

        string code = "PO-" + next.ToString("D4", CultureInfo.InvariantCulture);
        Guid newId = Guid.NewGuid();

        await using (SqlCommand po = Cmd(connection, transaction, """
            INSERT INTO dbo.purchase_orders (id, po_code, supplier_id, status, created_by, is_urgent, notes)
            VALUES (@id, @code, @supplierId, N'draft', @userId, 0, @notes);
            """))
        {
            po.Parameters.AddWithValue("@id", newId);
            po.Parameters.AddWithValue("@code", code);
            po.Parameters.AddWithValue("@supplierId", supplierId);
            po.Parameters.AddWithValue("@userId", userId);
            po.Parameters.AddWithValue("@notes", "Redelivery for " + (poCode ?? string.Empty) + " (discrepancy)");
            await po.ExecuteNonQueryAsync(ct);
        }

        await using (SqlCommand line = Cmd(connection, transaction, """
            INSERT INTO dbo.purchase_order_lines (id, po_id, item_id, ordered_qty_base, unit_price, currency, status)
            VALUES (@id, @poId, @itemId, @qty, @price, @currency, N'open');
            """))
        {
            line.Parameters.AddWithValue("@id", Guid.NewGuid());
            line.Parameters.AddWithValue("@poId", newId);
            line.Parameters.AddWithValue("@itemId", itemId);
            AddDecimal(line.Parameters, "@qty", qty);
            AddDecimal(line.Parameters, "@price", price.Value);
            line.Parameters.AddWithValue("@currency", currency);
            await line.ExecuteNonQueryAsync(ct);
        }

        return (newId, code);
    }

    private static async Task<string> BuildFinalizeBodyAsync(SqlConnection connection, SqlTransaction transaction, Guid deliveryId, string deliveryCode, string poCode, CancellationToken ct)
    {
        var rows = new List<string>();

        await using (SqlCommand list = Cmd(connection, transaction, """
            SELECT i.name, un.unit_code, dl.qty_received_base, dl.qty_accepted_base, dl.qty_rejected_base
            FROM dbo.delivery_lines dl
            JOIN dbo.inventory_items i ON i.id = dl.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            WHERE dl.delivery_id = @id
            ORDER BY i.name;
            """))
        {
            list.Parameters.AddWithValue("@id", deliveryId);
            await using SqlDataReader reader = await list.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                rows.Add($"- {reader.GetString(0)}: received {Num(reader.GetDecimal(2))} {reader.GetString(1)}, accepted {Num(reader.GetDecimal(3))}, rejected {Num(reader.GetDecimal(4))}");
            }
        }

        return $"Delivery {deliveryCode} for purchase order {poCode} has been finalized.\n\nLines:\n"
            + string.Join("\n", rows)
            + $"\n\nDeliver to: {DefaultLocation}\n\nTropascape Café";
    }

    private static async Task LogAsync(SqlConnection connection, SqlTransaction transaction, Guid actorId, string action, string entityType, Guid entityId, string? metadata, CancellationToken ct)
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

    /// <summary>Today's date in the Philippines (UTC+8).</summary>
    private static DateOnly PhilippineToday()
    {
        return DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).DateTime);
    }

    private static string Humanize(string text)
    {
        return text.Replace('_', ' ');
    }

    private static string Num(decimal value) => value.ToString("#,##0.####", CultureInfo.InvariantCulture);

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
