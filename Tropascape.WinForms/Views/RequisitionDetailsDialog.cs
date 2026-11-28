using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Quick preview of one request line (web RequisitionQueue.js openDetails): code, item, status, the requested, issued and
/// remaining quantities, requester, submitted time, type, and notes. Open Full Details closes this popup and sets
/// OpenFullDetails, so the caller can show the full page.
/// </summary>
public sealed class RequisitionDetailsDialog : Form
{
    private readonly RequisitionService _service;
    private readonly RequisitionLineRow _row;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Label _notes = new();
    private readonly Label _message = new();

    /// <summary>True when the user chose Open Full Details.</summary>
    public bool OpenFullDetails { get; private set; }

    public RequisitionDetailsDialog(RequisitionService service, RequisitionLineRow row)
    {
        _service = service;
        _row = row;

        Text = "Request Details";
        ClientSize = new Size(640, 480);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.White;
        Font = Theme.Body();

        TableLayoutPanel layout = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        layout.Controls.Add(BuildHeader(), 0, 0);
        layout.Controls.Add(BuildBody(), 0, 1);
        layout.Controls.Add(BuildFooter(), 0, 2);
        Controls.Add(layout);

        Shown += async (_, _) => await LoadNotesAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cancellation.Cancel();
            _cancellation.Dispose();
        }

        base.Dispose(disposing);
    }

    private Panel BuildHeader()
    {
        Panel header = new() { Dock = DockStyle.Fill, BackColor = Theme.Cream, Padding = new Padding(24, 0, 12, 0) };

        Label title = new()
        {
            Dock = DockStyle.Fill,
            Text = "Request Details",
            Font = Theme.Body(15f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        Button close = new()
        {
            Text = "X",
            Dock = DockStyle.Right,
            Width = 44,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Theme.Muted,
            BackColor = Theme.Cream,
            Cursor = Cursors.Hand,
        };
        close.FlatAppearance.BorderSize = 0;
        close.Click += (_, _) => DialogResult = DialogResult.Cancel;

        // Last added docks first, so the close button sits at the right edge and the title fills the rest.
        header.Controls.Add(title);
        header.Controls.Add(close);
        return header;
    }

    private Panel BuildBody()
    {
        Panel body = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(24, 20, 24, 12) };

        TableLayoutPanel grid = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4,
            BackColor = Theme.White,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        // Row 0: code, item, and item code on the left; status on the right
        FlowLayoutPanel titles = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Theme.White,
        };
        titles.Controls.Add(new Label
        {
            Text = _row.Code,
            AutoSize = true,
            Font = Theme.Body(9f, FontStyle.Bold),
            ForeColor = Theme.Muted,
        });
        titles.Controls.Add(new Label
        {
            Text = _row.ItemName,
            AutoSize = true,
            MaximumSize = new Size(400, 0),
            Font = Theme.Body(16f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            Margin = new Padding(0, 4, 0, 0),
        });
        titles.Controls.Add(new Label
        {
            Text = _row.ItemCode,
            AutoSize = true,
            Font = Theme.Body(9.5f),
            ForeColor = Theme.Muted,
        });
        grid.Controls.Add(titles, 0, 0);

        Label status = NewPill();
        StylePill(status, _row.StateLabel, Tone(_row.StateLabel));
        grid.Controls.Add(status, 1, 0);

        // Row 1: three quantity cards side by side
        TableLayoutPanel cards = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            AutoSize = true,
            BackColor = Theme.White,
            Margin = new Padding(0, 16, 0, 0),
        };
        for (int i = 0; i < 3; i++)
        {
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / 3));
        }

        cards.Controls.Add(Metric("Requested", _row.Requested), 0, 0);
        cards.Controls.Add(Metric("Issued", _row.Fulfilled), 1, 0);
        cards.Controls.Add(Metric("Remaining", _row.Requested - _row.Fulfilled), 2, 0);
        grid.SetColumnSpan(cards, 2);
        grid.Controls.Add(cards, 0, 1);

        // Row 2: requester, submitted, type, and notes in a 2x2 grid
        TableLayoutPanel facts = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            AutoSize = true,
            BackColor = Theme.White,
            Margin = new Padding(0, 20, 0, 0),
        };
        facts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        facts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        facts.Controls.Add(Fact("Requester", ValueLabel(_row.Requester)), 0, 0);
        facts.Controls.Add(Fact("Submitted", ValueLabel(Stamp(_row.SubmittedAt))), 1, 0);
        facts.Controls.Add(Fact("Type", ValueLabel(_row.IsBulk ? "Bulk" : "Non-Bulk")), 0, 1);
        facts.Controls.Add(Fact("Notes", _notes), 1, 1);
        grid.SetColumnSpan(facts, 2);
        grid.Controls.Add(facts, 0, 2);

        _notes.Text = "Loading...";
        _notes.AutoSize = true;
        _notes.MaximumSize = new Size(260, 0);
        _notes.Font = Theme.Body(10.5f);
        _notes.ForeColor = Theme.Ink;

        _message.AutoSize = true;
        _message.Font = Theme.Body(9.5f);
        _message.ForeColor = Theme.Danger;
        grid.SetColumnSpan(_message, 2);
        grid.Controls.Add(_message, 0, 3);

        body.Controls.Add(grid);
        return body;
    }

    private Panel BuildFooter()
    {
        Panel footer = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(24, 14, 24, 14) };

        // Added in this order so Open Full Details sits at the right edge and Close to its left.
        Button close = new() { Text = "Close", Dock = DockStyle.Right, Width = 110, Margin = new Padding(0, 0, 10, 0) };
        Theme.StyleSecondary(close);
        Theme.Round(close, Theme.RadiusControl);
        close.Click += (_, _) => DialogResult = DialogResult.Cancel;

        Button open = new() { Text = "Open Full Details", Dock = DockStyle.Right, Width = 180 };
        Theme.StylePrimary(open);
        Theme.Round(open, Theme.RadiusControl);
        open.Click += (_, _) =>
        {
            OpenFullDetails = true;
            DialogResult = DialogResult.OK;
        };

        footer.Controls.Add(close);
        footer.Controls.Add(open);
        CancelButton = close;
        return footer;
    }

    private async Task LoadNotesAsync()
    {
        try
        {
            RequisitionDetail? detail = await _service.GetDetailAsync(_row.RequisitionId, _cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            _notes.Text = detail?.Notes is { Length: > 0 } notes ? notes : "—";
        }
        catch (OperationCanceledException)
        {
            // The dialog was closed while loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            _message.Text = ex.Message;
        }
        catch (Exception) when (!IsDisposed)
        {
            _message.Text = "Could not load the notes. Try again.";
        }
    }

    // ---------- small builders ----------

    private static Panel Metric(string caption, decimal value)
    {
        Panel card = new()
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Sand,
            Margin = new Padding(0, 0, 12, 0),
            Padding = new Padding(16, 12, 16, 12),
        };

        FlowLayoutPanel stack = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.Sand,
        };
        stack.Controls.Add(new Label { Text = caption, AutoSize = true, Font = Theme.Body(9.5f), ForeColor = Theme.Muted });
        stack.Controls.Add(new Label
        {
            Text = value.ToString("#,##0.####", CultureInfo.InvariantCulture),
            AutoSize = true,
            Font = Theme.Body(18f, FontStyle.Bold),
            ForeColor = Theme.Ink,
        });
        card.Controls.Add(stack);
        return card;
    }

    private static Control Fact(string caption, Control value)
    {
        FlowLayoutPanel stack = new()
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            Margin = new Padding(0, 0, 16, 14),
            BackColor = Theme.White,
        };
        stack.Controls.Add(new Label { Text = caption, AutoSize = true, Font = Theme.Body(9.5f), ForeColor = Theme.Muted });
        stack.Controls.Add(value);
        return stack;
    }

    private static Label ValueLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(260, 0),
        Font = Theme.Body(10.5f, FontStyle.Bold),
        ForeColor = Theme.Ink,
    };

    private static Label NewPill() => new()
    {
        AutoSize = true,
        Font = Theme.Body(9f, FontStyle.Bold),
        Padding = new Padding(10, 4, 10, 4),
        Margin = new Padding(0, 4, 0, 0),
        Anchor = AnchorStyles.Top | AnchorStyles.Right,
    };

    private static void StylePill(Label label, string text, string tone)
    {
        (Color fore, Color back) = Theme.PillColors(tone);
        label.Text = text;
        label.ForeColor = fore;
        label.BackColor = back;
    }

    /// <summary>Maps a line state to a pill tone (web badge colors).</summary>
    private static string Tone(string text) => text.ToLowerInvariant() switch
    {
        "pending" or "waiting for approval" or "partially fulfilled" => "sun",
        "approved" or "ready for collection" or "fulfilled" or "done" => "sage",
        "rejected" or "cancelled" or "canceled" => "danger",
        _ => "muted",
    };

    private static string Stamp(DateTimeOffset? at)
    {
        return at is { } t
            ? t.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture)
            : "Not recorded";
    }
}
