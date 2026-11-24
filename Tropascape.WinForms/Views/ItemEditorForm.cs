using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Add or edit an inventory item (web Inventory.js item form: Add Item and Edit Item).
/// Low Stock Level and Bulk Limit are required text fields: a blank or non-numeric value blocks saving with a message.
/// Deactivate or Reactivate (edit only) asks for confirmation, then saves the item with the new active state.
/// The unit cannot change after an item is created. Validation rules that live in the database stay in InventoryService.
/// </summary>
public sealed class ItemEditorForm : Form
{
    private const decimal MaxQuantity = 999999999m;
    private const string DuplicateNameMessage = "An item with this name already exists. Use a different name.";

    private sealed record UnitChoice(Guid Id, string Text)
    {
        public override string ToString() => Text;
    }

    private readonly InventoryService _service;
    private readonly ItemEditModel? _existing;
    private readonly TextBox _name = new();
    private readonly ComboBox _category = new();
    private readonly ComboBox _unit = new();
    private readonly TextBox _minimum = new();
    private readonly TextBox _bulk = new();
    private readonly InputFrame _nameFrame;
    private readonly InputFrame _minimumFrame;
    private readonly InputFrame _bulkFrame;
    private readonly Label _message = new();
    private readonly Button _save = new();
    private readonly Button _stateButton = new();

    public ItemEditorForm(InventoryService service, IReadOnlyList<UnitOption> units, IEnumerable<string> categories, ItemEditModel? existing)
    {
        _service = service;
        _existing = existing;

        Name = "ItemEditorForm";
        Text = existing is null ? "Add Item" : "Edit Item";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(500, 640);
        BackColor = Theme.White;
        Font = Theme.Body();

        _name.Name = "ItemNameBox";
        _name.PlaceholderText = "For example: Fresh Milk";
        _nameFrame = new InputFrame(_name) { Width = 380 };

        _category.Name = "ItemCategoryBox";
        _category.Width = 380;
        _category.Font = Theme.Body(Theme.TextSm);
        _category.DropDownStyle = ComboBoxStyle.DropDown;
        _category.Items.AddRange(categories.Distinct().OrderBy(c => c).Cast<object>().ToArray());

        _unit.Name = "ItemUnitBox";
        _unit.Width = 380;
        _unit.Font = Theme.Body(Theme.TextSm);
        _unit.DropDownStyle = ComboBoxStyle.DropDownList;

        foreach (UnitOption unit in units)
        {
            _unit.Items.Add(new UnitChoice(unit.Id, $"{unit.UnitCode} · {unit.DisplayName}"));
        }

        _minimum.Name = "LowStockLevelBox";
        _minimum.PlaceholderText = "0";
        _minimumFrame = new InputFrame(_minimum) { Width = 380 };

        _bulk.Name = "BulkLimitBox";
        _bulk.PlaceholderText = "0";
        _bulkFrame = new InputFrame(_bulk) { Width = 380 };

        if (existing is null)
        {
            _unit.Items.Insert(0, new UnitChoice(Guid.Empty, "Choose a unit"));
            _unit.SelectedIndex = 0;
        }
        else
        {
            _unit.Enabled = false;
            _unit.SelectedItem = _unit.Items.Cast<object>().FirstOrDefault(i => i is UnitChoice c && c.Id == existing.BaseUnitId);
            _name.Text = existing.Name;
            _category.Text = existing.Category ?? string.Empty;
            _minimum.Text = FormatQuantity(existing.MinimumQty);
            _bulk.Text = existing.BulkThreshold is { } bulk ? FormatQuantity(bulk) : string.Empty;
        }

        string unitCode = existing?.UnitCode ?? "unit";

        Label heading = new()
        {
            Name = "ItemEditorHeading",
            Dock = DockStyle.Top,
            Height = 60,
            Text = existing is null ? "Add Item" : "Edit Item",
            Font = Theme.Body(18f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(28, 20, 28, 0),
        };

        FlowLayoutPanel fields = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(28, 8, 28, 0),
            BackColor = Theme.White,
        };

        AddField(fields, "Item Name *", _nameFrame);
        AddField(fields, "Category", _category);
        AddField(fields, "Unit *", _unit);
        AddField(fields, $"Low Stock Level ({unitCode}) *", _minimumFrame);
        AddField(fields, $"Bulk Limit ({unitCode}) *", _bulkFrame);

        _message.Name = "ItemEditorMessage";
        _message.AutoSize = false;
        _message.Dock = DockStyle.Bottom;
        _message.Height = 40;
        _message.Padding = new Padding(28, 0, 28, 0);
        _message.Font = Theme.Body(Theme.TextSm);
        _message.ForeColor = Theme.Danger;
        _message.TextAlign = ContentAlignment.MiddleLeft;

        Panel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 76,
            Padding = new Padding(28, 16, 28, 16),
            BackColor = Theme.White,
        };

        // Right-docked controls stack from the first added: Save first puts it on the far right, Cancel to its left (web order).
        _save.Name = "ItemSaveButton";
        _save.Text = existing is null ? "Add Item" : "Save Changes";
        _save.Dock = DockStyle.None;
        _save.Width = 140;
        _save.Height = 44;
        _save.Margin = new Padding(0);
        Theme.StylePrimary(_save);
        Theme.Round(_save, 8);
        _save.Click += Save_Click;

        Button cancel = new() { Name = "ItemCancelButton", Text = "Cancel", Dock = DockStyle.None, Width = 100, Height = 44, Margin = new Padding(0, 0, 12, 0) };
        Theme.StyleSecondary(cancel);
        Theme.Round(cancel, 8);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
        FlowLayoutPanel actions = new()
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.White,
        };
        actions.Controls.Add(cancel);
        actions.Controls.Add(_save);
        footer.Controls.Add(actions);

        if (existing is not null)
        {
            _stateButton.Name = "ItemStateButton";
            _stateButton.Text = existing.Active ? "Deactivate Item" : "Reactivate Item";
            _stateButton.Dock = DockStyle.Left;
            _stateButton.Width = 180;
            _stateButton.Height = 44;
            _stateButton.Margin = new Padding(0, 0, 12, 0);
            Theme.StyleSecondary(_stateButton);
            if (existing.Active)
            {
                _stateButton.ForeColor = Theme.Danger;
            }

            Theme.Round(_stateButton, 8);
            _stateButton.Click += StateButton_Click;
            footer.Controls.Add(_stateButton);
        }

        CancelButton = cancel;

        // Docking order: fields fill first; then the message and footer at the bottom; the heading last so it docks at the top.
        Controls.Add(fields);
        Controls.Add(_message);
        Controls.Add(footer);
        Controls.Add(heading);
    }

    private static string FormatQuantity(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static void AddField(FlowLayoutPanel parent, string label, Control input)
    {
        parent.Controls.Add(new Label
        {
            AutoSize = true,
            Text = label,
            ForeColor = Theme.Ink,
            Font = Theme.Body(Theme.TextSm, FontStyle.Bold),
            Margin = new Padding(0, 16, 0, 8),
        });
        input.Margin = new Padding(0, 0, 0, 4);
        parent.Controls.Add(input);
    }

    /// <summary>Reads one required quantity. Blank, non-numeric, negative, or too large values fail with a message.</summary>
    private static bool TryReadQuantity(string text, string label, out decimal value, out string? error)
    {
        string trimmed = text.Trim();
        value = 0m;
        error = null;

        if (trimmed.Length == 0)
        {
            error = $"Enter the {label}.";
            return false;
        }

        if (!decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
        {
            error = $"The {label} must be a number.";
            return false;
        }

        if (value < 0m || value > MaxQuantity)
        {
            error = $"The {label} must be between 0 and {MaxQuantity:0}.";
            return false;
        }

        return true;
    }

    private async void Save_Click(object? sender, EventArgs e)
    {
        _message.Text = string.Empty;

        // Web wording: one message when either required amount is blank
        if (_minimum.Text.Trim().Length == 0 || _bulk.Text.Trim().Length == 0)
        {
            _message.Text = "Enter the Low Stock Level and Bulk Limit.";
            return;
        }

        if (!TryReadQuantity(_minimum.Text, "Low Stock Level", out decimal minimum, out string? minimumError))
        {
            _message.Text = minimumError ?? "Enter the Low Stock Level.";
            return;
        }

        if (!TryReadQuantity(_bulk.Text, "Bulk Limit", out decimal bulk, out string? bulkError))
        {
            _message.Text = bulkError ?? "Enter the Bulk Limit.";
            return;
        }

        if (string.IsNullOrWhiteSpace(_name.Text))
        {
            _message.Text = "Enter the item name.";
            return;
        }

        UnitChoice? chosenUnit = _unit.SelectedItem as UnitChoice;
        if (_existing is null && (chosenUnit is null || chosenUnit.Id == Guid.Empty))
        {
            _message.Text = "Choose a unit.";
            return;
        }

        _save.Enabled = false;

        try
        {
            // Target: new items start at the Low Stock Level; edits never go below the saved target.
            decimal target = _existing is null ? minimum : Math.Max(_existing.TargetQty, minimum);

            ItemSaveRequest request = new(
                _existing?.ItemId,
                _name.Text,
                _category.Text,
                _existing is null ? chosenUnit!.Id : _existing.BaseUnitId,
                _existing?.Active ?? true,
                minimum,
                target,
                bulk);

            await _service.SaveItemAsync(request);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (ServiceException ex)
        {
            _message.Text = PlainError(ex.Message);
            _save.Enabled = true;
        }
    }

    /// <summary>Deactivate or Reactivate, after the user confirms. Saves the item's current values with the new active state.</summary>
    private async void StateButton_Click(object? sender, EventArgs e)
    {
        if (_existing is null)
        {
            return;
        }

        bool activate = !_existing.Active;

        using ConfirmActionForm confirm = ConfirmActionForm.ForItemState(activate);
        if (confirm.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _message.Text = string.Empty;
        _stateButton.Enabled = false;

        try
        {
            ItemSaveRequest request = new(
                _existing.ItemId,
                _existing.Name,
                _existing.Category ?? string.Empty,
                _existing.BaseUnitId,
                activate,
                _existing.MinimumQty,
                _existing.TargetQty,
                _existing.BulkThreshold ?? 0m);

            await _service.SaveItemAsync(request);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (ServiceException ex)
        {
            _message.Text = PlainError(ex.Message);
            _stateButton.Enabled = true;
        }
    }

    /// <summary>Plain wording for the duplicate-name rule (migration 046). Other messages pass through unchanged.</summary>
    private static string PlainError(string message)
    {
        return message.Contains("inventory_items_name_unique", StringComparison.OrdinalIgnoreCase)
            || message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
            ? DuplicateNameMessage
            : message;
    }
}
