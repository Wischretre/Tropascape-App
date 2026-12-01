using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Add New Restock Form popup (web RepF.js openNewForm). Add the low-stock items in one step, or add one item at a time.
/// Each item can appear once. Validation follows the web's order and messages. Submitting closes the popup with the new form.
/// </summary>
public sealed class AddRestockFormPopup : Form
{
    private const string DuplicateMessage = "The same item is in more than one row. Remove one of them.";

    private sealed record ItemPick(Guid Id, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed class LineEditor
    {
        public LineEditor(IEnumerable<object> picks)
        {
            Item = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, Font = Theme.Body(Theme.TextSm) };
            Item.Items.AddRange(picks.ToArray());
            Item.SelectedIndex = -1;

            // Text box, not NumericUpDown (which always shows 4 decimals). Zero shows as 0; decimals are still typed.
            Qty = new TextBox
            {
                PlaceholderText = "0",
                Width = 120,
                Font = Theme.Body(Theme.TextSm),
            };

            Remove = new Button { Text = "Remove", AutoSize = true, Height = 34, Padding = new Padding(12, 0, 12, 0), Margin = new Padding(8, 0, 0, 0) };
            Theme.StyleDanger(Remove);
            Theme.Round(Remove, Theme.RadiusControl);

            Row = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8),
            };
            Row.Controls.Add(Item);
            Row.Controls.Add(Qty);
            Row.Controls.Add(Remove);
        }

        public ComboBox Item { get; }

        public TextBox Qty { get; }

        public Button Remove { get; }

        public FlowLayoutPanel Row { get; }
    }

    private readonly PurchasingService _service;
    private readonly List<ItemPick> _picks;
    private readonly List<Guid> _suggested;
    private readonly List<LineEditor> _lines = new();
    private readonly FlowLayoutPanel _rows = new();
    private readonly Label _message = new();
    private readonly Button _suggest = new();
    private readonly Button _submit = new();
    private bool _adjusting;

    /// <summary>The form that was submitted, or null when cancelled.</summary>
    public RestockSubmitResult? Result { get; private set; }

    /// <summary>Notice for the page after a successful submit.</summary>
    public string? ResultMessage { get; private set; }

    public AddRestockFormPopup(PurchasingService service, IReadOnlyList<PurchasingItemOption> items, IReadOnlySet<Guid> lowStock)
    {
        _service = service;
        _picks = items.Select(i => new ItemPick(i.Id, $"{i.Name} \u00b7 {i.ItemCode} ({i.UnitName})")).ToList();
        _suggested = items.Where(i => lowStock.Contains(i.Id)).Select(i => i.Id).ToList();

        Name = "AddRestockFormPopup";
        Text = "Add New Restock Form";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(600, 520);
        BackColor = Theme.White;
        Font = Theme.Body();

        Label heading = new()
        {
            Dock = DockStyle.Top,
            Height = 56,
            Text = "Add New Restock Form",
            Font = Theme.Body(18f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(24, 16, 24, 0),
        };

        int count = _suggested.Count;
        _suggest.Text = count > 0 ? $"Add {count} Low-Stock Item{(count == 1 ? string.Empty : "s")}" : "No Low-Stock Items";
        _suggest.Enabled = count > 0;
        _suggest.AutoSize = true;
        _suggest.Height = 36;
        _suggest.Padding = new Padding(14, 0, 14, 0);
        _suggest.Margin = new Padding(0, 0, 10, 0);
        Theme.StyleSecondary(_suggest);
        Theme.Round(_suggest, Theme.RadiusControl);
        _suggest.Click += (_, _) => AddSuggested();

        Button addItem = new() { Text = "Add Item", AutoSize = true, Height = 36, Padding = new Padding(14, 0, 14, 0) };
        Theme.StyleSecondary(addItem);
        Theme.Round(addItem, Theme.RadiusControl);
        addItem.Click += (_, _) => AddLine(null, null);

        FlowLayoutPanel toolbar = new()
        {
            Dock = DockStyle.Top,
            Height = 56,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(24, 10, 24, 10),
        };
        toolbar.Controls.Add(_suggest);
        toolbar.Controls.Add(addItem);

        Label captions = new()
        {
            Dock = DockStyle.Top,
            Height = 28,
            Text = "Item                                                                    Quantity",
            Font = Theme.Body(9.5f, FontStyle.Bold),
            ForeColor = Theme.Muted,
            Padding = new Padding(24, 0, 24, 0),
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _rows.Dock = DockStyle.Fill;
        _rows.AutoScroll = true;
        _rows.FlowDirection = FlowDirection.TopDown;
        _rows.WrapContents = false;
        _rows.Padding = new Padding(24, 4, 24, 0);
        _rows.BackColor = Theme.White;

        _message.Dock = DockStyle.Bottom;
        _message.Height = 30;
        _message.Padding = new Padding(24, 0, 24, 0);
        _message.Font = Theme.Body(Theme.TextSm);
        _message.ForeColor = Theme.Danger;
        _message.TextAlign = ContentAlignment.MiddleLeft;

        Panel footer = new() { Dock = DockStyle.Bottom, Height = 68, Padding = new Padding(24, 14, 24, 14), BackColor = Theme.White };
        _submit.Text = "Submit Restock Form";
        _submit.Dock = DockStyle.Right;
        _submit.Width = 190;
        _submit.Margin = new Padding(0, 0, 12, 0);
        Theme.StylePrimary(_submit);
        Theme.Round(_submit, Theme.RadiusControl);
        _submit.Click += async (_, _) => await SubmitAsync();
        footer.Controls.Add(_submit);

        Button cancel = new() { Text = "Cancel", Dock = DockStyle.Right, Width = 110 };
        Theme.StyleSecondary(cancel);
        Theme.Round(cancel, Theme.RadiusControl);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
        footer.Controls.Add(cancel);

        CancelButton = cancel;

        // Add order: rows fill, message and footer at the bottom, toolbar and heading at the top.
        Controls.Add(_rows);
        Controls.Add(_message);
        Controls.Add(footer);
        Controls.Add(captions);
        Controls.Add(toolbar);
        Controls.Add(heading);

        AddLine(null, null);
    }

    private void AddSuggested()
    {
        foreach (Guid id in _suggested)
        {
            if (_lines.Any(l => PickedId(l) == id))
            {
                continue;
            }

            AddLine(id, null);
        }
    }

    private void AddLine(Guid? itemId, decimal? qty)
    {
        LineEditor editor = new(_picks);
        if (itemId is { } id && _picks.FirstOrDefault(p => p.Id == id) is { } pick)
        {
            editor.Item.SelectedItem = pick;
        }

        if (qty is { } q)
        {
            editor.Qty.Text = ViewText.Number(q);
        }

        editor.Item.SelectedIndexChanged += (_, _) => OnItemChanged(editor);
        editor.Remove.Click += (_, _) => RemoveLine(editor);

        _lines.Add(editor);
        _rows.Controls.Add(editor.Row);
    }

    private void RemoveLine(LineEditor editor)
    {
        _lines.Remove(editor);
        _rows.Controls.Remove(editor.Row);
        editor.Row.Dispose();
    }

    /// <summary>A picked item already in another row is refused, as on the web.</summary>
    private void OnItemChanged(LineEditor editor)
    {
        if (_adjusting)
        {
            return;
        }

        Guid? picked = PickedId(editor);
        if (picked is null)
        {
            return;
        }

        bool duplicate = _lines.Any(l => l != editor && PickedId(l) == picked);
        if (!duplicate)
        {
            _message.Text = string.Empty;
            return;
        }

        _adjusting = true;
        try
        {
            editor.Item.SelectedIndex = -1;
        }
        finally
        {
            _adjusting = false;
        }

        _message.Text = DuplicateMessage;
    }

    /// <summary>Reads a quantity typed in a line. Blank or not a number reads as 0.</summary>
    private static decimal ReadQty(TextBox box) =>
        decimal.TryParse(box.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value) ? value : 0m;

    private static Guid? PickedId(LineEditor editor) => (editor.Item.SelectedItem as ItemPick)?.Id;

    private async Task SubmitAsync()
    {
        _message.Text = string.Empty;

        List<Guid> chosen = _lines.Select(PickedId).Where(id => id is not null).Select(id => id!.Value).ToList();

        if (chosen.Count == 0)
        {
            _message.Text = "Add at least one item.";
            return;
        }

        if (_lines.Any(l => PickedId(l) is null))
        {
            _message.Text = "Choose an item for every line.";
            return;
        }

        if (chosen.Distinct().Count() != chosen.Count)
        {
            _message.Text = DuplicateMessage;
            return;
        }

        if (_lines.Any(l => ReadQty(l.Qty) <= 0))
        {
            _message.Text = "Each quantity must be greater than zero.";
            return;
        }

        _submit.Enabled = false;
        try
        {
            List<(Guid ItemId, decimal Qty)> lines = _lines
                .Select(l => (PickedId(l)!.Value, ReadQty(l.Qty)))
                .ToList();

            RestockSubmitResult result = await _service.SubmitRestockFormAsync(lines);
            Result = result;
            ResultMessage = result.Note is null
                ? "Restock Form submitted to purchasing."
                : $"Restock Form submitted to purchasing. {result.Note}";
            DialogResult = DialogResult.OK;
        }
        catch (ServiceException ex)
        {
            _message.Text = ex.Message;
            _submit.Enabled = true;
        }
        catch (Exception)
        {
            _message.Text = "Could not submit the Restock Form. Try again.";
            _submit.Enabled = true;
        }
    }
}

/// <summary>
/// Allocate popup (web RepF.js openAllocate). Choose an issued purchase order line for the same item and an amount,
/// which cannot be more than what remains on the Restock Form line.
/// </summary>
public sealed class AllocateRestockPopup : Form
{
    private sealed record PoPick(Guid Id, string Text)
    {
        public override string ToString() => Text;
    }

    private readonly PurchasingService _service;
    private readonly RestockFormLineRow _line;
    private readonly ComboBox _po = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 380, Font = Theme.Body(Theme.TextSm) };
    // Text box, not NumericUpDown (which always shows 4 decimals). Zero shows as 0; decimals are still typed.
    private readonly TextBox _qty = new() { PlaceholderText = "0", Width = 180, Font = Theme.Body(Theme.TextSm) };
    private readonly Label _message = new();
    private readonly Button _allocate = new();

    /// <summary>Notice for the page after a successful allocation.</summary>
    public string? ResultMessage { get; private set; }

    public AllocateRestockPopup(PurchasingService service, RestockFormLineRow line, IReadOnlyList<RestockPoLineOption> poLines)
    {
        _service = service;
        _line = line;

        Name = "AllocateRestockPopup";
        Text = "Allocate to Purchase Order";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(520, 370);
        BackColor = Theme.White;
        Font = Theme.Body();

        Label heading = new()
        {
            Dock = DockStyle.Top,
            Height = 56,
            Text = "Allocate to Purchase Order",
            Font = Theme.Body(18f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(24, 16, 24, 0),
        };

        Panel summary = new() { Dock = DockStyle.Top, Height = 92, BackColor = Theme.Sand, Padding = new Padding(16, 12, 16, 12) };
        Label summaryText = new()
        {
            Dock = DockStyle.Fill,
            Text = $"{line.ItemName}\nRequested {ViewText.Number(line.Requested)} {line.UnitName}  \u00b7  Allocated {ViewText.Number(line.Allocated)} {line.UnitName}  \u00b7  Remaining {ViewText.Number(line.Remaining)} {line.UnitName}",
            Font = Theme.Body(Theme.TextSm),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        summary.Controls.Add(summaryText);

        FlowLayoutPanel fields = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(24, 12, 24, 0),
            BackColor = Theme.White,
        };

        foreach (RestockPoLineOption option in poLines)
        {
            _po.Items.Add(new PoPick(option.Id, $"{option.PoCode} \u00b7 {ViewText.Number(option.OrderedQty)} {line.UnitName} ordered"));
        }

        if (_po.Items.Count > 0)
        {
            _po.SelectedIndex = 0;
        }

        _qty.Text = ViewText.Number(System.Math.Max(line.Remaining, 0m));

        fields.Controls.Add(FieldCaption("Purchase Order *"));
        fields.Controls.Add(_po);
        fields.Controls.Add(FieldCaption($"Amount to Allocate ({line.UnitName}) *"));
        fields.Controls.Add(_qty);
        fields.Controls.Add(new Label
        {
            AutoSize = true,
            Font = Theme.Body(Theme.TextXs),
            ForeColor = Theme.Muted,
            Text = "Cannot be more than the Remaining amount.",
            Margin = new Padding(0, 4, 0, 0),
        });

        _message.Dock = DockStyle.Bottom;
        _message.Height = 30;
        _message.Padding = new Padding(24, 0, 24, 0);
        _message.Font = Theme.Body(Theme.TextSm);
        _message.ForeColor = Theme.Danger;
        _message.TextAlign = ContentAlignment.MiddleLeft;

        if (poLines.Count == 0)
        {
            _message.Text = "No issued purchase order has this item yet.";
        }

        Panel footer = new() { Dock = DockStyle.Bottom, Height = 68, Padding = new Padding(24, 14, 24, 14), BackColor = Theme.White };
        _allocate.Text = "Allocate";
        _allocate.Dock = DockStyle.Right;
        _allocate.Width = 130;
        _allocate.Margin = new Padding(0, 0, 12, 0);
        _allocate.Enabled = poLines.Count > 0 && line.Remaining > 0;
        Theme.StylePrimary(_allocate);
        Theme.Round(_allocate, Theme.RadiusControl);
        _allocate.Click += async (_, _) => await AllocateAsync();
        footer.Controls.Add(_allocate);

        Button cancel = new() { Text = "Cancel", Dock = DockStyle.Right, Width = 110 };
        Theme.StyleSecondary(cancel);
        Theme.Round(cancel, Theme.RadiusControl);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
        footer.Controls.Add(cancel);

        CancelButton = cancel;

        // Add order: fields fill, message and footer at the bottom, summary and heading at the top.
        Controls.Add(fields);
        Controls.Add(_message);
        Controls.Add(footer);
        Controls.Add(summary);
        Controls.Add(heading);
    }

    private static Label FieldCaption(string text) => new()
    {
        AutoSize = true,
        Text = text,
        ForeColor = Theme.Ink,
        Font = Theme.Body(Theme.TextSm, FontStyle.Bold),
        Margin = new Padding(0, 10, 0, 6),
    };

    private async Task AllocateAsync()
    {
        _message.Text = string.Empty;

        if (_po.SelectedItem is not PoPick pick)
        {
            _message.Text = "Choose a purchase order.";
            return;
        }

        decimal qty = decimal.TryParse(_qty.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal typed) ? typed : 0m;
        if (qty <= 0)
        {
            _message.Text = "Enter an amount greater than zero.";
            return;
        }

        if (qty > _line.Remaining)
        {
            _message.Text = $"You can allocate at most {ViewText.Number(_line.Remaining)} {_line.UnitName}.";
            return;
        }

        _allocate.Enabled = false;
        try
        {
            await _service.AllocateRestockLineAsync(_line.Id, pick.Id, qty);
            ResultMessage = "Allocated to the purchase order.";
            DialogResult = DialogResult.OK;
        }
        catch (ServiceException ex)
        {
            _message.Text = ex.Message;
            _allocate.Enabled = true;
        }
        catch (Exception)
        {
            _message.Text = "Could not allocate. Try again.";
            _allocate.Enabled = true;
        }
    }
}
