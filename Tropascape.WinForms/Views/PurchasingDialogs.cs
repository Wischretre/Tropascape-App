using System.Data;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>Shared pieces for the Purchasing dialogs: plain forms, labels, buttons, and a one-line text prompt.</summary>
internal static class PurchasingUi
{
    public static Form NewDialog(string title, int width, int height)
    {
        return new Form
        {
            Text = title,
            ClientSize = new Size(width, height),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            BackColor = Theme.White,
        };
    }

    public static Label Caption(string text)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            Font = Theme.Body(9.5f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            Margin = new Padding(0, 8, 0, 4),
        };
    }

    public static Label Message()
    {
        return new Label { AutoSize = true, Font = Theme.Body(9.5f), ForeColor = Theme.Muted, Margin = new Padding(0, 6, 0, 0) };
    }

    public static void Show(Label label, string text, bool error)
    {
        label.Text = text;
        label.ForeColor = error ? Theme.Danger : Theme.Muted;
    }

    public static System.Windows.Forms.Button Button(string text, bool primary)
    {
        System.Windows.Forms.Button button = new() { Text = text, Width = 130, Height = 38, Margin = new Padding(8, 0, 0, 0) };
        if (primary)
        {
            Theme.StylePrimary(button);
        }
        else
        {
            Theme.StyleSecondary(button);
        }

        Theme.Round(button, 8);
        return button;
    }

    public static bool TryDecimal(object? value, out decimal result)
    {
        return decimal.TryParse(value?.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out result);
    }

    /// <summary>A one-line (or multi-line) text prompt. Returns null when cancelled or blank.</summary>
    public static string? Prompt(IWin32Window? owner, string title, string label, bool multiline = false)
    {
        Form form = NewDialog(title, 460, multiline ? 260 : 170);
        Label caption = Caption(label);
        caption.Location = new Point(20, 14);

        TextBox box = new()
        {
            Location = new Point(20, 40),
            Width = 410,
            Height = multiline ? 130 : 26,
            Multiline = multiline,
            MaxLength = 500,
            Font = Theme.Body(10f),
        };

        System.Windows.Forms.Button ok = Button("Save", primary: true);
        ok.Location = new Point(230, multiline ? 200 : 110);
        ok.Click += (_, _) => form.DialogResult = DialogResult.OK;

        System.Windows.Forms.Button cancel = Button("Cancel", primary: false);
        cancel.Location = new Point(360, multiline ? 200 : 110);
        cancel.Click += (_, _) => form.DialogResult = DialogResult.Cancel;

        form.Controls.Add(caption);
        form.Controls.Add(box);
        form.Controls.Add(ok);
        form.Controls.Add(cancel);
        form.AcceptButton = ok;
        form.CancelButton = cancel;

        return form.ShowDialog(owner) == DialogResult.OK && box.Text.Trim().Length > 0
            ? box.Text.Trim()
            : null;
    }
}

/// <summary>Edit a draft: supplier (only suppliers that offer every item), urgent flag, expected date, location, notes, and each line's quantity and price.</summary>
public sealed class DraftEditorDialog : Form
{
    private readonly PurchasingService _service;
    private readonly DraftOrderRow _draft;
    private readonly ComboBox _supplier = new() { DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(SupplierOption.Name), Dock = DockStyle.Fill };
    private readonly CheckBox _urgent = new() { Text = "Urgent order", AutoSize = true };
    private readonly DateTimePicker _expected = new() { Format = DateTimePickerFormat.Long, ShowCheckBox = true, Width = 320 };
    private readonly TextBox _location = new() { Dock = DockStyle.Fill, MaxLength = 120 };
    private readonly TextBox _notes = new() { Dock = DockStyle.Fill, MaxLength = 300, Multiline = true, Height = 56 };
    private readonly DataGridView _lines = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = Theme.White };
    private readonly Label _message = PurchasingUi.Message();
    private readonly Button _save = PurchasingUi.Button("Save Changes", primary: true);
    private readonly Button _close = PurchasingUi.Button("Close", primary: false);

    public DraftEditorDialog(PurchasingService service, DraftOrderRow draft)
    {
        _service = service;
        _draft = draft;

        Text = "Edit Draft " + draft.Code;
        ClientSize = new Size(760, 640);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Theme.White;

        _lines.Columns.Add(new DataGridViewTextBoxColumn { Name = "Item", HeaderText = "Item", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _lines.Columns.Add(new DataGridViewTextBoxColumn { Name = "Unit", HeaderText = "Unit", ReadOnly = true, Width = 70 });
        _lines.Columns.Add(new DataGridViewTextBoxColumn { Name = "Qty", HeaderText = "Quantity", Width = 110 });
        _lines.Columns.Add(new DataGridViewTextBoxColumn { Name = "Price", HeaderText = "Unit price (PHP)", Width = 130 });
        _lines.Columns.Add(new DataGridViewTextBoxColumn { Name = "LineId", Visible = false });
        _lines.Columns.Add(new DataGridViewTextBoxColumn { Name = "ItemId", Visible = false });

        foreach (DraftLineRow l in draft.Lines)
        {
            _lines.Rows.Add(l.ItemName + "  ·  " + l.ItemCode, l.UnitName, l.Qty.ToString("0.####", CultureInfo.InvariantCulture), l.Price.ToString("0.####", CultureInfo.InvariantCulture), l.Id.ToString(), l.ItemId.ToString());
        }

        _urgent.Checked = draft.IsUrgent;
        _expected.Checked = draft.ExpectedAt is not null;
        _expected.Value = draft.ExpectedAt?.DateTime ?? DateTime.Today;
        _location.Text = draft.DeliveryLocation ?? string.Empty;
        _notes.Text = draft.DeliveryNotes ?? string.Empty;

        TableLayoutPanel layout = new() { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 9, Padding = new Padding(22, 18, 22, 16) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 9; i++)
        {
            layout.RowStyles.Add(new RowStyle(i == 6 ? SizeType.Percent : SizeType.AutoSize, i == 6 ? 100F : 0F));
        }

        layout.Controls.Add(PurchasingUi.Caption("Supplier"), 0, 0);
        layout.Controls.Add(_supplier, 1, 0);
        layout.Controls.Add(PurchasingUi.Caption("Urgent"), 0, 1);
        layout.Controls.Add(_urgent, 1, 1);
        layout.Controls.Add(PurchasingUi.Caption("Expected delivery"), 0, 2);
        layout.Controls.Add(_expected, 1, 2);
        layout.Controls.Add(PurchasingUi.Caption("Deliver to"), 0, 3);
        layout.Controls.Add(_location, 1, 3);
        layout.Controls.Add(PurchasingUi.Caption("Notes"), 0, 4);
        layout.Controls.Add(_notes, 1, 4);
        Label linesCaption = PurchasingUi.Caption("Lines (quantity in base unit, price per unit)");
        layout.Controls.Add(linesCaption, 0, 5);
        layout.SetColumnSpan(linesCaption, 2);
        layout.Controls.Add(_lines, 0, 6);
        layout.SetColumnSpan(_lines, 2);
        layout.Controls.Add(_message, 0, 7);
        layout.SetColumnSpan(_message, 2);

        FlowLayoutPanel buttons = new() { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        buttons.Controls.Add(_close);
        buttons.Controls.Add(_save);
        layout.Controls.Add(buttons, 0, 8);
        layout.SetColumnSpan(buttons, 2);

        Controls.Add(layout);

        _save.Click += async (_, _) => await SaveAsync();
        _close.Click += (_, _) => Close();
        Shown += async (_, _) => await LoadSuppliersAsync();
    }

    private async Task LoadSuppliersAsync()
    {
        try
        {
            IReadOnlyList<SupplierOption> options = await _service.GetEligibleSuppliersAsync(_draft.Lines.Select(l => l.ItemId).Distinct().ToList());
            if (IsDisposed)
            {
                return;
            }

            _supplier.DataSource = options.ToList();
            if (options.FirstOrDefault(o => o.Id == _draft.SupplierId) is { } current)
            {
                _supplier.SelectedItem = current;
            }
            else
            {
                PurchasingUi.Show(_message, "The current supplier does not offer every item. Choose a supplier that does.", error: true);
            }
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not load suppliers. Try again.", error: true);
        }
    }

    private async Task SaveAsync()
    {
        if (_supplier.SelectedItem is not SupplierOption supplier)
        {
            PurchasingUi.Show(_message, "Choose a supplier.", error: true);
            return;
        }

        var lines = new List<(Guid LineId, decimal Qty, decimal Price)>();

        foreach (DataGridViewRow row in _lines.Rows)
        {
            if (!PurchasingUi.TryDecimal(row.Cells["Qty"].Value, out decimal qty) || qty <= 0)
            {
                PurchasingUi.Show(_message, "Each quantity must be greater than zero.", error: true);
                return;
            }

            if (!PurchasingUi.TryDecimal(row.Cells["Price"].Value, out decimal price) || price <= 0)
            {
                PurchasingUi.Show(_message, "Each price must be greater than zero.", error: true);
                return;
            }

            lines.Add((Guid.Parse(row.Cells["LineId"].Value!.ToString()!), qty, price));
        }

        DateOnly? expected = _expected.Checked ? DateOnly.FromDateTime(_expected.Value) : null;

        _save.Enabled = false;
        try
        {
            await _service.UpdateDraftAsync(_draft.Id, supplier.Id, lines, _urgent.Checked, expected, _location.Text, _notes.Text);
            DialogResult = DialogResult.OK;
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
            _save.Enabled = true;
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not save the draft. Try again.", error: true);
            _save.Enabled = true;
        }
    }
}

/// <summary>Approve a draft and issue it. Finance can pick another supplier that offers every item.</summary>
public sealed class ApproveDraftDialog : Form
{
    private readonly PurchasingService _service;
    private readonly DraftOrderRow _draft;
    private readonly ComboBox _supplier = new() { DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(SupplierOption.Name), Dock = DockStyle.Fill };
    private readonly Label _message = PurchasingUi.Message();
    private readonly Button _approve = PurchasingUi.Button("Approve and Issue", primary: true);

    /// <summary>Result text for the Purchasing screen.</summary>
    public string? ResultMessage { get; private set; }

    public ApproveDraftDialog(PurchasingService service, DraftOrderRow draft)
    {
        _service = service;
        _draft = draft;

        Text = "Approve " + draft.Code;
        ClientSize = new Size(560, 300);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Theme.White;

        Label info = new()
        {
            AutoSize = true,
            MaximumSize = new Size(512, 0),
            Font = Theme.Body(9.5f),
            ForeColor = Theme.Ink,
            Text = draft.ExpectedAt is null
                ? "Set the expected delivery date in Edit Draft before approving."
                : $"Expected delivery: {draft.ExpectedAt.Value.ToOffset(TimeSpan.FromHours(8)):MMMM d, yyyy}. Approving sends the order to the supplier by email when they have one on file.",
        };

        TableLayoutPanel layout = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(22, 18, 22, 16) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(info, 0, 0);
        layout.Controls.Add(PurchasingUi.Caption("Supplier (default is the one on the draft)"), 0, 1);
        layout.Controls.Add(_supplier, 0, 2);
        layout.Controls.Add(_message, 0, 3);

        FlowLayoutPanel buttons = new() { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        Button close = PurchasingUi.Button("Cancel", primary: false);
        close.Click += (_, _) => DialogResult = DialogResult.Cancel;
        buttons.Controls.Add(close);
        buttons.Controls.Add(_approve);
        layout.Controls.Add(buttons, 0, 4);

        Controls.Add(layout);

        _approve.AutoSize = true;
        _approve.MinimumSize = new Size(0, 38);
        _approve.Padding = new Padding(14, 0, 14, 0);

        _approve.Click += async (_, _) => await ApproveAsync();
        Shown += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            IReadOnlyList<SupplierOption> options = await _service.GetEligibleSuppliersAsync(_draft.Lines.Select(l => l.ItemId).Distinct().ToList());
            if (IsDisposed)
            {
                return;
            }

            _supplier.DataSource = options.ToList();
            if (options.FirstOrDefault(o => o.Id == _draft.SupplierId) is { } current)
            {
                _supplier.SelectedItem = current;
            }
            else if (options.Count == 0)
            {
                PurchasingUi.Show(_message, "No active supplier offers every item on this order.", error: true);
                _approve.Enabled = false;
            }
            else
            {
                PurchasingUi.Show(_message, "The draft's supplier no longer offers every item. Pick one that does.", error: true);
            }
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not load suppliers. Try again.", error: true);
        }
    }

    private async Task ApproveAsync()
    {
        if (_supplier.SelectedItem is not SupplierOption supplier)
        {
            PurchasingUi.Show(_message, "Choose a supplier.", error: true);
            return;
        }

        _approve.Enabled = false;
        try
        {
            OrderApprovalResult result = await _service.ApproveDraftAsync(_draft.Id, supplier.Id);
            ResultMessage = result.EmailQueued
                ? $"Order {result.Code} approved and queued by email to {result.Supplier}."
                : $"Order {result.Code} approved. {result.Supplier} has no email on file, so call the supplier.";
            DialogResult = DialogResult.OK;
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
            _approve.Enabled = true;
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not approve the order. Try again.", error: true);
            _approve.Enabled = true;
        }
    }
}

/// <summary>Submit a Restock Form: pick items and quantities in base units.</summary>
public sealed class RestockFormDialog : Form
{
    private readonly PurchasingService _service;
    private readonly DataGridView _lines = new() { Dock = DockStyle.Fill, AllowUserToDeleteRows = true, RowHeadersVisible = false, BackgroundColor = Theme.White };
    private readonly Label _message = PurchasingUi.Message();
    private readonly Button _submit = PurchasingUi.Button("Submit Restock Form", primary: true);

    /// <summary>Result text for the Purchasing screen.</summary>
    public string? ResultMessage { get; private set; }

    public RestockFormDialog(PurchasingService service)
    {
        _service = service;

        Text = "New Restock Form";
        ClientSize = new Size(620, 480);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Theme.White;

        _lines.Columns.Add(new DataGridViewComboBoxColumn
        {
            Name = "Item",
            HeaderText = "Item",
            DisplayMember = nameof(RequisitionFormDialog.ItemChoice.Label),
            ValueMember = nameof(RequisitionFormDialog.ItemChoice.Id),
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
        });
        _lines.Columns.Add(new DataGridViewTextBoxColumn { Name = "Qty", HeaderText = "Quantity (base unit)", Width = 160 });

        TableLayoutPanel layout = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(22, 18, 22, 16) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(new Label
        {
            AutoSize = true,
            Font = Theme.Body(9.5f),
            ForeColor = Theme.Ink,
            Text = "Add each item once. If a supplier has a current price for every item, draft orders are created now.",
        }, 0, 0);
        layout.Controls.Add(_lines, 0, 1);
        layout.Controls.Add(_message, 0, 2);

        FlowLayoutPanel buttons = new() { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        Button cancel = PurchasingUi.Button("Cancel", primary: false);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_submit);
        layout.Controls.Add(buttons, 0, 3);

        Controls.Add(layout);

        _submit.Click += async (_, _) => await SubmitAsync();
        Shown += async (_, _) => await LoadItemsAsync();
    }

    private async Task LoadItemsAsync()
    {
        try
        {
            IReadOnlyList<PurchasingItemOption> items = await _service.GetItemsAsync();
            if (IsDisposed)
            {
                return;
            }

            var choices = items
                .Select(i => new RequisitionFormDialog.ItemChoice(i.Id, $"{i.Name} · {i.ItemCode} ({i.UnitName})"))
                .ToList();

            ((DataGridViewComboBoxColumn)_lines.Columns["Item"]!).DataSource = choices;
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not load items. Try again.", error: true);
        }
    }

    private async Task SubmitAsync()
    {
        var lines = new List<(Guid ItemId, decimal Qty)>();

        foreach (DataGridViewRow row in _lines.Rows)
        {
            if (row.IsNewRow)
            {
                continue;
            }

            if (row.Cells["Item"].Value is not Guid itemId)
            {
                PurchasingUi.Show(_message, "Choose an item for every line.", error: true);
                return;
            }

            if (!PurchasingUi.TryDecimal(row.Cells["Qty"].Value, out decimal qty) || qty <= 0)
            {
                PurchasingUi.Show(_message, "Each quantity must be greater than zero.", error: true);
                return;
            }

            lines.Add((itemId, qty));
        }

        _submit.Enabled = false;
        try
        {
            RestockSubmitResult result = await _service.SubmitRestockFormAsync(lines);
            ResultMessage = result.Note is null
                ? $"Restock Form {result.Code} submitted. {result.DraftOrdersCreated} draft order(s) created."
                : $"Restock Form {result.Code} submitted. {result.Note}";
            DialogResult = DialogResult.OK;
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
            _submit.Enabled = true;
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not submit the Restock Form. Try again.", error: true);
            _submit.Enabled = true;
        }
    }
}

/// <summary>Add a supplier or edit one. Name must be unique. Email is optional but must look valid.</summary>
public sealed class SupplierEditorDialog : Form
{
    private readonly PurchasingService _service;
    private readonly SupplierRow? _supplier;
    private readonly TextBox _name = new() { Dock = DockStyle.Fill, MaxLength = 120 };
    private readonly TextBox _person = new() { Dock = DockStyle.Fill, MaxLength = 120 };
    private readonly TextBox _phone = new() { Dock = DockStyle.Fill, MaxLength = 40 };
    private readonly TextBox _email = new() { Dock = DockStyle.Fill, MaxLength = 200 };
    private readonly CheckBox _active = new() { Text = "Active (offered for orders)", AutoSize = true };
    private readonly Label _message = PurchasingUi.Message();
    private readonly Button _save = PurchasingUi.Button("Save", primary: true);

    public SupplierEditorDialog(PurchasingService service, SupplierRow? supplier)
    {
        _service = service;
        _supplier = supplier;

        Text = supplier is null ? "New Supplier" : "Edit Supplier";
        ClientSize = new Size(480, 360);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Theme.White;

        if (supplier is not null)
        {
            _name.Text = supplier.Name;
            _person.Text = supplier.ContactPerson ?? string.Empty;
            _phone.Text = supplier.PhoneNumber ?? string.Empty;
            _email.Text = supplier.Email ?? string.Empty;
            _active.Checked = supplier.Active;
        }
        else
        {
            _active.Checked = true;
            _active.Enabled = false;
        }

        TableLayoutPanel layout = new() { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7, Padding = new Padding(22, 18, 22, 16) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 6; i++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        layout.Controls.Add(PurchasingUi.Caption("Name *"), 0, 0);
        layout.Controls.Add(_name, 1, 0);
        layout.Controls.Add(PurchasingUi.Caption("Contact person"), 0, 1);
        layout.Controls.Add(_person, 1, 1);
        layout.Controls.Add(PurchasingUi.Caption("Phone"), 0, 2);
        layout.Controls.Add(_phone, 1, 2);
        layout.Controls.Add(PurchasingUi.Caption("Email (for orders)"), 0, 3);
        layout.Controls.Add(_email, 1, 3);
        layout.Controls.Add(PurchasingUi.Caption("Status"), 0, 4);
        layout.Controls.Add(_active, 1, 4);
        layout.Controls.Add(_message, 0, 5);
        layout.SetColumnSpan(_message, 2);

        FlowLayoutPanel buttons = new() { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        Button cancel = PurchasingUi.Button("Cancel", primary: false);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_save);
        layout.Controls.Add(buttons, 0, 6);
        layout.SetColumnSpan(buttons, 2);

        Controls.Add(layout);
        _save.Click += async (_, _) => await SaveAsync();
    }

    private async Task SaveAsync()
    {
        _save.Enabled = false;
        try
        {
            if (_supplier is null)
            {
                await _service.CreateSupplierAsync(_name.Text, _person.Text, _phone.Text, _email.Text);
            }
            else
            {
                await _service.UpdateSupplierAsync(_supplier.Id, _name.Text, _person.Text, _phone.Text, _email.Text, _active.Checked);
            }

            DialogResult = DialogResult.OK;
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
            _save.Enabled = true;
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not save the supplier. Try again.", error: true);
            _save.Enabled = true;
        }
    }
}

/// <summary>Supplier prices: the current offers, with Set Price and Stop Offer.</summary>
public sealed class SupplierPricesDialog : Form
{
    private readonly PurchasingService _service;
    private readonly Guid _supplierId;
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = Theme.White, MultiSelect = false };
    private readonly Label _message = PurchasingUi.Message();
    private readonly Button _setPrice = PurchasingUi.Button("Set Price", primary: true);
    private readonly Button _stop = PurchasingUi.Button("Stop Offer", primary: false);

    /// <summary>True after any change, so the caller can refresh.</summary>
    public bool Changed { get; private set; }

    public SupplierPricesDialog(PurchasingService service, Guid supplierId, string supplierName)
    {
        _service = service;
        _supplierId = supplierId;

        Text = "Supplier Prices · " + supplierName;
        ClientSize = new Size(780, 460);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Theme.White;

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Item", HeaderText = "Item", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Unit", HeaderText = "Unit", Width = 70 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Price", HeaderText = "Price", Width = 110 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Since", HeaderText = "Since", Width = 110 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ItemId", Visible = false });

        TableLayoutPanel layout = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(22, 18, 22, 16) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(new Label
        {
            AutoSize = true,
            Font = Theme.Body(9.5f),
            ForeColor = Theme.Muted,
            MaximumSize = new Size(730, 0),
            Text = "Only items this supplier is currently offering appear here. Stopping an offer keeps past prices and orders.",
        }, 0, 0);
        layout.Controls.Add(_grid, 0, 1);
        layout.Controls.Add(_message, 0, 2);

        FlowLayoutPanel buttons = new() { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        Button close = PurchasingUi.Button("Close", primary: false);
        close.Click += (_, _) => DialogResult = DialogResult.OK;
        buttons.Controls.Add(close);
        buttons.Controls.Add(_stop);
        buttons.Controls.Add(_setPrice);
        layout.Controls.Add(buttons, 0, 3);

        Controls.Add(layout);

        _setPrice.Click += async (_, _) => await OpenSetPriceAsync();
        _stop.Click += async (_, _) => await StopAsync();
        Shown += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            IReadOnlyList<SupplierOfferRow> offers = await _service.GetSupplierOffersAsync(_supplierId);
            if (IsDisposed)
            {
                return;
            }

            _grid.Rows.Clear();
            foreach (SupplierOfferRow o in offers)
            {
                _grid.Rows.Add(o.ItemName + "  ·  " + o.ItemCode, o.UnitName, ViewText.Money(o.Price), o.EffectiveFrom.ToString("MMM d, yyyy", CultureInfo.InvariantCulture), o.ItemId.ToString());
            }

            PurchasingUi.Show(_message, offers.Count == 0 ? "No current prices for this supplier." : string.Empty, error: false);
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not load prices. Try again.", error: true);
        }
    }

    private async Task OpenSetPriceAsync()
    {
        using SetSupplierPriceDialog dialog = new(_service, _supplierId);
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            Changed = true;
            await LoadAsync();
        }
    }

    private async Task StopAsync()
    {
        if (_grid.CurrentRow is not { } row || row.Cells["ItemId"].Value is not string text || !Guid.TryParse(text, out Guid itemId))
        {
            PurchasingUi.Show(_message, "Choose an item to stop.", error: true);
            return;
        }

        using ConfirmActionForm confirm = new(
            "Stop Offer",
            "Stop offering this item? The supplier will no longer be scored or used in new drafts from yesterday. Past orders and prices are kept.",
            "Stop Offer",
            danger: true);

        if (confirm.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            await _service.StopSupplierItemAsync(_supplierId, itemId);
            Changed = true;
            await LoadAsync();
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not stop the offer. Try again.", error: true);
        }
    }
}

/// <summary>Set today's price for one item for this supplier.</summary>
public sealed class SetSupplierPriceDialog : Form
{
    private readonly PurchasingService _service;
    private readonly Guid _supplierId;
    private readonly ComboBox _item = new() { DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(RequisitionFormDialog.ItemChoice.Label), Dock = DockStyle.Fill };
    // Text box, not NumericUpDown (which always shows 2 decimals). Zero shows as 0; decimals are still typed.
    private readonly TextBox _price = new() { PlaceholderText = "0", Width = 180 };
    private readonly Label _message = PurchasingUi.Message();
    private readonly Button _save = PurchasingUi.Button("Save Price", primary: true);

    public SetSupplierPriceDialog(PurchasingService service, Guid supplierId)
    {
        _service = service;
        _supplierId = supplierId;

        Text = "Set Price";
        ClientSize = new Size(480, 240);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Theme.White;

        TableLayoutPanel layout = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(22, 18, 22, 16) };
        for (int i = 0; i < 5; i++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        layout.Controls.Add(PurchasingUi.Caption("Item"), 0, 0);
        layout.Controls.Add(_item, 0, 1);
        layout.Controls.Add(PurchasingUi.Caption("Price per base unit (PHP)"), 0, 2);
        layout.Controls.Add(_price, 0, 3);
        layout.Controls.Add(_message, 0, 4);

        FlowLayoutPanel buttons = new() { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        Button cancel = PurchasingUi.Button("Cancel", primary: false);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_save);
        layout.Controls.Add(buttons, 0, 5);

        Controls.Add(layout);

        _save.Click += async (_, _) => await SaveAsync();
        Shown += async (_, _) => await LoadItemsAsync();
    }

    private async Task LoadItemsAsync()
    {
        try
        {
            IReadOnlyList<PurchasingItemOption> items = await _service.GetItemsAsync();
            if (IsDisposed)
            {
                return;
            }

            _item.DataSource = items
                .Select(i => new RequisitionFormDialog.ItemChoice(i.Id, $"{i.Name} · {i.ItemCode} ({i.UnitName})"))
                .ToList();
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not load items. Try again.", error: true);
        }
    }

    private async Task SaveAsync()
    {
        if (_item.SelectedItem is not RequisitionFormDialog.ItemChoice choice)
        {
            PurchasingUi.Show(_message, "Choose an item.", error: true);
            return;
        }

        _save.Enabled = false;
        try
        {
            if (!PurchasingUi.TryDecimal(_price.Text.Trim(), out decimal price) || price <= 0)
            {
                _save.Enabled = true;
                PurchasingUi.Show(_message, "Enter a price greater than zero.", error: true);
                return;
            }

            await _service.SetSupplierPriceAsync(_supplierId, choice.Id, price);
            DialogResult = DialogResult.OK;
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
            _save.Enabled = true;
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not save the price. Try again.", error: true);
            _save.Enabled = true;
        }
    }
}

/// <summary>An order's header, lines, events, and changes, with the actions Finance and Procurement may take.</summary>
public sealed class PurchaseOrderDetailDialog : Form
{
    private readonly PurchasingService _service;
    private readonly Guid _poId;
    private readonly bool _canIssue;
    private readonly Label _summary = new() { AutoSize = true, Font = Theme.Body(9.5f), ForeColor = Theme.Ink };
    private readonly PagedGrid _lines = new() { Dock = DockStyle.Fill };
    private readonly PagedGrid _events = new() { Dock = DockStyle.Fill };
    private readonly Label _message = PurchasingUi.Message();
    private readonly Button _confirm = PurchasingUi.Button("Record Supplier Confirmation", primary: true);
    private readonly Button _cancelOrder = PurchasingUi.Button("Request Cancellation", primary: false);
    private readonly Button _changeDetails = PurchasingUi.Button("Request Detail Change", primary: false);
    private readonly Button _requestAmendment = PurchasingUi.Button("Request Amendment", primary: false);
    private readonly Button _applyAmendment = PurchasingUi.Button("Apply Amendment", primary: true);
    private string _status = string.Empty;
    private PurchaseOrderDetail? _detail;
    private Guid? _pendingAmendmentId;

    /// <summary>True after a change, so the caller can refresh.</summary>
    public bool Changed { get; private set; }

    public PurchaseOrderDetailDialog(PurchasingService service, Guid poId, bool canIssue)
    {
        _service = service;
        _poId = poId;
        _canIssue = canIssue;

        Text = "Purchase Order";
        ClientSize = new Size(960, 680);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimumSize = new Size(820, 560);
        BackColor = Theme.Cream;

        _lines.MarkTwoLineColumn("ITEM / CODE");
        _events.MarkTwoLineColumn("EVENT / BY");

        TableLayoutPanel layout = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(22, 18, 22, 16) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(_summary, 0, 0);
        layout.Controls.Add(PurchasingUi.Caption("Lines"), 0, 1);
        layout.Controls.Add(_lines, 0, 2);
        layout.Controls.Add(PurchasingUi.Caption("History"), 0, 3);
        layout.Controls.Add(_events, 0, 4);
        layout.Controls.Add(_message, 0, 5);

        FlowLayoutPanel buttons = new() { FlowDirection = FlowDirection.LeftToRight, Dock = DockStyle.Fill, AutoSize = true };
        Button close = PurchasingUi.Button("Close", primary: false);
        close.Click += (_, _) => DialogResult = DialogResult.OK;
        foreach (Button footerButton in new[] { _confirm, _cancelOrder, _changeDetails, _requestAmendment, _applyAmendment, close })
        {
            footerButton.AutoSize = true;
            footerButton.MinimumSize = new Size(0, 38);
            footerButton.Padding = new Padding(14, 0, 14, 0);
        }

        buttons.Controls.Add(_confirm);
        buttons.Controls.Add(_cancelOrder);
        buttons.Controls.Add(_changeDetails);
        buttons.Controls.Add(_requestAmendment);
        buttons.Controls.Add(_applyAmendment);
        buttons.Controls.Add(close);
        layout.Controls.Add(buttons, 0, 5);

        Controls.Add(layout);

        _confirm.Click += async (_, _) => await ConfirmAsync();
        _cancelOrder.Click += async (_, _) => await RequestChangeAsync("cancellation");
        _changeDetails.Click += async (_, _) => await RequestChangeAsync("details");
        _requestAmendment.Click += async (_, _) => await RequestChangeAsync("amendment");
        _applyAmendment.Click += async (_, _) => await ApplyAmendmentAsync();
        Shown += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            PurchaseOrderDetail? d = await _service.GetOrderDetailAsync(_poId);
            if (IsDisposed)
            {
                return;
            }

            if (d is null)
            {
                PurchasingUi.Show(_message, "Purchase order not found.", error: true);
                return;
            }

            _status = d.Status;
            _detail = d;
            _pendingAmendmentId = d.Changes.FirstOrDefault(c => c.Type == "amendment" && c.Decision == "approved" && !c.Applied)?.Id;
            _summary.Text = $"{d.Code}   ·   Supplier: {d.Supplier}   ·   Status: {d.Status}   ·   Expected: {(d.ExpectedAt is { } expectedAt ? expectedAt.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : "not set")}"
                + $"\nDeliver to: {d.DeliveryLocation ?? "—"}" + (string.IsNullOrWhiteSpace(d.DeliveryNotes) ? string.Empty : $"   ·   Notes: {d.DeliveryNotes}");

            DataTable lines = new();
            foreach (string c in new[] { "ITEM / CODE", "QUANTITY", "UNIT PRICE", "STATUS" })
            {
                lines.Columns.Add(c);
            }

            foreach (OrderLineRow l in d.Lines)
            {
                lines.Rows.Add($"{l.ItemName}\n{l.ItemCode}", $"{l.Qty.ToString("#,##0.####", CultureInfo.InvariantCulture)} {l.UnitName}", ViewText.Money(l.Price), l.Status);
            }

            _lines.SetData(lines);

            DataTable events = new();
            foreach (string c in new[] { "EVENT / BY", "WHEN", "DETAIL" })
            {
                events.Columns.Add(c);
            }

            foreach (OrderEventRow e in d.Events)
            {
                events.Rows.Add($"{e.Event}\n{e.Who}", e.At.ToOffset(TimeSpan.FromHours(8)).ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture), e.Detail ?? string.Empty);
            }

            _events.SetData(events);

            bool isIssued = d.Status == "issued";
            bool isConfirmedOrIssued = d.Status is "issued" or "supplier_confirmed";
            bool isLive = d.Status is "issued" or "supplier_confirmed" or "partially_delivered";

            _confirm.Visible = _canIssue && isIssued;
            _cancelOrder.Visible = _canIssue && isConfirmedOrIssued;
            _changeDetails.Visible = _canIssue && isLive;
            _requestAmendment.Visible = _canIssue && isLive;
            _applyAmendment.Visible = _canIssue && _pendingAmendmentId is not null && d.Status is "issued" or "supplier_confirmed";
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not load this order. Try again.", error: true);
        }
    }

    private async Task ApplyAmendmentAsync()
    {
        if (_detail is null || _pendingAmendmentId is not { } requestId)
        {
            return;
        }

        using ApplyAmendmentDialog dialog = new(_service, requestId, _detail.Lines);
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            Changed = true;
            PurchasingUi.Show(_message, "Amendment applied to the order lines.", error: false);
            await LoadAsync();
        }
    }

    private async Task ConfirmAsync()
    {
        await RunAsync(() => _service.RecordSupplierConfirmationAsync(_poId), "Supplier confirmation recorded.");
    }

    private async Task RequestChangeAsync(string type)
    {
        using RequestChangeDialog dialog = new(_service, _poId, type);
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            Changed = true;
            PurchasingUi.Show(_message, "Change request sent to the Finance Manager.", error: false);
            await LoadAsync();
        }
    }

    private async Task RunAsync(Func<Task> action, string success)
    {
        try
        {
            await action();
            Changed = true;
            PurchasingUi.Show(_message, success, error: false);
            await LoadAsync();
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Something went wrong. Try again.", error: true);
        }
    }
}

/// <summary>Ask Finance to cancel an order or change its expected date, location, or notes.</summary>
public sealed class RequestChangeDialog : Form
{
    private readonly PurchasingService _service;
    private readonly Guid _poId;
    private readonly string _type;
    private readonly TextBox _reason = new() { Dock = DockStyle.Fill, Multiline = true, MaxLength = 500, Height = 70 };
    private readonly CheckBox _useDate = new() { Text = "Change expected date", AutoSize = true };
    private readonly DateTimePicker _date = new() { Format = DateTimePickerFormat.Long, Width = 300, Enabled = false };
    private readonly TextBox _location = new() { Dock = DockStyle.Fill, MaxLength = 120 };
    private readonly TextBox _notes = new() { Dock = DockStyle.Fill, MaxLength = 300, Multiline = true, Height = 56 };
    private readonly Label _message = PurchasingUi.Message();
    private readonly Button _send = PurchasingUi.Button("Send to Finance", primary: true);

    public RequestChangeDialog(PurchasingService service, Guid poId, string type)
    {
        _service = service;
        _poId = poId;
        _type = type;

        Text = type switch
        {
            "cancellation" => "Request Cancellation",
            "amendment" => "Request Amendment",
            _ => "Request Detail Change",
        };
        ClientSize = new Size(560, type == "details" ? 470 : 280);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Theme.White;

        _useDate.CheckedChanged += (_, _) => _date.Enabled = _useDate.Checked;

        TableLayoutPanel layout = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 11, Padding = new Padding(22, 18, 22, 16) };
        for (int i = 0; i < 11; i++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        layout.Controls.Add(PurchasingUi.Caption("Reason *"), 0, 0);
        layout.Controls.Add(_reason, 0, 1);

        layout.Controls.Add(PurchasingUi.Caption(type switch
        {
            "cancellation" => "The order is cancelled only when Finance approves.",
            "amendment" => "Finance approves first. Then the new quantities and prices are set on the order.",
            _ => "Change at least one of the fields below.",
        }), 0, 2);

        if (type == "details")
        {
            layout.Controls.Add(_useDate, 0, 3);
            layout.Controls.Add(_date, 0, 4);
            layout.Controls.Add(PurchasingUi.Caption("Deliver to"), 0, 5);
            layout.Controls.Add(_location, 0, 6);
            layout.Controls.Add(PurchasingUi.Caption("Notes"), 0, 7);
            layout.Controls.Add(_notes, 0, 8);
        }

        FlowLayoutPanel buttons = new() { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true };
        Button cancel = PurchasingUi.Button("Cancel", primary: false);
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_send);
        layout.Controls.Add(buttons, 0, layout.RowCount - 1);
        layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_message, 0, layout.RowCount - 1);

        Controls.Add(layout);
        _send.Click += async (_, _) => await SendAsync();
    }

    private async Task SendAsync()
    {
        DateOnly? expected = _type == "details" && _useDate.Checked ? DateOnly.FromDateTime(_date.Value) : null;
        string? location = _type == "details" ? _location.Text : null;
        string? notes = _type == "details" ? _notes.Text : null;

        _send.Enabled = false;
        try
        {
            await _service.RequestChangeAsync(_poId, _type, _reason.Text, expected, location, notes);
            DialogResult = DialogResult.OK;
        }
        catch (ServiceException ex)
        {
            PurchasingUi.Show(_message, ex.Message, error: true);
            _send.Enabled = true;
        }
        catch (Exception)
        {
            PurchasingUi.Show(_message, "Could not send the request. Try again.", error: true);
            _send.Enabled = true;
        }
    }
}
