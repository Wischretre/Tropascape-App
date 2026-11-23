using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Tropascape.Data.Converters;
using Tropascape.Data.Queries;
using Tropascape.Domain.Models;

namespace Tropascape.Data;

/// <summary>
/// Inventory reads and transactional writes against TropascapeDb.
/// Stock figures use StockSql. Each write runs in one transaction: if any check fails, nothing is saved.
/// Business checks that depend on the database state (names, open sessions, participation, free stock) run inside the transaction.
/// </summary>
public sealed class InventoryRepository
{
    private const string LoadError = "Could not load inventory. Try again.";
    private const string SaveError = "Could not save. Try again.";

    private readonly string _connectionString;

    public InventoryRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    // ---------- reads ----------

    public async Task<InventoryKpis> GetKpisAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        const string sql = StockSql.Cte + """
            SELECT
                (SELECT COUNT(*) FROM stock WHERE active = 1) AS total_items,
                (SELECT COUNT(*) FROM stock WHERE active = 1 AND available_qty > 0) AS available_items,
                (SELECT COUNT(*) FROM stock
                  WHERE active = 1 AND minimum_qty_base > 0
                    AND available_qty > 0 AND available_qty < minimum_qty_base) AS low_stock_items,
                (SELECT COUNT(*) FROM stock WHERE active = 1 AND available_qty <= 0) AS out_of_stock_items;
            """;

        IReadOnlyList<InventoryKpis> rows = await SqlQuery.ListAsync(
            _connectionString,
            sql,
            p => SqlQuery.AddToday(p, today),
            r => new InventoryKpis(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3)),
            LoadError,
            cancellationToken);

        return rows[0];
    }

    /// <summary>Stock rows for items, filtered by active state. Filter text is a fixed constant, never user input.</summary>
    public Task<IReadOnlyList<StockItemRow>> GetItemsAsync(InventoryListFilter filter, DateOnly today, CancellationToken cancellationToken = default)
    {
        string whereClause = filter switch
        {
            InventoryListFilter.Active => "WHERE s.active = 1",
            InventoryListFilter.Inactive => "WHERE s.active = 0",
            _ => string.Empty,
        };

        string sql = StockSql.Cte + $"""
            SELECT s.item_id, s.item_code, s.name, s.category, s.unit_name,
                   s.usable_qty, s.reserved_qty, s.available_qty, s.minimum_qty_base, s.active
            FROM stock s
            {whereClause}
            ORDER BY s.name;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            p => SqlQuery.AddToday(p, today),
            r => new StockItemRow(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                r.GetString(4),
                r.GetDecimal(5),
                r.GetDecimal(6),
                r.GetDecimal(7),
                r.GetDecimal(8),
                r.GetBoolean(9)),
            LoadError,
            cancellationToken);
    }

    /// <summary>
    /// Every batch of one item, with stock on hand, active reservations, and whether the batch is usable today.
    /// Batches with no expiry date sort last, then by expiry date and receipt time.
    /// </summary>
    public Task<IReadOnlyList<BatchStockRow>> GetBatchBreakdownAsync(Guid itemId, DateOnly today, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT b.id,
                   b.batch_number,
                   b.expiry_date,
                   b.status,
                   CAST(ISNULL((SELECT SUM(m.qty_base) FROM dbo.inventory_movements m WHERE m.batch_id = b.id), 0) AS DECIMAL(12,4)) AS qty_on_hand,
                   CAST(ISNULL((SELECT SUM(sr.qty_base) FROM dbo.stock_reservations sr WHERE sr.batch_id = b.id AND sr.status = N'active'), 0) AS DECIMAL(12,4)) AS reserved_qty,
                   CASE WHEN b.status = N'available' AND (b.expiry_date IS NULL OR b.expiry_date >= @today) THEN 1 ELSE 0 END AS usable
            FROM dbo.inventory_batches b
            WHERE b.item_id = @itemId
            ORDER BY CASE WHEN b.expiry_date IS NULL THEN 1 ELSE 0 END, b.expiry_date, b.received_at;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            p =>
            {
                SqlQuery.AddToday(p, today);
                p.Add("@itemId", SqlDbType.UniqueIdentifier).Value = itemId;
            },
            r => new BatchStockRow(
                r.GetGuid(0),
                r.GetString(1),
                r.IsDBNull(2) ? (DateOnly?)null : DateOnly.FromDateTime(r.GetDateTime(2)),
                r.GetString(3),
                r.GetDecimal(4),
                r.GetDecimal(5),
                r.GetInt32(6) == 1),
            LoadError,
            cancellationToken);
    }

    public Task<IReadOnlyList<UnitOption>> ListUnitsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT id, unit_code, display_name
            FROM dbo.units_of_measure
            ORDER BY unit_code;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            null,
            r => new UnitOption(r.GetGuid(0), r.GetString(1), r.GetString(2)),
            LoadError,
            cancellationToken);
    }

    /// <summary>Current values of one item and its thresholds, or null when the item does not exist.</summary>
    public async Task<ItemEditModel?> GetItemForEditAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT i.id, i.item_code, i.name, i.category, i.base_unit_id, un.unit_code, i.active,
                   t.minimum_qty_base, t.target_qty_base, t.bulk_threshold_base
            FROM dbo.inventory_items i
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            LEFT JOIN dbo.inventory_thresholds t ON t.item_id = i.id
            WHERE i.id = @itemId;
            """;

        IReadOnlyList<ItemEditModel> rows = await SqlQuery.ListAsync(
            _connectionString,
            sql,
            p => p.Add("@itemId", SqlDbType.UniqueIdentifier).Value = itemId,
            r => new ItemEditModel(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                r.GetGuid(4),
                r.GetString(5),
                r.GetBoolean(6),
                r.IsDBNull(7) ? 0m : r.GetDecimal(7),
                r.IsDBNull(8) ? 0m : r.GetDecimal(8),
                r.IsDBNull(9) ? null : r.GetDecimal(9)),
            LoadError,
            cancellationToken);

        return rows.Count == 0 ? null : rows[0];
    }

    public Task<IReadOnlyList<StocktakingSessionRow>> ListOpenSessionsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT id, session_type, started_at
            FROM dbo.stocktaking_sessions
            WHERE status = N'open'
            ORDER BY started_at DESC;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            null,
            r => new StocktakingSessionRow(
                r.GetGuid(0),
                EnumMapper.FromDb(r.GetString(1), StocktakingSessionType.Weekly),
                r.GetFieldValue<DateTimeOffset>(2)),
            LoadError,
            cancellationToken);
    }

    /// <summary>Counted lines of one session, with the usable system stock they are compared with.</summary>
    public Task<IReadOnlyList<CountLineRow>> ListCountLinesAsync(Guid sessionId, DateOnly today, CancellationToken cancellationToken = default)
    {
        string sql = StockSql.Cte + """
            SELECT l.id, l.item_id, s.name, s.item_code, s.unit_name,
                   l.counted_qty_base, l.recount_qty_base, s.usable_qty
            FROM dbo.stocktaking_lines l
            JOIN stock s ON s.item_id = l.item_id
            WHERE l.session_id = @sessionId
            ORDER BY s.name;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            p =>
            {
                SqlQuery.AddToday(p, today);
                p.Add("@sessionId", SqlDbType.UniqueIdentifier).Value = sessionId;
            },
            r => new CountLineRow(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.IsDBNull(5) ? null : r.GetDecimal(5),
                r.IsDBNull(6) ? null : r.GetDecimal(6),
                r.GetDecimal(7)),
            LoadError,
            cancellationToken);
    }

    /// <summary>Active suppliers that currently offer each item: no end date, or an end date on or after today.</summary>
    public Task<IReadOnlyList<ItemSupplierRow>> ListItemSuppliersAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT si.item_id, s.name
            FROM dbo.supplier_items si
            JOIN dbo.suppliers s ON s.id = si.supplier_id
            WHERE s.active = 1
              AND (si.effective_to IS NULL OR si.effective_to >= @today)
            ORDER BY s.name;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            p => SqlQuery.AddToday(p, today),
            r => new ItemSupplierRow(r.GetGuid(0), r.GetString(1)),
            LoadError,
            cancellationToken);
    }

    // ---------- stocktaking reads (batch 34: web listStocktakingSessions, listParticipants, listCountLines) ----------

    /// <summary>Every stocktaking session, open or closed, newest first.</summary>
    public Task<IReadOnlyList<StocktakingSessionListRow>> ListSessionsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT id, session_type, status, created_by, started_at, closed_at
            FROM dbo.stocktaking_sessions
            ORDER BY started_at DESC;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            null,
            r => new StocktakingSessionListRow(
                r.GetGuid(0),
                EnumMapper.FromDb(r.GetString(1), StocktakingSessionType.Weekly),
                r.GetString(2),
                r.IsDBNull(3) ? null : r.GetGuid(3),
                r.GetFieldValue<DateTimeOffset>(4),
                r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5)),
            LoadError,
            cancellationToken);
    }

    /// <summary>Everyone who joined one session, earliest first.</summary>
    public Task<IReadOnlyList<StocktakingParticipantRow>> ListParticipantsAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT user_id, joined_at
            FROM dbo.stocktaking_participants
            WHERE session_id = @sessionId
            ORDER BY joined_at;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            p => p.Add("@sessionId", SqlDbType.UniqueIdentifier).Value = sessionId,
            r => new StocktakingParticipantRow(r.GetGuid(0), r.GetFieldValue<DateTimeOffset>(1)),
            LoadError,
            cancellationToken);
    }

    /// <summary>Counted lines of one session with the usable system stock and the names of the people who counted.</summary>
    public Task<IReadOnlyList<CountLineDetailRow>> ListCountLineDetailsAsync(Guid sessionId, DateOnly today, CancellationToken cancellationToken = default)
    {
        string sql = StockSql.Cte + """
            SELECT l.id, l.item_id, s.name, s.item_code, s.unit_name,
                   l.counted_qty_base, l.counted_by, l.recount_qty_base, l.recounted_by, s.usable_qty
            FROM dbo.stocktaking_lines l
            JOIN stock s ON s.item_id = l.item_id
            WHERE l.session_id = @sessionId
            ORDER BY s.name;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            p =>
            {
                SqlQuery.AddToday(p, today);
                p.Add("@sessionId", SqlDbType.UniqueIdentifier).Value = sessionId;
            },
            r => new CountLineDetailRow(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.IsDBNull(5) ? null : r.GetDecimal(5),
                r.IsDBNull(6) ? null : r.GetGuid(6),
                r.IsDBNull(7) ? null : r.GetDecimal(7),
                r.IsDBNull(8) ? null : r.GetGuid(8),
                r.GetDecimal(9)),
            LoadError,
            cancellationToken);
    }

    /// <summary>Full names for the given user ids. Ids with no profile are absent from the result.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> ListProfileNamesAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken = default)
    {
        Guid[] ids = userIds.Distinct().ToArray();
        var names = new Dictionary<Guid, string>();
        if (ids.Length == 0)
        {
            return names;
        }

        string[] parameterNames = ids.Select((_, index) => $"@id{index}").ToArray();
        string sql = $"SELECT id, full_name FROM dbo.profiles WHERE id IN ({string.Join(", ", parameterNames)});";

        IReadOnlyList<(Guid Id, string Name)> rows = await SqlQuery.ListAsync(
            _connectionString,
            sql,
            p =>
            {
                for (int index = 0; index < ids.Length; index++)
                {
                    p.Add(parameterNames[index], SqlDbType.UniqueIdentifier).Value = ids[index];
                }
            },
            r => (r.GetGuid(0), r.GetString(1)),
            LoadError,
            cancellationToken);

        foreach ((Guid id, string name) in rows)
        {
            names[id] = name;
        }

        return names;
    }

    // ---------- writes (each runs in one transaction) ----------

    /// <summary>
    /// Creates or edits an item and upserts its thresholds in one transaction.
    /// Names are compared without case and surrounding spaces. Codes for new items are generated (ITM-001, ITM-002, ...).
    /// </summary>
    public async Task<Guid> SaveItemAsync(ItemSaveRequest request, Guid userId, CancellationToken cancellationToken = default)
    {
        return await WriteAsync(async (connection, transaction) =>
        {
            await EnsureUniqueNameAsync(connection, transaction, request.Name, request.ItemId, cancellationToken);

            Guid itemId;

            if (request.ItemId is { } existingId)
            {
                itemId = existingId;

                await using SqlCommand update = Command(connection, transaction, """
                    UPDATE dbo.inventory_items
                    SET name = @name, category = @category, active = @active
                    WHERE id = @itemId;
                    """);
                update.Parameters.AddWithValue("@name", request.Name);
                update.Parameters.AddWithValue("@category", (object?)request.Category ?? DBNull.Value);
                update.Parameters.AddWithValue("@active", request.Active);
                update.Parameters.AddWithValue("@itemId", itemId);

                if (await update.ExecuteNonQueryAsync(cancellationToken) == 0)
                {
                    throw new DataAccessException("This item no longer exists.");
                }
            }
            else
            {
                if (request.BaseUnitId is not { } unitId)
                {
                    throw new DataAccessException("Choose a base unit.");
                }

                itemId = Guid.NewGuid();
                string itemCode = await NextItemCodeAsync(connection, transaction, cancellationToken);

                await using SqlCommand insert = Command(connection, transaction, """
                    INSERT INTO dbo.inventory_items (id, item_code, name, category, base_unit_id, active)
                    VALUES (@itemId, @itemCode, @name, @category, @unitId, @active);
                    """);
                insert.Parameters.AddWithValue("@itemId", itemId);
                insert.Parameters.AddWithValue("@itemCode", itemCode);
                insert.Parameters.AddWithValue("@name", request.Name);
                insert.Parameters.AddWithValue("@category", (object?)request.Category ?? DBNull.Value);
                insert.Parameters.AddWithValue("@unitId", unitId);
                insert.Parameters.AddWithValue("@active", request.Active);
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }

            await UpsertThresholdsAsync(connection, transaction, itemId, request, userId, cancellationToken);
            return itemId;
        }, cancellationToken);
    }

    /// <summary>Records a stock adjustment request. It stays pending and changes no stock.</summary>
    public async Task SaveAdjustmentRequestAsync(AdjustmentRequest request, Guid userId, CancellationToken cancellationToken = default)
    {
        await WriteAsync<bool>(async (connection, transaction) =>
        {
            await using SqlCommand command = Command(connection, transaction, """
                INSERT INTO dbo.inventory_adjustments
                    (id, item_id, batch_id, qty_delta_base, reason, requested_by, status, adjustment_type)
                SELECT @id, @itemId, @batchId, @qty, @reason, @userId, N'pending', N'manual_adjustment'
                WHERE @batchId IS NULL
                   OR EXISTS (SELECT 1 FROM dbo.inventory_batches WHERE id = @batchId AND item_id = @itemId);
                """);
            command.Parameters.AddWithValue("@id", Guid.NewGuid());
            command.Parameters.AddWithValue("@itemId", request.ItemId);
            command.Parameters.AddWithValue("@batchId", (object?)request.BatchId ?? DBNull.Value);
            AddDecimal(command.Parameters, "@qty", request.QtyDelta);
            command.Parameters.AddWithValue("@reason", request.Reason);
            command.Parameters.AddWithValue("@userId", userId);

            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                throw new DataAccessException("That batch does not belong to this item.");
            }

            await NotificationWriter.NotifyPermissionAsync(connection, transaction, "adjust_stock", "adjustment_requested", "inventory_item", request.ItemId, userId, cancellationToken);
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// Records a disposal request for free stock in one batch. Free stock is checked inside the transaction:
    /// the batch must be available, unexpired on the Philippine date, and hold at least the requested quantity.
    /// </summary>
    public async Task SaveDisposalRequestAsync(DisposalRequestInput request, Guid userId, DateOnly today, CancellationToken cancellationToken = default)
    {
        await WriteAsync<bool>(async (connection, transaction) =>
        {
            string status;
            DateTime? expiry;
            decimal freeQty;

            await using (SqlCommand check = Command(connection, transaction, """
                SELECT b.status,
                       b.expiry_date,
                       CAST(ISNULL((SELECT SUM(m.qty_base) FROM dbo.inventory_movements m WHERE m.batch_id = b.id), 0)
                          - ISNULL((SELECT SUM(sr.qty_base) FROM dbo.stock_reservations sr WHERE sr.batch_id = b.id AND sr.status = N'active'), 0)
                       AS DECIMAL(12,4)) AS free_qty
                FROM dbo.inventory_batches b
                WHERE b.id = @batchId AND b.item_id = @itemId;
                """))
            {
                check.Parameters.AddWithValue("@batchId", request.BatchId);
                check.Parameters.AddWithValue("@itemId", request.ItemId);

                await using SqlDataReader reader = await check.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                {
                    throw new DataAccessException("That batch does not belong to this item.");
                }

                status = reader.GetString(0);
                expiry = reader.IsDBNull(1) ? null : reader.GetDateTime(1);
                freeQty = reader.GetDecimal(2);
            }

            bool usable = status == "available" && (expiry is null || DateOnly.FromDateTime(expiry.Value) >= today);
            if (!usable)
            {
                throw new DataAccessException("Only available, unexpired batches can be disposed of.");
            }

            if (request.Qty > freeQty)
            {
                throw new DataAccessException("Not enough free stock in that batch for this quantity.");
            }

            await using SqlCommand insert = Command(connection, transaction, """
                INSERT INTO dbo.disposal_requests
                    (id, item_id, batch_id, qty_base, reason, evidence_ref, status, requested_by)
                VALUES (@id, @itemId, @batchId, @qty, @reason, @evidence, N'pending', @userId);
                """);
            insert.Parameters.AddWithValue("@id", Guid.NewGuid());
            insert.Parameters.AddWithValue("@itemId", request.ItemId);
            insert.Parameters.AddWithValue("@batchId", request.BatchId);
            AddDecimal(insert.Parameters, "@qty", request.Qty);
            insert.Parameters.AddWithValue("@reason", request.Reason);
            insert.Parameters.AddWithValue("@evidence", (object?)request.EvidenceRef ?? DBNull.Value);
            insert.Parameters.AddWithValue("@userId", userId);
            await insert.ExecuteNonQueryAsync(cancellationToken);

            // Migrations 059 and 060: stock holders are told a disposal was requested, except the requester.
            await NotificationWriter.NotifyPermissionAsync(connection, transaction, "adjust_stock", "disposal_requested", "inventory_item", request.ItemId, userId, cancellationToken);

            return true;
        }, cancellationToken);
    }

    public async Task<Guid> CreateStocktakingSessionAsync(StocktakingSessionType sessionType, Guid userId, CancellationToken cancellationToken = default)
    {
        return await WriteAsync(async (connection, transaction) =>
        {
            Guid sessionId = Guid.NewGuid();

            await using SqlCommand command = Command(connection, transaction, """
                INSERT INTO dbo.stocktaking_sessions (id, session_type, created_by, status)
                VALUES (@id, @type, @userId, N'open');
                """);
            command.Parameters.AddWithValue("@id", sessionId);
            command.Parameters.AddWithValue("@type", EnumMapper.ToDb(sessionType));
            command.Parameters.AddWithValue("@userId", userId);
            await command.ExecuteNonQueryAsync(cancellationToken);

            return sessionId;
        }, cancellationToken);
    }

    /// <summary>Joins an open session as yourself. Joining again is harmless.</summary>
    public async Task JoinStocktakingSessionAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken = default)
    {
        await WriteAsync<bool>(async (connection, transaction) =>
        {
            await RequireOpenSessionAsync(connection, transaction, sessionId, cancellationToken);

            await using SqlCommand command = Command(connection, transaction, """
                IF NOT EXISTS (SELECT 1 FROM dbo.stocktaking_participants WHERE session_id = @sessionId AND user_id = @userId)
                    INSERT INTO dbo.stocktaking_participants (session_id, user_id)
                    VALUES (@sessionId, @userId);
                """);
            command.Parameters.AddWithValue("@sessionId", sessionId);
            command.Parameters.AddWithValue("@userId", userId);
            await command.ExecuteNonQueryAsync(cancellationToken);

            return true;
        }, cancellationToken);
    }

    /// <summary>Records the first count of one item. The counter must have joined the open session, and an item is counted once.</summary>
    public async Task AddCountLineAsync(Guid sessionId, Guid itemId, decimal countedQty, Guid userId, CancellationToken cancellationToken = default)
    {
        await WriteAsync<bool>(async (connection, transaction) =>
        {
            await RequireOpenSessionAsync(connection, transaction, sessionId, cancellationToken);
            await RequireParticipantAsync(connection, transaction, sessionId, userId, cancellationToken);

            await using (SqlCommand existing = Command(connection, transaction, """
                SELECT COUNT(1) FROM dbo.stocktaking_lines WHERE session_id = @sessionId AND item_id = @itemId;
                """))
            {
                existing.Parameters.AddWithValue("@sessionId", sessionId);
                existing.Parameters.AddWithValue("@itemId", itemId);

                if (Convert.ToInt32(await existing.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) > 0)
                {
                    throw new DataAccessException("This item was already counted in this session. Record a recount instead.");
                }
            }

            await using SqlCommand insert = Command(connection, transaction, """
                INSERT INTO dbo.stocktaking_lines (id, session_id, item_id, counted_qty_base, counted_by)
                VALUES (@id, @sessionId, @itemId, @qty, @userId);
                """);
            insert.Parameters.AddWithValue("@id", Guid.NewGuid());
            insert.Parameters.AddWithValue("@sessionId", sessionId);
            insert.Parameters.AddWithValue("@itemId", itemId);
            AddDecimal(insert.Parameters, "@qty", countedQty);
            insert.Parameters.AddWithValue("@userId", userId);
            await insert.ExecuteNonQueryAsync(cancellationToken);

            return true;
        }, cancellationToken);
    }

    /// <summary>Records a recount for one line, stored apart from the first count. Same session rules as AddCountLineAsync.</summary>
    public async Task RecordRecountAsync(Guid lineId, decimal recountQty, Guid userId, CancellationToken cancellationToken = default)
    {
        await WriteAsync<bool>(async (connection, transaction) =>
        {
            Guid sessionId;

            await using (SqlCommand find = Command(connection, transaction, """
                SELECT session_id FROM dbo.stocktaking_lines WHERE id = @lineId;
                """))
            {
                find.Parameters.AddWithValue("@lineId", lineId);
                object? value = await find.ExecuteScalarAsync(cancellationToken);

                if (value is not Guid found)
                {
                    throw new DataAccessException("That count line no longer exists.");
                }

                sessionId = found;
            }

            await RequireOpenSessionAsync(connection, transaction, sessionId, cancellationToken);
            await RequireParticipantAsync(connection, transaction, sessionId, userId, cancellationToken);

            await using SqlCommand update = Command(connection, transaction, """
                UPDATE dbo.stocktaking_lines
                SET recount_qty_base = @qty, recounted_by = @userId
                WHERE id = @lineId;
                """);
            AddDecimal(update.Parameters, "@qty", recountQty);
            update.Parameters.AddWithValue("@userId", userId);
            update.Parameters.AddWithValue("@lineId", lineId);
            await update.ExecuteNonQueryAsync(cancellationToken);

            return true;
        }, cancellationToken);
    }

    /// <summary>Closes an open session. Any user with count_stock may close it (checked by the service).</summary>
    public async Task CloseStocktakingSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        await WriteAsync<bool>(async (connection, transaction) =>
        {
            await RequireOpenSessionAsync(connection, transaction, sessionId, cancellationToken);

            await using SqlCommand command = Command(connection, transaction, """
                UPDATE dbo.stocktaking_sessions
                SET status = N'closed', closed_at = SYSDATETIMEOFFSET()
                WHERE id = @sessionId;
                """);
            command.Parameters.AddWithValue("@sessionId", sessionId);
            await command.ExecuteNonQueryAsync(cancellationToken);

            return true;
        }, cancellationToken);
    }

    // ---------- stock history ----------

    /// <summary>Every stock movement for one item, newest first. Names come from profiles, so deactivated employees keep their names.</summary>
    public Task<IReadOnlyList<StockHistoryRow>> ListStockHistoryAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT m.occurred_at, m.movement_type, m.source_type, m.qty_base,
                   b.batch_number, b.expiry_date, ISNULL(pr.full_name, N'Not recorded')
            FROM dbo.inventory_movements m
            LEFT JOIN dbo.inventory_batches b ON b.id = m.batch_id
            LEFT JOIN dbo.profiles pr ON pr.id = m.actor_id
            WHERE m.item_id = @itemId
            ORDER BY m.occurred_at DESC;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            p => p.Add("@itemId", SqlDbType.UniqueIdentifier).Value = itemId,
            r => new StockHistoryRow(
                r.GetFieldValue<DateTimeOffset>(0),
                EnumMapper.FromDb(r.GetString(1), MovementType.Adjustment),
                r.GetString(2),
                r.GetDecimal(3),
                r.IsDBNull(4) ? null : r.GetString(4),
                r.IsDBNull(5) ? (DateOnly?)null : DateOnly.FromDateTime(r.GetDateTime(5)),
                r.GetString(6)),
            LoadError,
            cancellationToken);
    }

    // ---------- approvals (adjust_stock) ----------

    /// <summary>Adjustments waiting for an approver (the Waiting for Approval view).</summary>
    public Task<IReadOnlyList<PendingAdjustmentRow>> ListPendingAdjustmentsAsync(CancellationToken cancellationToken = default)
    {
        return ListAdjustmentRowsAsync(pendingOnly: true, cancellationToken);
    }

    /// <summary>Every adjustment, whatever its status, waiting ones first (the web's status filter, All).</summary>
    public Task<IReadOnlyList<PendingAdjustmentRow>> ListAdjustmentsAsync(CancellationToken cancellationToken = default)
    {
        return ListAdjustmentRowsAsync(pendingOnly: false, cancellationToken);
    }

    private Task<IReadOnlyList<PendingAdjustmentRow>> ListAdjustmentRowsAsync(bool pendingOnly, CancellationToken cancellationToken)
    {
        // The filter text is a fixed constant chosen here, never user input.
        string filter = pendingOnly ? "WHERE a.status = N'pending'" : string.Empty;

        string sql = $"""
            SELECT a.id, a.item_id, a.batch_id, i.name, i.item_code, un.unit_code, b.batch_number,
                   a.qty_delta_base, a.reason, ISNULL(pr.full_name, N'Team Member'), a.status, a.adjustment_type
            FROM dbo.inventory_adjustments a
            JOIN dbo.inventory_items i ON i.id = a.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            LEFT JOIN dbo.inventory_batches b ON b.id = a.batch_id
            LEFT JOIN dbo.profiles pr ON pr.id = a.requested_by
            {filter}
            ORDER BY CASE WHEN a.status = N'pending' THEN 0 ELSE 1 END, i.item_code;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            null,
            r => new PendingAdjustmentRow(
                r.GetGuid(0),
                r.GetGuid(1),
                r.IsDBNull(2) ? (Guid?)null : r.GetGuid(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.IsDBNull(6) ? null : r.GetString(6),
                r.GetDecimal(7),
                r.GetString(8),
                r.GetString(9),
                r.GetString(10),
                r.GetString(11)),
            LoadError,
            cancellationToken);
    }

    public Task<IReadOnlyList<PendingDisposalRow>> ListPendingDisposalsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT d.id, d.item_id, d.batch_id, i.name, i.item_code, un.unit_code, b.batch_number,
                   d.qty_base, d.reason, d.evidence_ref, ISNULL(pr.full_name, N'Team Member'), d.requested_at
            FROM dbo.disposal_requests d
            JOIN dbo.inventory_items i ON i.id = d.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            JOIN dbo.inventory_batches b ON b.id = d.batch_id
            LEFT JOIN dbo.profiles pr ON pr.id = d.requested_by
            WHERE d.status = N'pending'
            ORDER BY d.requested_at;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            null,
            r => new PendingDisposalRow(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetGuid(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetString(6),
                r.GetDecimal(7),
                r.GetString(8),
                r.IsDBNull(9) ? null : r.GetString(9),
                r.GetString(10),
                r.GetFieldValue<DateTimeOffset>(11)),
            LoadError,
            cancellationToken);
    }

    /// <summary>
    /// Approves or rejects a pending adjustment. Approval posts one 'adjustment' movement in the same transaction.
    /// A deduction is checked against free stock first (batch free stock when a batch is named, otherwise item available stock).
    /// </summary>
    public async Task DecideAdjustmentAsync(Guid adjustmentId, bool approve, string? note, Guid userId, DateOnly today, CancellationToken cancellationToken = default)
    {
        await WriteAsync<bool>(async (connection, transaction) =>
        {
            Guid itemId;
            Guid? batchId;
            decimal delta;
            string status;

            await using (SqlCommand read = Command(connection, transaction, """
                SELECT item_id, batch_id, qty_delta_base, status, requested_by
                FROM dbo.inventory_adjustments WITH (UPDLOCK, ROWLOCK)
                WHERE id = @id;
                """))
            {
                read.Parameters.AddWithValue("@id", adjustmentId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(cancellationToken);

                if (!await reader.ReadAsync(cancellationToken))
                {
                    throw new DataAccessException("This request no longer exists.");
                }

                itemId = reader.GetGuid(0);
                batchId = reader.IsDBNull(1) ? (Guid?)null : reader.GetGuid(1);
                delta = reader.GetDecimal(2);
                status = reader.GetString(3);

                // An approver may decide their own request. The requester is kept on the adjustment row for the audit trail.
            }

            if (status != "pending")
            {
                throw new DataAccessException("This request was already decided.");
            }

            if (approve)
            {
                decimal free = batchId is { } named
                    ? await BatchFreeAsync(connection, transaction, named, cancellationToken)
                    : await ItemAvailableAsync(connection, transaction, itemId, today, cancellationToken);

                if (delta < 0 && -delta > free)
                {
                    throw new DataAccessException("Not enough free stock for this deduction.");
                }

                await InsertMovementAsync(connection, transaction, itemId, batchId, "adjustment", delta,
                    "inventory_adjustment", adjustmentId, userId, cancellationToken);
            }

            await using SqlCommand update = Command(connection, transaction, """
                UPDATE dbo.inventory_adjustments
                SET status = @status, approved_by = @userId, decision_note = @note
                WHERE id = @id;
                """);
            update.Parameters.AddWithValue("@status", approve ? "approved" : "rejected");
            update.Parameters.AddWithValue("@userId", userId);
            update.Parameters.AddWithValue("@note", (object?)note ?? DBNull.Value);
            update.Parameters.AddWithValue("@id", adjustmentId);
            await update.ExecuteNonQueryAsync(cancellationToken);

            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// Approves or rejects a disposal request. Approval re-checks that the batch is usable and holds the quantity,
    /// then records the disposal and one negative 'disposal' movement, all in one transaction.
    /// </summary>
    public async Task DecideDisposalAsync(Guid requestId, bool approve, string? note, Guid userId, DateOnly today, CancellationToken cancellationToken = default)
    {
        await WriteAsync<bool>(async (connection, transaction) =>
        {
            Guid itemId;
            Guid batchId;
            decimal qty;
            string reason;
            string? evidence;
            string status;
            Guid requestedBy;

            await using (SqlCommand read = Command(connection, transaction, """
                SELECT item_id, batch_id, qty_base, reason, evidence_ref, status, requested_by
                FROM dbo.disposal_requests WITH (UPDLOCK, ROWLOCK)
                WHERE id = @id;
                """))
            {
                read.Parameters.AddWithValue("@id", requestId);
                await using SqlDataReader reader = await read.ExecuteReaderAsync(cancellationToken);

                if (!await reader.ReadAsync(cancellationToken))
                {
                    throw new DataAccessException("This request no longer exists.");
                }

                itemId = reader.GetGuid(0);
                batchId = reader.GetGuid(1);
                qty = reader.GetDecimal(2);
                reason = reader.GetString(3);
                evidence = reader.IsDBNull(4) ? null : reader.GetString(4);
                status = reader.GetString(5);
                requestedBy = reader.GetGuid(6);

                // An approver may decide their own request. The requester is kept on the disposal row for the audit trail.
            }

            if (status != "pending")
            {
                throw new DataAccessException("This request was already decided.");
            }

            Guid? disposalId = null;

            if (approve)
            {
                string batchStatus;
                DateTime? expiry;

                await using (SqlCommand batch = Command(connection, transaction, """
                    SELECT status, expiry_date FROM dbo.inventory_batches WHERE id = @batchId;
                    """))
                {
                    batch.Parameters.AddWithValue("@batchId", batchId);
                    await using SqlDataReader batchReader = await batch.ExecuteReaderAsync(cancellationToken);

                    if (!await batchReader.ReadAsync(cancellationToken))
                    {
                        throw new DataAccessException("That batch no longer exists.");
                    }

                    batchStatus = batchReader.GetString(0);
                    expiry = batchReader.IsDBNull(1) ? null : batchReader.GetDateTime(1);
                }

                bool usable = batchStatus == "available" && (expiry is null || DateOnly.FromDateTime(expiry.Value) >= today);
                if (!usable)
                {
                    throw new DataAccessException("Only available, unexpired batches can be disposed of.");
                }

                if (qty > await BatchFreeAsync(connection, transaction, batchId, cancellationToken))
                {
                    throw new DataAccessException("Not enough free stock in that batch for this quantity.");
                }

                Guid newDisposalId = Guid.NewGuid();

                await using (SqlCommand insertDisposal = Command(connection, transaction, """
                    INSERT INTO dbo.disposals (id, batch_id, qty_base, reason, authorized_by, disposed_by, evidence_ref)
                    VALUES (@id, @batchId, @qty, @reason, @userId, @userId, @evidence);
                    """))
                {
                    insertDisposal.Parameters.AddWithValue("@id", newDisposalId);
                    insertDisposal.Parameters.AddWithValue("@batchId", batchId);
                    AddDecimal(insertDisposal.Parameters, "@qty", qty);
                    insertDisposal.Parameters.AddWithValue("@reason", reason);
                    insertDisposal.Parameters.AddWithValue("@userId", userId);
                    insertDisposal.Parameters.AddWithValue("@evidence", (object?)evidence ?? DBNull.Value);
                    await insertDisposal.ExecuteNonQueryAsync(cancellationToken);
                }

                await InsertMovementAsync(connection, transaction, itemId, batchId, "disposal", -qty,
                    "disposal", newDisposalId, userId, cancellationToken);

                disposalId = newDisposalId;
            }

            await using SqlCommand update = Command(connection, transaction, """
                UPDATE dbo.disposal_requests
                SET status = @status,
                    decided_by = @userId,
                    decided_at = SYSDATETIMEOFFSET(),
                    decision_note = @note,
                    disposal_id = @disposalId
                WHERE id = @id;
                """);
            update.Parameters.AddWithValue("@status", approve ? "approved" : "rejected");
            update.Parameters.AddWithValue("@userId", userId);
            update.Parameters.AddWithValue("@note", (object?)note ?? DBNull.Value);
            update.Parameters.AddWithValue("@disposalId", (object?)disposalId ?? DBNull.Value);
            update.Parameters.AddWithValue("@id", requestId);
            await update.ExecuteNonQueryAsync(cancellationToken);

            // Migration 059: the requester is told the disposal was approved or rejected.
            await NotificationWriter.NotifyUserAsync(connection, transaction, requestedBy, approve ? "disposal_approved" : "disposal_rejected", "inventory_item", itemId, cancellationToken);

            return true;
        }, cancellationToken);
    }

    // ---------- helpers ----------

    /// <summary>Runs one unit of work in a transaction. Commits on success, rolls back on any failure.</summary>
    private async Task<T> WriteAsync<T>(Func<SqlConnection, SqlTransaction, Task<T>> work, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            await using SqlTransaction transaction = connection.BeginTransaction();

            try
            {
                T result = await work(connection, transaction);
                await transaction.CommitAsync(cancellationToken);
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

    private static async Task<decimal> BatchFreeAsync(SqlConnection connection, SqlTransaction transaction, Guid batchId, CancellationToken cancellationToken)
    {
        await using SqlCommand command = Command(connection, transaction, """
            SELECT CAST(ISNULL((SELECT SUM(m.qty_base) FROM dbo.inventory_movements m WHERE m.batch_id = @batchId), 0)
                      - ISNULL((SELECT SUM(sr.qty_base) FROM dbo.stock_reservations sr WHERE sr.batch_id = @batchId AND sr.status = N'active'), 0)
                   AS DECIMAL(12,4));
            """);
        command.Parameters.AddWithValue("@batchId", batchId);
        return Convert.ToDecimal(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    /// <summary>Available stock for one item (usable minus active reservations), from the shared stock rules.</summary>
    private static async Task<decimal> ItemAvailableAsync(SqlConnection connection, SqlTransaction transaction, Guid itemId, DateOnly today, CancellationToken cancellationToken)
    {
        await using SqlCommand command = Command(connection, transaction, StockSql.Cte + """
            SELECT ISNULL((SELECT available_qty FROM stock WHERE item_id = @itemId), 0);
            """);
        command.Parameters.AddWithValue("@itemId", itemId);
        SqlQuery.AddToday(command.Parameters, today);
        return Convert.ToDecimal(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task InsertMovementAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        Guid itemId,
        Guid? batchId,
        string movementType,
        decimal qty,
        string sourceType,
        Guid sourceId,
        Guid actorId,
        CancellationToken cancellationToken)
    {
        await using SqlCommand command = Command(connection, transaction, """
            INSERT INTO dbo.inventory_movements
                (id, item_id, batch_id, movement_type, qty_base, source_type, source_id, actor_id)
            VALUES (@id, @itemId, @batchId, @type, @qty, @sourceType, @sourceId, @actorId);
            """);
        command.Parameters.AddWithValue("@id", Guid.NewGuid());
        command.Parameters.AddWithValue("@itemId", itemId);
        command.Parameters.AddWithValue("@batchId", (object?)batchId ?? DBNull.Value);
        command.Parameters.AddWithValue("@type", movementType);
        AddDecimal(command.Parameters, "@qty", qty);
        command.Parameters.AddWithValue("@sourceType", sourceType);
        command.Parameters.AddWithValue("@sourceId", sourceId);
        command.Parameters.AddWithValue("@actorId", actorId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static SqlCommand Command(SqlConnection connection, SqlTransaction transaction, string sql)
    {
        return new SqlCommand(sql, connection, transaction);
    }

    /// <summary>Decimal parameter with the column's precision (12,4). AddWithValue would infer a scale that can truncate.</summary>
    private static void AddDecimal(SqlParameterCollection parameters, string name, decimal value)
    {
        SqlParameter parameter = parameters.Add(name, SqlDbType.Decimal);
        parameter.Precision = 12;
        parameter.Scale = 4;
        parameter.Value = value;
    }

    private static async Task EnsureUniqueNameAsync(SqlConnection connection, SqlTransaction transaction, string name, Guid? itemId, CancellationToken cancellationToken)
    {
        await using SqlCommand command = Command(connection, transaction, """
            SELECT TOP (1) 1
            FROM dbo.inventory_items WITH (UPDLOCK, HOLDLOCK)
            WHERE LOWER(LTRIM(RTRIM(name))) = LOWER(LTRIM(RTRIM(@name)))
              AND (@itemId IS NULL OR id <> @itemId);
            """);
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@itemId", (object?)itemId ?? DBNull.Value);

        if (await command.ExecuteScalarAsync(cancellationToken) is not null)
        {
            throw new DataAccessException("An item with this name already exists. Use a different name.");
        }
    }

    /// <summary>Next code in the ITM-001 sequence, from the highest existing code.</summary>
    private static async Task<string> NextItemCodeAsync(SqlConnection connection, SqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using SqlCommand command = Command(connection, transaction, """
            SELECT TOP (1) item_code
            FROM dbo.inventory_items WITH (UPDLOCK, HOLDLOCK)
            WHERE item_code LIKE N'ITM-%'
            ORDER BY item_code DESC;
            """);

        string? last = await command.ExecuteScalarAsync(cancellationToken) as string;
        int number = 0;

        if (last is not null)
        {
            int.TryParse(new string(last.Where(char.IsDigit).ToArray()), NumberStyles.None, CultureInfo.InvariantCulture, out number);
        }

        return "ITM-" + (number + 1).ToString("D3", CultureInfo.InvariantCulture);
    }

    private static async Task UpsertThresholdsAsync(SqlConnection connection, SqlTransaction transaction, Guid itemId, ItemSaveRequest request, Guid userId, CancellationToken cancellationToken)
    {
        await using SqlCommand command = Command(connection, transaction, """
            MERGE dbo.inventory_thresholds AS target
            USING (SELECT @itemId AS item_id) AS source
               ON target.item_id = source.item_id
            WHEN MATCHED THEN
                UPDATE SET minimum_qty_base = @minimum,
                           target_qty_base = @target,
                           bulk_threshold_base = @bulk,
                           updated_by = @userId,
                           updated_at = SYSDATETIMEOFFSET()
            WHEN NOT MATCHED THEN
                INSERT (item_id, minimum_qty_base, target_qty_base, bulk_threshold_base, updated_by)
                VALUES (@itemId, @minimum, @target, @bulk, @userId);
            """);
        command.Parameters.AddWithValue("@itemId", itemId);
        AddDecimal(command.Parameters, "@minimum", request.MinimumQty);
        AddDecimal(command.Parameters, "@target", request.TargetQty);
        AddDecimal(command.Parameters, "@bulk", request.BulkThreshold);
        command.Parameters.AddWithValue("@userId", userId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task RequireOpenSessionAsync(SqlConnection connection, SqlTransaction transaction, Guid sessionId, CancellationToken cancellationToken)
    {
        await using SqlCommand command = Command(connection, transaction, """
            SELECT status FROM dbo.stocktaking_sessions WHERE id = @sessionId;
            """);
        command.Parameters.AddWithValue("@sessionId", sessionId);

        string? status = await command.ExecuteScalarAsync(cancellationToken) as string;

        if (status is null)
        {
            throw new DataAccessException("This stocktaking session no longer exists.");
        }

        if (status != "open")
        {
            throw new DataAccessException("This stocktaking session is closed.");
        }
    }

    private static async Task RequireParticipantAsync(SqlConnection connection, SqlTransaction transaction, Guid sessionId, Guid userId, CancellationToken cancellationToken)
    {
        await using SqlCommand command = Command(connection, transaction, """
            SELECT COUNT(1) FROM dbo.stocktaking_participants WHERE session_id = @sessionId AND user_id = @userId;
            """);
        command.Parameters.AddWithValue("@sessionId", sessionId);
        command.Parameters.AddWithValue("@userId", userId);

        if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) == 0)
        {
            throw new DataAccessException("Join this stocktaking session before you count.");
        }
    }
}
