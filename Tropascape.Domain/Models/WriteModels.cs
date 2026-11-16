namespace Tropascape.Domain.Models;

// Write-side request shapes and a few read shapes for the inventory forms.
// Records hold data only; no database or framework code lives here.

/// <summary>A unit of measure offered in the item form.</summary>
public sealed record UnitOption(Guid Id, string UnitCode, string DisplayName);

/// <summary>Current values of one item, for the edit form.</summary>
public sealed record ItemEditModel(
    Guid ItemId,
    string ItemCode,
    string Name,
    string? Category,
    Guid BaseUnitId,
    string UnitCode,
    bool Active,
    decimal MinimumQty,
    decimal TargetQty,
    decimal? BulkThreshold);

/// <summary>
/// Create an item (ItemId null) or edit one, with its thresholds. Saved in a single transaction.
/// Catalog fields need manage_settings; thresholds need configure_thresholds.
/// </summary>
public sealed record ItemSaveRequest(
    Guid? ItemId,
    string Name,
    string? Category,
    Guid? BaseUnitId,
    bool Active,
    decimal MinimumQty,
    decimal TargetQty,
    decimal BulkThreshold);

/// <summary>A stock adjustment request. It stays pending until an approver with adjust_stock decides it.</summary>
public sealed record AdjustmentRequest(Guid ItemId, Guid? BatchId, decimal QtyDelta, string Reason);

/// <summary>A disposal request for free stock in one batch. Stock changes only when it is approved.</summary>
public sealed record DisposalRequestInput(Guid ItemId, Guid BatchId, decimal Qty, string Reason, string? EvidenceRef);

/// <summary>A stocktaking session in the list, open or closed (web listStocktakingSessions).</summary>
public sealed record StocktakingSessionListRow(
    Guid SessionId,
    StocktakingSessionType SessionType,
    string Status,
    Guid? CreatedBy,
    DateTimeOffset StartedAt,
    DateTimeOffset? ClosedAt);

/// <summary>A person who joined a session (web listParticipants).</summary>
public sealed record StocktakingParticipantRow(Guid UserId, DateTimeOffset JoinedAt);

/// <summary>An open stocktaking session.</summary>
public sealed record StocktakingSessionRow(Guid SessionId, StocktakingSessionType SessionType, DateTimeOffset StartedAt);

/// <summary>
/// One counted item with the people who counted it (web listCountLines with counter names).
/// SystemQty is usable stock, the figure the count is compared with.
/// </summary>
public sealed record CountLineDetailRow(
    Guid LineId,
    Guid ItemId,
    string ItemName,
    string ItemCode,
    string UnitName,
    decimal? CountedQty,
    Guid? CountedBy,
    decimal? RecountQty,
    Guid? RecountedBy,
    decimal SystemQty)
{
    public bool HasSecondCount => RecountQty is not null;

    /// <summary>The recount when there is one, otherwise the first count (web countVariance).</summary>
    public decimal? FinalCount => RecountQty ?? CountedQty;

    /// <summary>Recount minus first count. Null when there is no second count (web Recount Difference).</summary>
    public decimal? RecountDifference => RecountQty is { } recount && CountedQty is { } first ? recount - first : null;

    /// <summary>Final count minus system stock. Null when nothing was counted (web Difference from System).</summary>
    public decimal? Variance => FinalCount is { } counted ? counted - SystemQty : null;
}

/// <summary>One counted item in a session. SystemQty is the usable stock the count is compared with.</summary>
public sealed record CountLineRow(
    Guid LineId,
    Guid ItemId,
    string ItemName,
    string ItemCode,
    string UnitName,
    decimal? CountedQty,
    decimal? RecountQty,
    decimal SystemQty)
{
    /// <summary>The recount when there is one, otherwise the first count. Null when nothing was counted.</summary>
    public decimal? FinalCount => RecountQty ?? CountedQty;

    /// <summary>Counted minus system stock. Null when nothing was counted.</summary>
    public decimal? Variance => FinalCount is { } counted ? counted - SystemQty : null;
}
