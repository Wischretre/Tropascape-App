using System.Globalization;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Tropascape.Services;

/// <summary>Totals for the Reports cards on the Inventory screen.</summary>
public sealed record ReportSummary(int Items, int LowStock, int OutOfStock);

/// <summary>
/// Writes the Inventory report as PDF or Excel, using the web app's Weekly Summary layout (components/reports.js):
/// title block, Date Printed (Philippine time), Prepared by, one section per table, page numbers in the PDF.
/// Excel uses the same sections, one sheet each. Reads only; these writers never touch the database.
/// </summary>
public static class InventoryReportWriter
{
    public const string Title = "Inventory Reports";

    public sealed record Section(
        string Name,
        IReadOnlyList<string> Header,
        IReadOnlyList<float> Widths,
        IReadOnlyList<int> RightAligned,
        IReadOnlyList<IReadOnlyList<object?>> Rows,
        string Empty);

    public sealed record Data(string Printed, string PreparedBy, string Subtitle, IReadOnlyList<Section> Sections, string? Title = null);

    private const string Ink = "#4A2C20";
    private const string Clay = "#B94A2F";
    private const string Sun = "#D9A441";
    private const string Sand = "#F5E9D4";
    private const string Muted = "#7A6F68";
    private const string Line = "#E5E0D8";

    public static void WritePdf(Data data, string path)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        string title = data.Title ?? Title;

        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontSize(9).FontColor(Ink));

                page.Header().Background(Clay).Padding(12).Column(col =>
                {
                    col.Item().Text("TROPASCAPE CAFÉ").FontSize(9).Bold().FontColor(Sun);
                    col.Item().Text(title).FontSize(20).Bold().FontColor(Colors.White);
                });

                page.Content().PaddingTop(12).Column(col =>
                {
                    col.Spacing(4);
                    col.Item().Text(t =>
                    {
                        t.Span("Date Printed: ").Bold();
                        t.Span($"{data.Printed} (Philippine Time)");
                    });
                    col.Item().Text(t =>
                    {
                        t.Span("Prepared by: ").Bold();
                        t.Span(data.PreparedBy);
                    });
                    col.Item().Text(data.Subtitle).FontSize(8.5f).FontColor(Muted);

                    foreach (Section section in data.Sections)
                    {
                        string heading = section.Rows.Count > 0 ? $"{section.Name} ({section.Rows.Count})" : section.Name;
                        col.Item().PaddingTop(12).Text(heading).FontSize(11).Bold();

                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                foreach (float width in section.Widths)
                                {
                                    columns.RelativeColumn(width);
                                }
                            });

                            table.Header(header =>
                            {
                                for (int i = 0; i < section.Header.Count; i++)
                                {
                                    IContainer cell = header.Cell().Background(Sand).Padding(4);
                                    cell.Text(section.Header[i].ToUpperInvariant()).FontSize(7.5f).FontColor(Muted);
                                }
                            });

                            if (section.Rows.Count == 0)
                            {
                                table.Cell().ColumnSpan((uint)section.Header.Count).Padding(6).Text(section.Empty).FontColor(Muted);
                                return;
                            }

                            foreach (IReadOnlyList<object?> row in section.Rows)
                            {
                                for (int i = 0; i < row.Count; i++)
                                {
                                    IContainer cell = table.Cell().BorderBottom(0.2f).BorderColor(Line).Padding(4);
                                    if (section.RightAligned.Contains(i))
                                    {
                                        cell = cell.AlignRight();
                                    }

                                    cell.Text(CellText(row[i])).FontSize(8.5f);
                                }
                            }
                        });
                    }
                });

                page.Footer().BorderTop(0.2f).BorderColor(Line).PaddingTop(4).Row(row =>
                {
                    row.RelativeItem().Text($"Tropascape Café · {title}").FontSize(8).FontColor(Muted);
                    row.RelativeItem().AlignRight().Text(text =>
                    {
                        text.Span("Page ").FontSize(8f).FontColor(Muted);
                        text.CurrentPageNumber().FontSize(8f).FontColor(Muted);
                        text.Span(" of ").FontSize(8f).FontColor(Muted);
                        text.TotalPages().FontSize(8f).FontColor(Muted);
                    });
                });
            });
        }).GeneratePdf(path);
    }

    public static void WriteExcel(Data data, string path)
    {
        using XLWorkbook book = new();

        foreach (Section section in data.Sections)
        {
            IXLWorksheet sheet = book.Worksheets.Add(SheetName(section.Name));
            int row = 1;

            sheet.Cell(row++, 1).Value = Title;
            sheet.Cell(row++, 1).Value = $"Date Printed: {data.Printed} (Philippine Time)";
            sheet.Cell(row++, 1).Value = $"Prepared by: {data.PreparedBy}";
            sheet.Cell(row++, 1).Value = data.Subtitle;
            row++;

            string heading = section.Rows.Count > 0 ? $"{section.Name} ({section.Rows.Count})" : section.Name;
            sheet.Cell(row++, 1).Value = heading;

            for (int c = 0; c < section.Header.Count; c++)
            {
                sheet.Cell(row, c + 1).Value = section.Header[c];
            }

            sheet.Range(row, 1, row, section.Header.Count).Style.Font.Bold = true;
            row++;

            if (section.Rows.Count == 0)
            {
                sheet.Cell(row, 1).Value = section.Empty;
            }

            foreach (IReadOnlyList<object?> cells in section.Rows)
            {
                for (int c = 0; c < cells.Count; c++)
                {
                    IXLCell target = sheet.Cell(row, c + 1);
                    if (cells[c] is decimal number)
                    {
                        target.Value = (double)number;
                    }
                    else
                    {
                        target.Value = CellText(cells[c]);
                    }
                }

                row++;
            }

            sheet.Columns().AdjustToContents();
        }

        book.SaveAs(path);
    }

    /// <summary>Text for one cell: decimals with thousands separators, empty values as a dash.</summary>
    private static string CellText(object? value)
    {
        return value switch
        {
            null => "—",
            decimal number => number.ToString("#,##0.####", CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
    }

    /// <summary>Excel sheet names: at most 31 characters, none of : \ / ? * [ ].</summary>
    private static string SheetName(string name)
    {
        string clean = new(name.Where(c => !":\\/?*[]".Contains(c)).ToArray());
        return clean.Length > 31 ? clean[..31] : clean;
    }
}
