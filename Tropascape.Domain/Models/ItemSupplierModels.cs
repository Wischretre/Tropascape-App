namespace Tropascape.Domain.Models;

/// <summary>One active supplier that currently offers an inventory item (for the Supplier column).</summary>
public sealed record ItemSupplierRow(Guid ItemId, string SupplierName);
