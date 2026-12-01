using System.Data;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>Shared styling and layout helpers for the Delivery dialogs.</summary>
internal static class DeliveryUi
{
    public const decimal MaxQuantity = 1_000_000m;

    public static void StyleDialog(Form form, string title, int width, int height, bool resizable)
    {
        form.Text = title;
        form.ClientSize = new Size(width, height);
        form.FormBorderStyle = resizable ? FormBorderStyle.Sizable : FormBorderStyle.FixedDialog;
        form.MaximizeBox = resizable;
        form.MinimizeBox = false;
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.CenterParent;
        form.BackColor = Theme.Cream;
        form.Font = Theme.Body(9.5f);
    }

    public static Label MakeLabel(string text, bool muted = false) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = muted ? Theme.Muted : Theme.Ink,
        Font = Theme.Body(9.5f),
        Margin = new Padding(0, 4, 12, 4),
    };

    public static Label MakeHeading(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = Theme.Ink,
        Font = Theme.Body(15f, FontStyle.Bold),
        Margin = new Padding(0, 0, 0, 6),
    };

    public static TextBox MakeText(bool multiline = false) => new()
    {
        MaxLength = 500,
        Multiline = multiline,
        Width = 340,
        Height = multiline ? 70 : 26,
        ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None,
        Font = Theme.Body(9.5f),
        Margin = new Padding(0, 0, 0, 6),
    };

    /// <summary>Quantity box: a text box, not NumericUpDown (which always shows 4 decimals). Zero shows as 0; decimals are still typed.</summary>
    public static TextBox MakeQuantity(decimal value, decimal max)
    {
        decimal ceiling = Math.Min(max, MaxQuantity);
        return new TextBox
        {
            PlaceholderText = "0",
            Text = Num(Math.Clamp(value, 0m, ceiling)),
            Width = 160,
            Font = Theme.Body(9.5f),
        };
    }

    /// <summary>Reads a quantity box. Blank or not a number reads as 0.</summary>
    public static decimal ReadQty(TextBox box) =>
        decimal.TryParse(box.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value) ? value : 0m;

    public static Button MakeButton(string text, bool primary, EventHandler onClick)
    {
        Button button = new()
        {
            Text = text,
            Height = 34,
            AutoSize = true,
            Padding = new Padding(14, 0, 14, 0),
            Margin = new Padding(0, 0, 10, 0),
        };

        if (primary)
        {
            Theme.StylePrimary(button);
        }
        else
        {
            Theme.StyleSecondary(button);
        }

        Theme.Round(button, 8);
        button.Click += onClick;
        return button;
    }

    public static TableLayoutPanel NewGrid()
    {
        TableLayoutPanel grid = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            BackColor = Theme.Cream,
            Padding = new Padding(22, 18, 22, 16),
        };

        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        return grid;
    }

    public static void AddRow(TableLayoutPanel grid, string label, Control control)
    {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(MakeLabel(label, muted: true), 0, row);
        grid.Controls.Add(control, 1, row);
    }

    public static void AddFull(TableLayoutPanel grid, Control control)
    {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(control, 0, row);
        grid.SetColumnSpan(control, 2);
    }

    public static FlowLayoutPanel Inline(params Control[] controls)
    {
        FlowLayoutPanel flow = new()
        {
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 0, 0, 6),
        };

        flow.Controls.AddRange(controls);
        return flow;
    }

    /// <summary>Buttons laid out right to left. Pass the rightmost button first (usually the primary action).</summary>
    public static FlowLayoutPanel ButtonBar(params Button[] rightToLeft)
    {
        FlowLayoutPanel flow = new()
        {
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 8, 0, 0),
        };

        flow.Controls.AddRange(rightToLeft);
        return flow;
    }

    public static string Num(decimal value) => value.ToString("#,##0.####", CultureInfo.InvariantCulture);

    public static string Qty(decimal value, string unit) => $"{Num(value)} {unit}";

    public static string Stamp(DateTimeOffset at) =>
        at.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture);

    public static string Humanize(string text) => string.Join(
        " ",
        text.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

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

/// <summary>Records one received line. Rejected is calculated (received minus accepted), so the service's equality check always holds.</summary>
public sealed class RecordLineDialog : Form
{
    private readonly PoLineStatus _line;
    private readonly TextBox _received;
    private readonly TextBox _accepted;
    private readonly Label _rejected;
    private readonly CheckBox _hasExpiry;
    private readonly DateTimePicker _expiry;
    private readonly Label _error;

    public RecordLineDialog(PoLineStatus line)
    {
        _line = line;
        DeliveryUi.StyleDialog(this, "Record Line", 500, 420, resizable: false);

        _received = DeliveryUi.MakeQuantity(line.Outstanding, DeliveryUi.MaxQuantity);
        _accepted = DeliveryUi.MakeQuantity(line.Outstanding, DeliveryUi.MaxQuantity);
        _rejected = DeliveryUi.MakeLabel(string.Empty);
        _hasExpiry = new CheckBox { Text = "Has an expiry date", AutoSize = true, Font = Theme.Body(9.5f) };
        _expiry = new DateTimePicker
        {
            Format = DateTimePickerFormat.Short,
            Width = 160,
            Enabled = false,
            Value = DateTime.Today.AddYears(1),
        };
        _error = DeliveryUi.MakeLabel(string.Empty);
        _error.ForeColor = Theme.Danger;

        _hasExpiry.CheckedChanged += (_, _) => _expiry.Enabled = _hasExpiry.Checked;
        _received.TextChanged += (_, _) => UpdateRejected();
        _accepted.TextChanged += (_, _) => UpdateRejected();

        Button save = DeliveryUi.MakeButton("Save Line", primary: true, (_, _) => Save());
        Button cancel = DeliveryUi.MakeButton("Cancel", primary: false, (_, _) => DialogResult = DialogResult.Cancel);

        TableLayoutPanel grid = DeliveryUi.NewGrid();
        DeliveryUi.AddRow(grid, "Item", DeliveryUi.MakeLabel($"{line.ItemName} ({line.ItemCode})"));
        DeliveryUi.AddRow(grid, "Ordered", DeliveryUi.MakeLabel(DeliveryUi.Qty(line.Ordered, line.UnitName)));
        DeliveryUi.AddRow(grid, "Still outstanding", DeliveryUi.MakeLabel(DeliveryUi.Qty(line.Outstanding, line.UnitName)));
        DeliveryUi.AddRow(grid, "Received now", _received);
        DeliveryUi.AddRow(grid, "Accepted", _accepted);
        DeliveryUi.AddRow(grid, "Rejected (calculated)", _rejected);
        DeliveryUi.AddRow(grid, "Expiry", DeliveryUi.Inline(_hasExpiry, _expiry));
        DeliveryUi.AddFull(grid, _error);
        DeliveryUi.AddFull(grid, DeliveryUi.ButtonBar(save, cancel));

        Controls.Add(grid);
        AcceptButton = save;
        CancelButton = cancel;
        UpdateRejected();
    }

    public decimal Received => DeliveryUi.ReadQty(_received);

    public decimal Accepted => DeliveryUi.ReadQty(_accepted);

    public decimal Rejected => DeliveryUi.ReadQty(_received) - DeliveryUi.ReadQty(_accepted);

    public DateOnly? Expiry => _hasExpiry.Checked ? DateOnly.FromDateTime(_expiry.Value) : (DateOnly?)null;

    private void UpdateRejected()
    {
        _rejected.Text = DeliveryUi.Qty(DeliveryUi.ReadQty(_received) - DeliveryUi.ReadQty(_accepted), _line.UnitName);
    }

    private void Save()
    {
        if (DeliveryUi.ReadQty(_received) <= 0)
        {
            _error.Text = "Received quantity must be greater than zero.";
            return;
        }

        if (DeliveryUi.ReadQty(_accepted) < 0)
        {
            _error.Text = "Accepted quantity cannot be negative.";
            return;
        }

        if (DeliveryUi.ReadQty(_accepted) > DeliveryUi.ReadQty(_received))
        {
            _error.Text = "Accepted cannot be more than received.";
            return;
        }

        DialogResult = DialogResult.OK;
    }
}

/// <summary>Records a problem against one saved delivery line. The problem starts open.</summary>
public sealed class RecordDiscrepancyDialog : Form
{
    private static readonly string[] TypeValues = { "shortage", "damage", "substitution", "other" };

    private readonly decimal _received;
    private readonly ComboBox _type;
    private readonly TextBox _qty;
    private readonly TextBox _description;
    private readonly Label _error;

    public RecordDiscrepancyDialog(DeliveryLineRow line)
    {
        _received = line.Received;
        DeliveryUi.StyleDialog(this, "Record Discrepancy", 500, 400, resizable: false);

        _type = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 220,
            Font = Theme.Body(9.5f),
        };
        _type.Items.AddRange(new object[] { "Shortage", "Damage", "Substitution", "Other" });
        _type.SelectedIndex = 0;

        _qty = DeliveryUi.MakeQuantity(Math.Min(line.Received, 1m), line.Received);
        _description = DeliveryUi.MakeText(multiline: true);
        _error = DeliveryUi.MakeLabel(string.Empty);
        _error.ForeColor = Theme.Danger;

        Button save = DeliveryUi.MakeButton("Save Discrepancy", primary: true, (_, _) => Save());
        Button cancel = DeliveryUi.MakeButton("Cancel", primary: false, (_, _) => DialogResult = DialogResult.Cancel);

        TableLayoutPanel grid = DeliveryUi.NewGrid();
        DeliveryUi.AddRow(grid, "Item", DeliveryUi.MakeLabel($"{line.ItemName} ({line.ItemCode})"));
        DeliveryUi.AddRow(grid, "Received on this line", DeliveryUi.MakeLabel(DeliveryUi.Qty(line.Received, line.UnitName)));
        DeliveryUi.AddRow(grid, "Problem type", _type);
        DeliveryUi.AddRow(grid, "Quantity affected", _qty);
        DeliveryUi.AddRow(grid, "Description (optional)", _description);
        DeliveryUi.AddFull(grid, _error);
        DeliveryUi.AddFull(grid, DeliveryUi.ButtonBar(save, cancel));

        Controls.Add(grid);
        AcceptButton = save;
        CancelButton = cancel;
    }

    public string Type => TypeValues[_type.SelectedIndex];

    public decimal Qty => DeliveryUi.ReadQty(_qty);

    public string? Description => string.IsNullOrWhiteSpace(_description.Text) ? null : _description.Text.Trim();

    private void Save()
    {
        if (DeliveryUi.ReadQty(_qty) <= 0)
        {
            _error.Text = "Quantity must be greater than zero.";
            return;
        }

        if (DeliveryUi.ReadQty(_qty) > _received)
        {
            _error.Text = "The quantity cannot be more than the quantity received on this line.";
            return;
        }

        DialogResult = DialogResult.OK;
    }
}

/// <summary>Resolves one open discrepancy. The recorder cannot resolve it; the service enforces that and shows the reason here.</summary>
public sealed class ResolveDiscrepancyDialog : Form
{
    private static readonly string[] ResolutionValues = { "credited_by_supplier", "redelivery_needed", "accepted_as_is", "written_off" };

    private static readonly string[] ResolutionLabels = { "Credited by supplier", "Redelivery needed", "Accepted as is", "Written off" };

    private static readonly string[] ResolutionHints =
    {
        "The supplier credits the value. No stock changes.",
        "Creates a draft order for the discrepancy quantity at the current supplier price.",
        "Keeps the goods as received. No stock changes.",
        "Creates a pending adjustment when the line has accepted goods in a batch. Stock changes only after an approver accepts it.",
    };

    private readonly DeliveryService _service;
    private readonly Guid _discrepancyId;
    private readonly ComboBox _resolution;
    private readonly TextBox _note;
    private readonly Label _hint;
    private readonly Label _error;
    private readonly Button _save;

    public ResolveDiscrepancyDialog(DeliveryService service, Guid discrepancyId)
    {
        _service = service;
        _discrepancyId = discrepancyId;
        DeliveryUi.StyleDialog(this, "Resolve Discrepancy", 540, 420, resizable: false);

        _resolution = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 260,
            Font = Theme.Body(9.5f),
        };
        _resolution.Items.AddRange(ResolutionLabels);
        _resolution.SelectedIndex = 0;

        _hint = DeliveryUi.MakeLabel(ResolutionHints[0], muted: true);
        _hint.MaximumSize = new Size(440, 0);

        _resolution.SelectedIndexChanged += (_, _) => _hint.Text = ResolutionHints[_resolution.SelectedIndex];

        _note = DeliveryUi.MakeText(multiline: true);
        _error = DeliveryUi.MakeLabel(string.Empty);
        _error.ForeColor = Theme.Danger;

        _save = DeliveryUi.MakeButton("Resolve", primary: true, (_, _) => Save());
        Button cancel = DeliveryUi.MakeButton("Cancel", primary: false, (_, _) => DialogResult = DialogResult.Cancel);

        TableLayoutPanel grid = DeliveryUi.NewGrid();
        DeliveryUi.AddRow(grid, "Resolution", _resolution);
        DeliveryUi.AddFull(grid, _hint);
        DeliveryUi.AddRow(grid, "Resolution note", _note);
        DeliveryUi.AddFull(grid, _error);
        DeliveryUi.AddFull(grid, DeliveryUi.ButtonBar(_save, cancel));

        Controls.Add(grid);
        AcceptButton = _save;
        CancelButton = cancel;
    }

    /// <summary>Message for the Delivery screen after a successful resolve.</summary>
    public string ResultMessage { get; private set; } = "Discrepancy resolved.";

    private async void Save()
    {
        string note = _note.Text.Trim();
        if (note.Length == 0)
        {
            _error.Text = "Enter a resolution note.";
            return;
        }

        _error.Text = string.Empty;
        _save.Enabled = false;

        try
        {
            string? redelivery = await _service.ResolveDiscrepancyAsync(
                _discrepancyId,
                ResolutionValues[_resolution.SelectedIndex],
                note);

            if (IsDisposed)
            {
                return;
            }

            ResultMessage = redelivery is null
                ? "Discrepancy resolved."
                : $"Discrepancy resolved. Draft redelivery order {redelivery} was created.";

            DialogResult = DialogResult.OK;
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            ShowFailure(ex.Message);
        }
        catch (Exception) when (!IsDisposed)
        {
            ShowFailure("Something went wrong. Try again.");
        }
    }

    private void ShowFailure(string text)
    {
        _error.Text = text;
        _save.Enabled = true;
    }
}

/// <summary>Asks for a correction on a finalized delivery. Each line may not exceed what is still correctable on it.</summary>
public sealed class CorrectionDialog : Form
{
    private readonly TextBox _reason;
    private readonly Label _error;
    private readonly List<(Guid LineId, decimal Correctable, TextBox Qty)> _rows = new();

    public CorrectionDialog(IReadOnlyList<DeliveryLineRow> lines)
    {
        DeliveryUi.StyleDialog(this, "Request Correction", 640, 520, resizable: true);

        _reason = DeliveryUi.MakeText(multiline: true);
        _reason.Width = 520;
        _error = DeliveryUi.MakeLabel(string.Empty);
        _error.ForeColor = Theme.Danger;

        TableLayoutPanel itemGrid = new()
        {
            AutoSize = true,
            ColumnCount = 3,
            BackColor = Theme.White,
            Padding = new Padding(8),
        };
        itemGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        itemGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        itemGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        itemGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        itemGrid.Controls.Add(DeliveryUi.MakeLabel("ITEM", muted: true), 0, 0);
        itemGrid.Controls.Add(DeliveryUi.MakeLabel("CORRECTABLE", muted: true), 1, 0);
        itemGrid.Controls.Add(DeliveryUi.MakeLabel("CORRECT BY", muted: true), 2, 0);

        int row = 1;
        foreach (DeliveryLineRow line in lines)
        {
            TextBox qty = DeliveryUi.MakeQuantity(0m, line.Correctable);

            itemGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            itemGrid.Controls.Add(DeliveryUi.MakeLabel($"{line.ItemName} ({line.ItemCode})"), 0, row);
            itemGrid.Controls.Add(DeliveryUi.MakeLabel(DeliveryUi.Qty(line.Correctable, line.UnitName)), 1, row);
            itemGrid.Controls.Add(qty, 2, row);
            _rows.Add((line.Id, line.Correctable, qty));
            row++;
        }

        Panel scroll = new()
        {
            AutoScroll = true,
            Height = 220,
            Width = 540,
            BackColor = Theme.White,
        };
        scroll.Controls.Add(itemGrid);

        Button send = DeliveryUi.MakeButton("Send Request", primary: true, (_, _) => Save());
        Button cancel = DeliveryUi.MakeButton("Cancel", primary: false, (_, _) => DialogResult = DialogResult.Cancel);

        TableLayoutPanel grid = DeliveryUi.NewGrid();
        DeliveryUi.AddRow(grid, "Reason", _reason);
        DeliveryUi.AddFull(grid, scroll);
        DeliveryUi.AddFull(grid, _error);
        DeliveryUi.AddFull(grid, DeliveryUi.ButtonBar(send, cancel));

        Controls.Add(grid);
        AcceptButton = send;
        CancelButton = cancel;
    }

    /// <summary>Lines and quantities chosen for the correction. Only lines with a quantity above zero.</summary>
    public IReadOnlyList<(Guid DeliveryLineId, decimal Qty)> Lines { get; private set; } =
        Array.Empty<(Guid DeliveryLineId, decimal Qty)>();

    public string Reason => _reason.Text.Trim();

    private void Save()
    {
        if (Reason.Length == 0)
        {
            _error.Text = "A reason is required.";
            return;
        }

        var chosen = new List<(Guid DeliveryLineId, decimal Qty)>();

        foreach ((Guid lineId, decimal correctable, TextBox qty) in _rows)
        {
            if (DeliveryUi.ReadQty(qty) > correctable)
            {
                _error.Text = "A correction is more than the quantity still open on an item.";
                return;
            }

            if (DeliveryUi.ReadQty(qty) > 0)
            {
                chosen.Add((lineId, DeliveryUi.ReadQty(qty)));
            }
        }

        if (chosen.Count == 0)
        {
            _error.Text = "Enter a quantity for at least one item.";
            return;
        }

        Lines = chosen;
        DialogResult = DialogResult.OK;
    }
}

/// <summary>
/// Full view of one delivery: order lines, saved lines, receipt photos, and corrections.
/// Actions appear per tab and per permission. Services check the permission again on each call.
/// </summary>
public sealed class DeliveryDetailDialog : Form
{
    private const int OrderLinesTab = 0;
    private const int SavedLinesTab = 1;
    private const int PhotosTab = 2;
    private const int CorrectionsTab = 3;
    private const string LoadError = "Could not load this delivery. Try again.";
    private const string ActionError = "Something went wrong. Try again.";

    private static readonly string[] TabNames = { "Order Lines", "Saved Lines", "Receipt Photos", "Corrections" };

    private readonly DeliveryService _service;
    private readonly Guid _deliveryId;
    private readonly IReadOnlyDictionary<string, bool> _permissions;
    private readonly Guid _me;
    private readonly CancellationTokenSource _cancellation = new();

    private readonly Label _title = DeliveryUi.MakeHeading(string.Empty);
    private readonly Label _subtitle = DeliveryUi.MakeLabel(string.Empty, muted: true);
    private readonly TabStripBar _tabs = new();
    private readonly GridHost[] _hosts = { new GridHost(), new GridHost(), new GridHost(), new GridHost() };
    private readonly FlowLayoutPanel _toolbar = new()
    {
        AutoSize = true,
        WrapContents = false,
        FlowDirection = FlowDirection.LeftToRight,
        BackColor = Theme.Cream,
        Margin = new Padding(0, 0, 0, 8),
    };
    private readonly Panel _pageHost = new() { Dock = DockStyle.Fill, BackColor = Theme.White };
    private readonly Label _notice = DeliveryUi.MakeLabel(string.Empty, muted: true);

    private readonly Button _recordLine;
    private readonly Button _recordDiscrepancy;
    private readonly Button _addPhoto;
    private readonly Button _openPhoto;
    private readonly Button _removePhoto;
    private readonly Button _requestCorrection;
    private readonly Button _finalize;

    private DeliveryDetail? _detail;

    public DeliveryDetailDialog(DeliveryService service, Guid deliveryId, IReadOnlyDictionary<string, bool> permissions)
    {
        _service = service;
        _deliveryId = deliveryId;
        _permissions = permissions;
        _me = service.CurrentUserId();

        DeliveryUi.StyleDialog(this, "Delivery", 1080, 720, resizable: true);
        MinimumSize = new Size(900, 600);

        _recordLine = DeliveryUi.MakeButton("Record Line", primary: true, (_, _) => RecordLineClicked());
        _recordDiscrepancy = DeliveryUi.MakeButton("Record Discrepancy", primary: true, (_, _) => RecordDiscrepancyClicked());
        _addPhoto = DeliveryUi.MakeButton("Add Photo", primary: true, (_, _) => AddPhotoClicked());
        _openPhoto = DeliveryUi.MakeButton("View Photo", primary: false, (_, _) => OpenPhotoClicked());
        _removePhoto = DeliveryUi.MakeButton("Remove Photo", primary: false, (_, _) => RemovePhotoClicked());
        _requestCorrection = DeliveryUi.MakeButton("Request Correction", primary: true, (_, _) => RequestCorrectionClicked());
        _finalize = DeliveryUi.MakeButton("Finalize Delivery", primary: true, (_, _) => FinalizeClicked());
        Button close = DeliveryUi.MakeButton("Close", primary: false, (_, _) => Close());

        _toolbar.Controls.AddRange(new Control[]
        {
            _recordLine, _recordDiscrepancy, _addPhoto, _openPhoto, _removePhoto, _requestCorrection,
        });

        _hosts[OrderLinesTab].Grid.MarkTwoLineColumn("ITEM");
        _hosts[OrderLinesTab].Grid.HideColumn("PoLineId");
        _hosts[SavedLinesTab].Grid.MarkTwoLineColumn("ITEM");
        _hosts[SavedLinesTab].Grid.HideColumn("LineId");
        _hosts[PhotosTab].Grid.HideColumn("PhotoId");
        _hosts[PhotosTab].Grid.HideColumn("UploadedById");
        _hosts[CorrectionsTab].Grid.MarkStatusColumn("DECISION");

        foreach (GridHost host in _hosts)
        {
            host.Grid.SelectionChanged += (_, _) => UpdateButtons();
            host.Dock = DockStyle.Fill;
            _pageHost.Controls.Add(host);
        }

        _tabs.SetTabs(TabNames);
        _tabs.SelectionChanged += (_, _) =>
        {
            ShowPage();
            UpdateButtons();
        };

        Panel tabBar = new() { Dock = DockStyle.Fill, BackColor = Theme.White };
        _tabs.Dock = DockStyle.Fill;
        tabBar.Controls.Add(_tabs);

        TableLayoutPanel bottom = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            AutoSize = true,
            BackColor = Theme.Cream,
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(_notice, 0, 0);
        bottom.Controls.Add(DeliveryUi.ButtonBar(close, _finalize), 1, 0);

        TableLayoutPanel root = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            BackColor = Theme.Cream,
            Padding = new Padding(24, 18, 24, 16),
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(_title, 0, 0);
        root.Controls.Add(_subtitle, 0, 1);
        root.Controls.Add(_toolbar, 0, 2);
        root.Controls.Add(tabBar, 0, 3);
        root.Controls.Add(_pageHost, 0, 4);
        root.Controls.Add(bottom, 0, 5);

        Controls.Add(root);
        CancelButton = close;

        ShowPage();
        UpdateButtons();
        Shown += async (_, _) => await LoadAsync();
    }

    /// <summary>True when a save or action succeeded, so the Delivery screen should refresh.</summary>
    public bool Changed { get; private set; }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cancellation.Cancel();
            _cancellation.Dispose();
        }

        base.Dispose(disposing);
    }

    private bool Has(string code) => _permissions.TryGetValue(code, out bool granted) && granted;

    // ---------- loading and rendering ----------

    private async Task LoadAsync()
    {
        try
        {
            DeliveryDetail? detail = await _service.GetDetailAsync(_deliveryId, _cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            _detail = detail;

            if (detail is null)
            {
                _title.Text = "Delivery not found";
                _subtitle.Text = string.Empty;
                foreach (GridHost host in _hosts)
                {
                    host.ShowMessage("This delivery no longer exists.", isError: true);
                }
            }
            else
            {
                Render(detail);
            }

            UpdateButtons();
        }
        catch (OperationCanceledException)
        {
            // The dialog closed while loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            ShowLoadFailure(ex.Message);
        }
        catch (Exception) when (!IsDisposed)
        {
            ShowLoadFailure(LoadError);
        }
    }

    private void ShowLoadFailure(string text)
    {
        foreach (GridHost host in _hosts)
        {
            host.ShowMessage(text, isError: true);
        }
    }

    private void Render(DeliveryDetail d)
    {
        _title.Text = $"Delivery {d.Code}";
        _subtitle.Text = $"{d.PoCode} · {d.Supplier} · {DeliveryUi.Humanize(d.Status)}";

        _hosts[OrderLinesTab].ShowRows(OrderLinesTable(d.PoLines), "No order lines.");
        _hosts[SavedLinesTab].ShowRows(SavedLinesTable(d.Lines), "No lines saved on this delivery yet.");
        _hosts[PhotosTab].ShowRows(PhotoTable(d.Photos), "No receipt photos yet. Add at least one before finalizing.");
        _hosts[CorrectionsTab].ShowRows(CorrectionTable(d.Corrections), "No correction requests.");
    }

    private static DataTable OrderLinesTable(IReadOnlyList<PoLineStatus> lines)
    {
        DataTable table = DeliveryUi.NewTable("ITEM", "ORDERED", "ACCEPTED", "OUTSTANDING", "SAVED HERE", "PoLineId");
        foreach (PoLineStatus line in lines)
        {
            table.Rows.Add(
                $"{line.ItemName}\n{line.ItemCode}",
                DeliveryUi.Qty(line.Ordered, line.UnitName),
                DeliveryUi.Qty(line.Accepted, line.UnitName),
                DeliveryUi.Qty(line.Outstanding, line.UnitName),
                line.SavedOnThisDelivery ? "Yes" : "No",
                line.PoLineId.ToString());
        }

        return table;
    }

    private static DataTable SavedLinesTable(IReadOnlyList<DeliveryLineRow> lines)
    {
        DataTable table = DeliveryUi.NewTable(
            "ITEM", "RECEIVED", "ACCEPTED", "REJECTED", "BATCH", "EXPIRY", "CORRECTABLE", "OPEN ISSUES", "LineId");

        foreach (DeliveryLineRow line in lines)
        {
            table.Rows.Add(
                $"{line.ItemName}\n{line.ItemCode}",
                DeliveryUi.Qty(line.Received, line.UnitName),
                DeliveryUi.Qty(line.Accepted, line.UnitName),
                DeliveryUi.Qty(line.Rejected, line.UnitName),
                line.BatchNumber ?? "None",
                line.ExpiryDate is { } expiry ? expiry.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : "No expiry",
                DeliveryUi.Qty(line.Correctable, line.UnitName),
                line.OpenDiscrepancies.ToString(CultureInfo.InvariantCulture),
                line.Id.ToString());
        }

        return table;
    }

    private static DataTable PhotoTable(IReadOnlyList<ReceiptPhotoRow> photos)
    {
        DataTable table = DeliveryUi.NewTable("UPLOADED BY", "UPLOADED AT", "FILE", "PhotoId", "UploadedById");
        foreach (ReceiptPhotoRow photo in photos)
        {
            table.Rows.Add(
                photo.UploadedByName,
                DeliveryUi.Stamp(photo.UploadedAt),
                Path.GetFileName(photo.FilePath),
                photo.Id.ToString(),
                photo.UploadedBy.ToString());
        }

        return table;
    }

    private static DataTable CorrectionTable(IReadOnlyList<DeliveryCorrectionRow> corrections)
    {
        DataTable table = DeliveryUi.NewTable("REASON", "DECISION", "REQUESTED BY", "DECIDED");
        foreach (DeliveryCorrectionRow correction in corrections)
        {
            table.Rows.Add(
                correction.Reason,
                correction.Decision is null ? "Waiting" : DeliveryUi.Humanize(correction.Decision),
                correction.RequestedByName,
                correction.DecidedAt is { } decided ? DeliveryUi.Stamp(decided) : "—");
        }

        return table;
    }

    private void ShowPage()
    {
        for (int i = 0; i < _hosts.Length; i++)
        {
            _hosts[i].Visible = i == _tabs.SelectedIndex;
        }
    }

    // ---------- selection and buttons ----------

    private PoLineStatus? SelectedPoLine()
    {
        if (_detail is null || _hosts[OrderLinesTab].Grid.SelectedRow is not { } row)
        {
            return null;
        }

        return Guid.TryParse(row["PoLineId"].ToString(), out Guid id)
            ? _detail.PoLines.FirstOrDefault(l => l.PoLineId == id)
            : null;
    }

    private DeliveryLineRow? SelectedSavedLine()
    {
        if (_detail is null || _hosts[SavedLinesTab].Grid.SelectedRow is not { } row)
        {
            return null;
        }

        return Guid.TryParse(row["LineId"].ToString(), out Guid id)
            ? _detail.Lines.FirstOrDefault(l => l.Id == id)
            : null;
    }

    private ReceiptPhotoRow? SelectedPhoto()
    {
        if (_detail is null || _hosts[PhotosTab].Grid.SelectedRow is not { } row)
        {
            return null;
        }

        return Guid.TryParse(row["PhotoId"].ToString(), out Guid id)
            ? _detail.Photos.FirstOrDefault(p => p.Id == id)
            : null;
    }

    private void UpdateButtons()
    {
        int tab = _tabs.SelectedIndex;
        bool open = _detail?.IsOpen == true;
        bool finalized = _detail?.IsFinalized == true;
        bool pendingCorrection = _detail?.Corrections.Any(c => c.Decision is null) == true;
        bool canReceive = Has(PermissionCodes.ReceiveDelivery);

        _recordLine.Visible = tab == OrderLinesTab && canReceive;
        _recordLine.Enabled = _recordLine.Visible && open
            && SelectedPoLine() is { Outstanding: > 0, SavedOnThisDelivery: false };

        _recordDiscrepancy.Visible = tab == SavedLinesTab && Has(PermissionCodes.InspectDelivery);
        _recordDiscrepancy.Enabled = _recordDiscrepancy.Visible && open && SelectedSavedLine() is not null;

        bool photosTab = tab == PhotosTab;
        _addPhoto.Visible = photosTab && canReceive;
        _addPhoto.Enabled = _addPhoto.Visible && open;
        _openPhoto.Visible = photosTab;
        _openPhoto.Enabled = photosTab && SelectedPhoto() is not null;
        _removePhoto.Visible = photosTab && canReceive;
        _removePhoto.Enabled = _removePhoto.Visible && open
            && SelectedPhoto() is { } photo && photo.UploadedBy == _me;

        _requestCorrection.Visible = tab == CorrectionsTab && Has(PermissionCodes.CorrectDelivery);
        _requestCorrection.Enabled = _requestCorrection.Visible && finalized && !pendingCorrection;

        _finalize.Visible = Has(PermissionCodes.FinalizeDelivery);
        _finalize.Enabled = _finalize.Visible && open;
    }

    private void SetNotice(string text, bool isError)
    {
        _notice.Text = text;
        _notice.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    /// <summary>Runs a write, then reloads the delivery. Shows any failure in the notice line.</summary>
    private async Task RunWriteAsync(Func<Task> action, string success)
    {
        try
        {
            await action();
            if (IsDisposed)
            {
                return;
            }

            Changed = true;
            await LoadAsync();
            SetNotice(success, isError: false);
        }
        catch (OperationCanceledException)
        {
            // The dialog closed while the action ran.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            SetNotice(ex.Message, isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            SetNotice(ActionError, isError: true);
        }
    }

    // ---------- actions ----------

    private async void RecordLineClicked()
    {
        PoLineStatus? line = SelectedPoLine();
        if (line is null)
        {
            return;
        }

        using RecordLineDialog dialog = new(line);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        Guid poLineId = line.PoLineId;
        decimal received = dialog.Received;
        decimal accepted = dialog.Accepted;
        decimal rejected = dialog.Rejected;
        DateOnly? expiry = dialog.Expiry;

        await RunWriteAsync(
            () => _service.RecordLineAsync(_deliveryId, poLineId, received, accepted, rejected, expiry, _cancellation.Token),
            "Line recorded.");
    }

    private async void RecordDiscrepancyClicked()
    {
        DeliveryLineRow? line = SelectedSavedLine();
        if (line is null)
        {
            return;
        }

        using RecordDiscrepancyDialog dialog = new(line);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        Guid lineId = line.Id;
        string type = dialog.Type;
        decimal qty = dialog.Qty;
        string? description = dialog.Description;

        await RunWriteAsync(
            () => _service.RecordDiscrepancyAsync(lineId, type, qty, description, _cancellation.Token),
            "Discrepancy recorded. Resolve it from the Discrepancies screen.");
    }

    private async void AddPhotoClicked()
    {
        if (_detail is null)
        {
            return;
        }

        string? picked = null;
        using (OpenFileDialog picker = new())
        {
            picker.Title = "Choose a receipt photo";
            picker.Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif|All files|*.*";
            if (picker.ShowDialog(this) == DialogResult.OK)
            {
                picked = picker.FileName;
            }
        }

        if (picked is null)
        {
            return;
        }

        string source = picked;
        string code = _detail.Code;

        await RunWriteAsync(async () =>
        {
            await _service.AddPhotoAsync(_deliveryId, code, source, _cancellation.Token);
        }, "Receipt photo added.");
    }

    private async void RemovePhotoClicked()
    {
        ReceiptPhotoRow? photo = SelectedPhoto();
        if (photo is null)
        {
            return;
        }

        using ConfirmActionForm confirm = new(
            "Remove Photo",
            "Remove this photo? It will be deleted from the database.",
            "Remove",
            danger: true);

        if (confirm.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        Guid photoId = photo.Id;
        await RunWriteAsync(() => _service.RemovePhotoAsync(photoId, _cancellation.Token), "Photo removed.");
    }

    private async void OpenPhotoClicked()
    {
        ReceiptPhotoRow? photo = SelectedPhoto();
        if (photo is null)
        {
            return;
        }

        if (!photo.HasImage)
        {
            SetNotice("This photo has no image stored in the database.", isError: true);
            return;
        }

        try
        {
            ReceiptPhotoFile? file = await _service.GetPhotoAsync(photo.Id, _cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            if (file is null || file.Bytes.Length == 0)
            {
                SetNotice("This photo could not be found.", isError: true);
                return;
            }

            using ReceiptPhotoViewer viewer = new($"Receipt photo · {Path.GetFileName(photo.FilePath)}", file.Bytes);
            viewer.ShowDialog(this);
        }
        catch (OperationCanceledException)
        {
            // The dialog closed while the photo was loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            SetNotice(ex.Message, isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            SetNotice("Could not open the photo. Try again.", isError: true);
        }
    }

    private async void RequestCorrectionClicked()
    {
        if (_detail is null)
        {
            return;
        }

        List<DeliveryLineRow> correctable = _detail.Lines.Where(l => l.Correctable > 0).ToList();
        if (correctable.Count == 0)
        {
            SetNotice("No quantity on this delivery can be corrected.", isError: true);
            return;
        }

        using CorrectionDialog dialog = new(correctable);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        IReadOnlyList<(Guid DeliveryLineId, decimal Qty)> lines = dialog.Lines;
        string reason = dialog.Reason;

        await RunWriteAsync(
            () => _service.RequestCorrectionAsync(_deliveryId, reason, lines, _cancellation.Token),
            "Correction requested. Another approver must decide it.");
    }

    private async void FinalizeClicked()
    {
        using ConfirmActionForm confirm = new(
            "Finalize Delivery",
            "Finalize this delivery? After this, lines can only change through an approved correction.",
            "Finalize",
            danger: false);

        if (confirm.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        await RunWriteAsync(() => _service.FinalizeAsync(_deliveryId, _cancellation.Token), "Delivery finalized.");
    }
}
