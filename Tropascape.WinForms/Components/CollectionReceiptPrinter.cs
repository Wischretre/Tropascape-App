using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using Tropascape.Domain.Models;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Collection receipt (web RequisitionDetails.js printReceipt): an issue slip with the request code, the requester,
/// the collection status, one row per issued item, and two signature lines.
/// The desktop app cannot open a print window, so the same page is written to a temporary file and opened in the
/// default browser, which runs the print dialog when the page loads.
/// </summary>
public static class CollectionReceiptPrinter
{
    /// <summary>Builds the receipt page for one request and opens it. Throws if the browser cannot be started.</summary>
    public static void Open(RequisitionDetail detail)
    {
        string fileName = $"Tropascape-receipt-{Sanitize(detail.Code)}-{DateTime.Now:yyyyMMddHHmmss}.html";
        string path = Path.Combine(Path.GetTempPath(), fileName);

        File.WriteAllText(path, Build(detail), Encoding.UTF8);
        _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    /// <summary>The receipt page (web printReceipt markup and styles).</summary>
    public static string Build(RequisitionDetail detail)
    {
        IReadOnlyList<RequisitionReceiptRow> receipts = detail.Receipts;

        bool allConfirmed = receipts.Count > 0 && receipts.All(r => r.ConfirmedAt is not null);
        DateTimeOffset? lastConfirmed = receipts
            .Where(r => r.ConfirmedAt is not null)
            .Select(r => r.ConfirmedAt)
            .OrderBy(t => t)
            .LastOrDefault();

        string confirmedText = allConfirmed && lastConfirmed is { } confirmed
            ? Stamp(confirmed)
            : "Not yet confirmed";

        StringBuilder rows = new();
        foreach (RequisitionReceiptRow r in receipts)
        {
            rows.Append("<tr><td>").Append(Encode(r.ItemName))
                .Append("</td><td>").Append(Encode($"{Number(r.Qty)} {r.UnitName}"))
                .Append("</td><td>").Append(Encode(Stamp(r.IssuedAt)))
                .Append("</td></tr>");
        }

        return $$"""
            <!doctype html>
            <html>
            <head>
            <meta charset="utf-8">
            <title>{{Encode(detail.Code)}} receipt</title>
            <style>
            body{font-family:Arial,sans-serif;padding:32px;color:#222}
            h1{font-size:20px;margin:0}
            p{font-size:13px;margin:6px 0}
            table{border-collapse:collapse;width:100%;margin-top:16px}
            td,th{border:1px solid #999;padding:6px 8px;text-align:left;font-size:13px}
            .sig{display:flex;gap:48px;margin-top:56px}
            .sig div{flex:1;border-top:1px solid #333;padding-top:6px;font-size:12px}
            </style>
            </head>
            <body>
            <h1>TROPASCAPE · Issue slip / acknowledgement receipt</h1>
            <p><b>Request:</b> {{Encode(detail.Code)}} &nbsp; <b>Requester:</b> {{Encode(detail.Requester)}}</p>
            <p><b>Collection confirmed:</b> {{Encode(confirmedText)}}</p>
            <table><tr><th>Item</th><th>Issued</th><th>Issued on</th></tr>{{rows}}</table>
            <div class="sig"><div>Issued by (signature)</div><div>Received by (signature)</div></div>
            <script>window.addEventListener('load', function () { window.print(); });</script>
            </body>
            </html>
            """;
    }

    private static string Encode(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    private static string Number(decimal value) => value.ToString("#,##0.####", CultureInfo.InvariantCulture);

    /// <summary>Philippine time, the same display as the rest of the desktop app.</summary>
    private static string Stamp(DateTimeOffset at) =>
        at.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture);

    private static string Sanitize(string code) =>
        new(code.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
}
