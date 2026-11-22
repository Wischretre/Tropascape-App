namespace Tropascape.Domain.Models;

/// <summary>One notification for the signed-in user.</summary>
public sealed record NotificationRow(
    Guid Id,
    string Type,
    string Text,
    string? SourceType,
    Guid? SourceId,
    DateTimeOffset CreatedAt,
    bool Unread);

/// <summary>The newest notifications and the unread count for the bell.</summary>
public sealed record NotificationFeed(IReadOnlyList<NotificationRow> Items, int UnreadCount);

/// <summary>Plain-language labels for notification types. Shared by the bell popover and any future list.</summary>
public static class NotificationTypes
{
    private static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["requisition_created"] = "New requisition submitted",
        ["requisition_pending_approval"] = "Request waiting for your approval",
        ["requisition_line_approved"] = "Your request line was approved",
        ["requisition_line_rejected"] = "Your request line was rejected",
        ["requisition_ready_for_collection"] = "Items issued, ready for collection",
        ["requisition_cancellation_requested"] = "A cancellation was requested",
        ["requisition_cancellation_approved"] = "Your cancellation was approved",
        ["requisition_cancellation_rejected"] = "Your cancellation was rejected",
        ["requisition_stock_shortage"] = "Stock shortage for a request",
        ["requisition_collection_overdue"] = "Collection overdue (over 24 hours)",
        ["inventory_low_stock"] = "Low stock",
        ["adjustment_requested"] = "Stock adjustment requested",
        ["delivery_discrepancy_recorded"] = "Delivery discrepancy recorded",
        ["delivery_correction_requested"] = "Delivery correction requested",
        ["delivery_correction_approved"] = "Your delivery correction was approved",
        ["delivery_correction_rejected"] = "Your delivery correction was rejected",
        ["purchase_order_reminder_12h"] = "Supplier has not confirmed (12 hours)",
        ["purchase_order_alert_24h"] = "Supplier has not confirmed (24 hours)",
        ["purchase_order_auto_cancelled"] = "Purchase order auto-cancelled (48 hours)",
        ["purchase_order_change_requested"] = "Purchase order change requested",
        ["purchase_order_change_approved"] = "Purchase order change approved",
        ["purchase_order_change_rejected"] = "Purchase order change rejected",
        ["purchase_order_draft_for_approval"] = "Draft purchase order waiting for approval",
        ["purchase_order_next_best_draft"] = "Next-best supplier draft ready for approval",
        ["purchase_order_no_alternative_supplier"] = "No alternative supplier for an order",
        ["purchase_order_confirmed"] = "Supplier confirmed a purchase order",
        ["purchase_order_call_supplier"] = "Approved order: call the supplier to confirm",
        ["repf_submitted"] = "Restock form submitted",
        ["repf_needs_prices"] = "Restock Form needs a supplier price before drafts can be made",
    };

    public static string Label(string type)
    {
        return Labels.TryGetValue(type, out string? label) ? label : type.Replace('_', ' ');
    }
}
