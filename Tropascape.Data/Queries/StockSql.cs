namespace Tropascape.Data.Queries;

/// <summary>
/// The stock rules, written once and shared by every stock query so Dashboard and Inventory always agree.
///
/// Usable stock: movements with no batch, plus movements in batches that are 'available' and not expired.
///               "Not expired" means expiry_date is null or on/after @today (Philippine date, passed in by the service).
/// Reserved:     active stock reservations on usable batches (or with no batch), the same rule as the web (inventoryService.js).
/// Available:    usable minus reserved.
///
/// The CTE defines a relation named "stock" with one row per item. Callers must add the @today parameter.
/// </summary>
internal static class StockSql
{
    public const string Cte = """
        WITH usable AS (
            SELECT m.item_id, SUM(m.qty_base) AS usable_qty
            FROM dbo.inventory_movements m
            LEFT JOIN dbo.inventory_batches b ON b.id = m.batch_id
            WHERE m.batch_id IS NULL
               OR (b.status = N'available' AND (b.expiry_date IS NULL OR b.expiry_date >= @today))
            GROUP BY m.item_id
        ),
        reserved AS (
            SELECT r.item_id, SUM(r.qty_base) AS reserved_qty
            FROM dbo.stock_reservations r
            LEFT JOIN dbo.inventory_batches b ON b.id = r.batch_id
            WHERE r.status = N'active'
              AND (r.batch_id IS NULL
                   OR (b.status = N'available' AND (b.expiry_date IS NULL OR b.expiry_date >= @today)))
            GROUP BY r.item_id
        ),
        stock AS (
            SELECT i.id AS item_id,
                   i.item_code,
                   i.name,
                   i.category,
                   i.active,
                   un.display_name AS unit_name,
                   CAST(ISNULL(u.usable_qty, 0) AS DECIMAL(12,4)) AS usable_qty,
                   CAST(ISNULL(r.reserved_qty, 0) AS DECIMAL(12,4)) AS reserved_qty,
                   CAST(ISNULL(u.usable_qty, 0) - ISNULL(r.reserved_qty, 0) AS DECIMAL(12,4)) AS available_qty,
                   CAST(ISNULL(t.minimum_qty_base, 0) AS DECIMAL(12,4)) AS minimum_qty_base
            FROM dbo.inventory_items i
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            LEFT JOIN usable u ON u.item_id = i.id
            LEFT JOIN reserved r ON r.item_id = i.id
            LEFT JOIN dbo.inventory_thresholds t ON t.item_id = i.id
        )
        """;
}
