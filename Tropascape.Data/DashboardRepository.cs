using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Tropascape.Data.Converters;
using Tropascape.Data.Queries;
using Tropascape.Domain.Models;

namespace Tropascape.Data;

/// <summary>
/// Read-only dashboard queries against TropascapeDb.
/// Stock figures use the rules in StockSql. Requisition and delivery figures use the status text stored in SQL.
/// </summary>
public sealed class DashboardRepository
{
    private const string LoadError = "Could not load the dashboard. Try again.";

    private readonly string _connectionString;

    public DashboardRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    public async Task<DashboardKpis> GetKpisAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        const string sql = StockSql.Cte + """
            SELECT
                (SELECT COUNT(*) FROM dbo.inventory_items WHERE active = 1) AS total_items,
                (SELECT COUNT(*) FROM stock
                  WHERE active = 1 AND minimum_qty_base > 0
                    AND available_qty > 0 AND available_qty < minimum_qty_base) AS low_stock_items,
                (SELECT COUNT(*) FROM dbo.requisitions WHERE status = N'submitted') AS pending_requisitions,
                (SELECT COUNT(*) FROM dbo.purchase_orders WHERE status = N'draft') AS pending_purchase_orders,
                (SELECT COUNT(*) FROM dbo.deliveries WHERE status IN (N'receiving', N'inspection')) AS ongoing_deliveries;
            """;

        IReadOnlyList<DashboardKpis> rows = await SqlQuery.ListAsync(
            _connectionString,
            sql,
            p => SqlQuery.AddToday(p, today),
            r => new DashboardKpis(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4)),
            LoadError,
            cancellationToken);

        // Aggregate subqueries always return exactly one row.
        return rows[0];
    }

    /// <summary>Items at or below their minimum threshold, including items that are out of stock.</summary>
    public Task<IReadOnlyList<LowStockAlert>> GetLowStockAlertsAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        const string sql = StockSql.Cte + """
            SELECT TOP (50) s.item_code, s.name, s.unit_name, s.available_qty, s.minimum_qty_base
            FROM stock s
            WHERE s.active = 1
              AND s.minimum_qty_base > 0
              AND s.available_qty < s.minimum_qty_base
            ORDER BY s.available_qty ASC, s.item_code ASC;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            p => SqlQuery.AddToday(p, today),
            r => new LowStockAlert(r.GetString(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.GetDecimal(4)),
            LoadError,
            cancellationToken);
    }

    public Task<IReadOnlyList<RecentRequisition>> GetRecentRequisitionsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT TOP (10) r.requisition_code,
                   pr.full_name,
                   r.submitted_at,
                   (SELECT COUNT(*) FROM dbo.requisition_lines rl WHERE rl.requisition_id = r.id) AS item_count,
                   r.status
            FROM dbo.requisitions r
            JOIN dbo.profiles pr ON pr.id = r.requester_id
            ORDER BY r.created_at DESC;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            null,
            r => new RecentRequisition(
                r.GetString(0),
                r.GetString(1),
                r.IsDBNull(2) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(2),
                r.GetInt32(3),
                r.GetString(4)),
            LoadError,
            cancellationToken);
    }

    public Task<IReadOnlyList<DeliveryOverviewRow>> GetDeliveryOverviewAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT TOP (10) d.delivery_code, po.po_code, s.name, d.status, d.received_at
            FROM dbo.deliveries d
            JOIN dbo.purchase_orders po ON po.id = d.po_id
            JOIN dbo.suppliers s ON s.id = po.supplier_id
            ORDER BY d.received_at DESC;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            null,
            r => new DeliveryOverviewRow(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                EnumMapper.FromDb(r.GetString(3), DeliveryStatus.Receiving),
                r.GetFieldValue<DateTimeOffset>(4)),
            LoadError,
            cancellationToken);
    }

    public Task<IReadOnlyList<ActivityRow>> GetRecentActivitiesAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT TOP (30) COALESCE(pr.full_name, N'Not recorded') AS actor_name,
                   al.action,
                   al.entity_type,
                   al.occurred_at
            FROM dbo.activity_logs al
            LEFT JOIN dbo.profiles pr ON pr.id = al.actor_id
            ORDER BY al.occurred_at DESC;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            null,
            r => new ActivityRow(r.GetString(0), r.GetString(1), r.GetString(2), r.GetFieldValue<DateTimeOffset>(3)),
            LoadError,
            cancellationToken);
    }

    /// <summary>
    /// Everything the Weekly Summary PDF lists (web Dashboard.js downloadWeeklySummary). "Last 7 days" is the seven days before now.
    /// Each section uses the same status rules as its own module.
    /// </summary>
    public async Task<WeeklySummaryData> GetWeeklySummaryAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        DateTimeOffset since = DateTimeOffset.UtcNow.AddDays(-7);
        static void AddSince(SqlParameterCollection p, DateTimeOffset value) =>
            p.Add("@since", SqlDbType.DateTimeOffset).Value = value;

        IReadOnlyList<WeeklyStockLine> stock = await SqlQuery.ListAsync(_connectionString, StockSql.Cte + """
            SELECT s.name, s.item_code, ISNULL(i.category, N''), s.available_qty, s.minimum_qty_base, s.unit_name,
                   ISNULL(STUFF((SELECT DISTINCT N', ' + sup.name
                                 FROM dbo.supplier_items si
                                 JOIN dbo.suppliers sup ON sup.id = si.supplier_id AND sup.active = 1
                                 JOIN dbo.inventory_items ii ON ii.id = si.item_id
                                 WHERE ii.item_code = s.item_code AND si.quoted_price IS NOT NULL
                                   AND (si.effective_to IS NULL OR si.effective_to >= @today)
                                 FOR XML PATH(N'')), 1, 2, N''), N''),
                   CASE WHEN s.available_qty <= 0 THEN 1 ELSE 0 END
            FROM stock s
            JOIN dbo.inventory_items i ON i.item_code = s.item_code
            WHERE s.active = 1
              AND s.minimum_qty_base > 0
              AND s.available_qty < s.minimum_qty_base
            ORDER BY s.available_qty ASC, s.item_code ASC;
            """,
            p => SqlQuery.AddToday(p, today),
            r => new WeeklyStockLine(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetDecimal(3),
                r.GetDecimal(4),
                r.GetString(5),
                r.GetString(6),
                r.GetInt32(7) == 1),
            LoadError, cancellationToken);

        const string requisitionColumns = """
            SELECT r.requisition_code, pr.full_name, i.name, rl.requested_qty_base, un.unit_code, rl.status, r.submitted_at
            FROM dbo.requisition_lines rl
            JOIN dbo.requisitions r ON r.id = rl.requisition_id
            JOIN dbo.profiles pr ON pr.id = r.requester_id
            JOIN dbo.inventory_items i ON i.id = rl.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            """;

        IReadOnlyList<WeeklyRequisitionLine> pending = await SqlQuery.ListAsync(_connectionString,
            requisitionColumns + " WHERE rl.status = N'pending' ORDER BY r.submitted_at DESC;",
            null,
            MapRequisitionLine,
            LoadError, cancellationToken);

        IReadOnlyList<WeeklyRequisitionLine> recent = await SqlQuery.ListAsync(_connectionString,
            requisitionColumns + " WHERE r.submitted_at >= @since ORDER BY r.submitted_at DESC;",
            p => AddSince(p, since),
            MapRequisitionLine,
            LoadError, cancellationToken);

        IReadOnlyList<(Guid Id, string Code, string Supplier, string Status, bool Urgent, DateTimeOffset? Issued, DateTimeOffset? Promised)> orderHeaders =
            await SqlQuery.ListAsync(_connectionString, """
            SELECT po.id, po.po_code, s.name, po.status, po.is_urgent, po.issued_at, po.promised_at
            FROM dbo.purchase_orders po
            JOIN dbo.suppliers s ON s.id = po.supplier_id
            WHERE po.status IN (N'issued', N'supplier_confirmed', N'partially_delivered')
            ORDER BY po.po_code;
            """,
            null,
            r => (
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetBoolean(4),
                r.IsDBNull(5) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(5),
                r.IsDBNull(6) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(6)),
            LoadError, cancellationToken);

        IReadOnlyList<(Guid PoId, string Item, decimal Qty, string Unit, decimal Price)> orderLines =
            await SqlQuery.ListAsync(_connectionString, """
            SELECT pl.po_id, i.name, pl.ordered_qty_base, un.unit_code, ISNULL(pl.unit_price, 0)
            FROM dbo.purchase_order_lines pl
            JOIN dbo.purchase_orders po ON po.id = pl.po_id
            JOIN dbo.inventory_items i ON i.id = pl.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            WHERE po.status IN (N'issued', N'supplier_confirmed', N'partially_delivered')
            ORDER BY i.name;
            """,
            null,
            r => (r.GetGuid(0), r.GetString(1), r.GetDecimal(2), r.GetString(3), r.GetDecimal(4)),
            LoadError, cancellationToken);

        List<WeeklyOrder> orders = orderHeaders.Select(h =>
        {
            var lines = orderLines.Where(l => l.PoId == h.Id).ToList();
            string items = string.Join("; ", lines.Select(l =>
                $"{l.Item} × {l.Qty.ToString("#,##0.####", CultureInfo.InvariantCulture)} {l.Unit}"));
            decimal total = lines.Sum(l => l.Qty * l.Price);

            return new WeeklyOrder(h.Code, h.Supplier, h.Status, h.Urgent, h.Status == "issued", h.Issued, h.Promised, items, total);
        }).ToList();

        const string deliveryColumns = """
            SELECT d.delivery_code, po.po_code, s.name, d.status, d.received_at, ISNULL(p.full_name, N'Not recorded')
            FROM dbo.deliveries d
            JOIN dbo.purchase_orders po ON po.id = d.po_id
            JOIN dbo.suppliers s ON s.id = po.supplier_id
            LEFT JOIN dbo.profiles p ON p.id = d.received_by
            """;

        IReadOnlyList<WeeklyDelivery> inProgress = await SqlQuery.ListAsync(_connectionString,
            deliveryColumns + " WHERE d.status IN (N'receiving', N'inspection') ORDER BY d.received_at DESC;",
            null,
            MapDelivery,
            LoadError, cancellationToken);

        IReadOnlyList<WeeklyDelivery> completed = await SqlQuery.ListAsync(_connectionString,
            deliveryColumns + " WHERE d.status IN (N'finalized', N'closed') AND d.received_at >= @since ORDER BY d.received_at DESC;",
            p => AddSince(p, since),
            MapDelivery,
            LoadError, cancellationToken);

        IReadOnlyList<WeeklyDiscrepancy> discrepancies = await SqlQuery.ListAsync(_connectionString, """
            SELECT d.delivery_code, po.po_code, i.name, dd.discrepancy_type, dd.qty_base, un.unit_code, ISNULL(dd.description, N'')
            FROM dbo.delivery_discrepancies dd
            JOIN dbo.delivery_lines dl ON dl.id = dd.delivery_line_id
            JOIN dbo.deliveries d ON d.id = dl.delivery_id
            JOIN dbo.purchase_orders po ON po.id = d.po_id
            JOIN dbo.inventory_items i ON i.id = dl.item_id
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            WHERE dd.status = N'open'
            ORDER BY d.delivery_code DESC;
            """,
            null,
            r => new WeeklyDiscrepancy(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetString(5), r.GetString(6)),
            LoadError, cancellationToken);

        return new WeeklySummaryData(stock, pending, recent, orders, inProgress, completed, discrepancies);
    }

    private static WeeklyRequisitionLine MapRequisitionLine(SqlDataReader r) => new(
        r.GetString(0),
        r.GetString(1),
        r.GetString(2),
        r.GetDecimal(3),
        r.GetString(4),
        r.GetString(5),
        r.IsDBNull(6) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(6));

    private static WeeklyDelivery MapDelivery(SqlDataReader r) => new(
        r.GetString(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        r.IsDBNull(4) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(4),
        r.GetString(5));
}
