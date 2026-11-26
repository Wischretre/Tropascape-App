using System.Drawing;
using System.Text.RegularExpressions;
using Tropascape.Domain.Models;

namespace Tropascape.WinForms.Components;

/// <summary>Where a notification opens. Copied from the web notificationLink rules (notificationLabels.js).</summary>
public enum NotificationDestination
{
    None,
    Requisition,
    InventoryItem,
    RestockForm,
    PurchasingOrders,
    PurchasingDrafts,
    PurchasingChanges,
    Delivery,
    DeliveryRecord,
}

/// <summary>Maps a notification to its destination and its severity colour, using the same rules as the web app.</summary>
public static class NotificationRouter
{
    private static readonly string[] DraftTypes =
    {
        "purchase_order_draft_for_approval",
        "purchase_order_next_best_draft",
        "purchase_order_no_alternative_supplier",
    };

    private static readonly string[] ChangeTypes =
    {
        "purchase_order_change_requested",
        "purchase_order_change_approved",
        "purchase_order_change_rejected",
    };

    private static readonly Regex DangerPattern = new(
        "cancel|alert|overdue|shortage|low_stock|discrepancy|rejected|needs_prices|no_alternative",
        RegexOptions.CultureInvariant);

    private static readonly Regex SunPattern = new(
        "pending|waiting|approval|draft|call_supplier|reminder|correction|change_requested|next_best|submitted",
        RegexOptions.CultureInvariant);

    public static NotificationDestination DestinationFor(NotificationRow notification)
    {
        return notification.SourceType switch
        {
            "requisition" when notification.SourceId is not null => NotificationDestination.Requisition,
            "inventory_item" when notification.SourceId is not null => NotificationDestination.InventoryItem,
            "replenishment_form" when notification.SourceId is not null => NotificationDestination.RestockForm,
            "purchase_order" when ChangeTypes.Contains(notification.Type) => NotificationDestination.PurchasingChanges,
            "purchase_order" when DraftTypes.Contains(notification.Type) => NotificationDestination.PurchasingDrafts,
            "purchase_order" => NotificationDestination.PurchasingOrders,
            "delivery" when notification.SourceId is not null => NotificationDestination.DeliveryRecord,
            "delivery" => NotificationDestination.Delivery,
            _ => NotificationDestination.None,
        };
    }

    /// <summary>Red for problems, amber for something to do, green for information (web toneOf).</summary>
    public static Color ToneColor(string type)
    {
        if (DangerPattern.IsMatch(type))
        {
            return Theme.Danger;
        }

        return SunPattern.IsMatch(type) ? Theme.Sun : Theme.Sage;
    }
}
