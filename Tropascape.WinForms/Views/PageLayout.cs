using System.Data;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Shared page layout for the data screens: title, KPI row, then one white card with tabs and grids.
/// Docking uses reverse add order, so body is added first (fills), then the KPI row, then the title (docks first).
/// </summary>
internal static class PageLayout
{
    public static Label Title(string text)
    {
        return new Label
        {
            Dock = DockStyle.Top,
            Height = 56,
            Text = text,
            Font = Theme.Body(26f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.Cream,
        };
    }

    public static TableLayoutPanel KpiRow(params KpiCard[] cards)
    {
        TableLayoutPanel row = new()
        {
            Dock = DockStyle.Top,
            Height = 76,
            ColumnCount = cards.Length,
            RowCount = 1,
            Margin = new Padding(0, 14, 0, 16),
            Padding = Padding.Empty,
            BackColor = Theme.Cream,
        };

        foreach (KpiCard _ in cards)
        {
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / cards.Length));
        }

        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        for (int i = 0; i < cards.Length; i++)
        {
            cards[i].Dock = DockStyle.Fill;
            cards[i].Margin = i < cards.Length - 1 ? new Padding(0, 0, 16, 0) : Padding.Empty;
            row.Controls.Add(cards[i], i, 0);
        }

        return row;
    }

    /// <summary>KPI cards in one row with 12 px gaps: the Requisition and Dashboard spacing. Fills its parent.</summary>
    public static TableLayoutPanel KpiStrip(params KpiCard[] cards)
    {
        TableLayoutPanel row = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = cards.Length,
            RowCount = 1,
            BackColor = Theme.Cream,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };

        foreach (KpiCard _ in cards)
        {
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / cards.Length));
        }

        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        for (int i = 0; i < cards.Length; i++)
        {
            cards[i].Dock = DockStyle.Fill;
            cards[i].Margin = new Padding(0, 0, 12, 0);
            row.Controls.Add(cards[i], i, 0);
        }

        return row;
    }

    /// <summary>A KPI count in the Requisition style: bold, 20 pt.</summary>
    public static Label StatValue() => new()
    {
        AutoSize = true,
        Text = "0",
        Font = Theme.Body(20f, FontStyle.Bold),
        ForeColor = Theme.Ink,
    };

    /// <summary>One KPI card in the Requisition style: a muted title above the count, in a white rounded card.</summary>
    public static Card StatCard(string title, Label value)
    {
        FlowLayoutPanel stack = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.White,
        };
        stack.Controls.Add(new Label { Text = title, AutoSize = true, Font = Theme.Body(9.5f), ForeColor = Theme.Muted });
        stack.Controls.Add(value);

        Card card = new()
        {
            Dock = DockStyle.Fill,
            Radius = 12,
            Padding = new Padding(16, 12, 16, 12),
            Margin = new Padding(0, 0, 12, 0),
        };
        card.Controls.Add(stack);
        return card;
    }

    public static Card CreateBody()
    {
        return new Card
        {
            Dock = DockStyle.Fill,
            Padding = Padding.Empty,
            Margin = Padding.Empty,
            Radius = 14,
        };
    }
}

/// <summary>
/// Display-only text helpers. Business rules stay in the services and the database.
/// </summary>
internal static class ViewText
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly TimeSpan PhilippineOffset = TimeSpan.FromHours(8);

    /// <summary>"sales_service" or "SupplierConfirmed" becomes "Sales Service" or "Supplier Confirmed".</summary>
    public static string Title(string text)
    {
        var spaced = new StringBuilder(text.Length + 4);

        for (int i = 0; i < text.Length; i++)
        {
            char current = text[i] == '_' ? ' ' : text[i];

            if (i > 0 && char.IsUpper(current) && char.IsLower(text[i - 1]))
            {
                spaced.Append(' ');
            }

            spaced.Append(current);
        }

        return Inv.TextInfo.ToTitleCase(spaced.ToString().ToLowerInvariant());
    }

    public static string Number(decimal value) => value.ToString("0.##", Inv);

    /// <summary>Money as the web shows it (formatPHP): peso sign, two decimals, thousands separators. Null means no value.</summary>
    public static string Money(decimal? value)
    {
        if (value is not { } amount)
        {
            return "—";
        }

        string digits = Math.Abs(amount).ToString("#,##0.00", Inv);
        return amount < 0 ? "-₱" + digits : "₱" + digits;
    }

    /// <summary>Minimum threshold text. Zero means no threshold has been set.</summary>
    public static string Minimum(decimal value) => value > 0 ? Number(value) : "Not set";

    public static string StockLevelText(StockLevel level) => level switch
    {
        StockLevel.Available => "Available",
        StockLevel.LowStock => "Low Stock",
        _ => "Out of Stock",
    };

    public static string DateTimeText(DateTimeOffset value)
    {
        return value.ToOffset(PhilippineOffset).ToString("MMM d, yyyy h:mm tt", Inv);
    }

    public static string DateText(DateOnly value) => value.ToString("MMM d, yyyy", Inv);

    public static DataTable NewTable(params string[] columns)
    {
        DataTable table = new();
        foreach (string column in columns)
        {
            table.Columns.Add(column);
        }

        return table;
    }
}
