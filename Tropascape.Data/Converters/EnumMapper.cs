using System.Text;

namespace Tropascape.Data.Converters;

/// <summary>
/// Converts between C# enum names (PascalCase, Tropascape.Domain.Models) and the snake_case text stored in SQL Server.
/// Example: PurchaseOrderStatus.SupplierConfirmed maps to and from "supplier_confirmed".
/// Reads never throw on unexpected or legacy values: they return the caller's fallback instead.
/// </summary>
public static class EnumMapper
{
    /// <summary>Returns the snake_case database text for an enum value.</summary>
    public static string ToDb<TEnum>(TEnum value) where TEnum : struct, Enum
    {
        return ToSnakeCase(value.ToString());
    }

    /// <summary>
    /// Matches database text to an enum value, ignoring case and underscores.
    /// Returns false for null, blank, or unknown text.
    /// </summary>
    public static bool TryFromDb<TEnum>(string? dbValue, out TEnum value) where TEnum : struct, Enum
    {
        value = default;

        if (string.IsNullOrWhiteSpace(dbValue))
        {
            return false;
        }

        string key = Normalize(dbValue);

        foreach (TEnum candidate in Enum.GetValues<TEnum>())
        {
            if (Normalize(candidate.ToString()) == key)
            {
                value = candidate;
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns the matching enum value, or the fallback when the text is unknown.</summary>
    public static TEnum FromDb<TEnum>(string? dbValue, TEnum fallback) where TEnum : struct, Enum
    {
        return TryFromDb(dbValue, out TEnum value) ? value : fallback;
    }

    private static string ToSnakeCase(string pascal)
    {
        var builder = new StringBuilder(pascal.Length + 4);

        for (int i = 0; i < pascal.Length; i++)
        {
            char current = pascal[i];

            if (char.IsUpper(current))
            {
                if (i > 0)
                {
                    builder.Append('_');
                }

                builder.Append(char.ToLowerInvariant(current));
            }
            else
            {
                builder.Append(current);
            }
        }

        return builder.ToString();
    }

    private static string Normalize(string text)
    {
        return text.Replace("_", string.Empty, StringComparison.Ordinal).Trim().ToLowerInvariant();
    }
}
