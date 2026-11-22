namespace Tropascape.Domain.Models;

/// <summary>One stock movement for an item. Qty is signed: positive is stock in, negative is stock out.</summary>
public sealed record StockHistoryRow(
    DateTimeOffset OccurredAt,
    MovementType MovementType,
    string SourceType,
    decimal Qty,
    string? BatchNumber,
    DateOnly? ExpiryDate,
    string ActorName);
