using System.Data;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Restock Form page (web RepF.js, route #repf), opened from the Inventory header.
/// List pane: search, status filter (All Forms, Submitted, Completed), the forms table, and View Details.
/// Detail pane: the form's lines with Requested, Allocated, and Remaining, and Allocate for the selected line.
/// Add New Restock Form (submit_repf) and Allocate (issue_po) open their popups.
/// Difference from the web: the web's per-row Allocate button is one Allocate button below the table, acting on the selected line.
/// Back to Inventory raises <see cref="BackRequested"/>; from the detail pane, the back link returns to the list.
/// </summary>
public sealed class RestockFormView : UserControl
{
    private const string AllForms = "All Forms";
    private const string SubmittedOnly = "Submitted";
    private const string CompletedOnly = "Completed";
    private const string LoadError = "Could not load Restock Forms. Try again.";

    private readonly PurchasingService _purchasing;
    private readonly InventoryService _inventory;
    private readonly IReadOnlyDictionary<string, bool> _permissions;
    private readonly CancellationTokenSource _cancellation = new();

    private readonly Label _title = new();
    private readonly Label _notice = new();
    private readonly Button _add;
    private readonly Button _viewDetails;
    private readonly Button _allocate;
    private readonly TextBox _search = new();
    private readonly ComboBox _status = new();
    private readonly GridHost _forms = new();
    private readonly GridHost _lines = new();
    private readonly Label _summary = new();
    private readonly Panel _listPane = new();
    private readonly Panel _detailPane = new();

    private IReadOnlyList<RestockFormRow> _allForms = Array.Empty<RestockFormRow>();
    private RestockFormDetail? _detail;
    private bool _inDetail;

    /// <summary>Raised when the user clicks Back to Inventory on the list.</summary>
    public event EventHandler? BackRequested;

    public RestockFormView(PurchasingService purchasing, InventoryService inventory, IReadOnlyDictionary<string, bool> permissions)
    {
        _purchasing = purchasing;
        _inventory = inventory;
        _permissions = permissions;

        Name = "RestockFormView";
        Dock = DockStyle.Fill;
        BackColor = Theme.Cream;
        Font = Theme.Body();
        Padding = new Padding(28, 22, 28, 22);

        _forms.Grid.HideColumn("FormId");
        _forms.Grid.MarkStatusColumn("STATUS", FormPill);
        _forms.Grid.SelectionChanged += (_, _) => UpdateButtons();
        _forms.Grid.RowActivated += async (_, _) => await OpenSelectedAsync();

        _lines.Grid.MarkTwoLineColumn("ITEM");
        _lines.Grid.HideColumn("LineId");
        _lines.Grid.MarkStatusColumn("STATUS", LinePill);
        _lines.Grid.SelectionChanged += (_, _) => UpdateButtons();

        _search.Font = Theme.Body(Theme.TextSm);
        _search.PlaceholderText = "Search form code...";
        _search.TextChanged += (_, _) => ApplyFilters();

        _status.DropDownStyle = ComboBoxStyle.DropDownList;
        _status.Font = Theme.Body(Theme.TextSm);
        _status.Items.AddRange(new object[] { AllForms, SubmittedOnly, CompletedOnly });
        _status.SelectedIndex = 0;
        _status.SelectedIndexChanged += (_, _) => ApplyFilters();

        _title.Dock = DockStyle.Fill;
        _title.Font = Theme.Body(Theme.Text3xl, FontStyle.Bold);
        _title.ForeColor = Theme.Ink;
        _title.TextAlign = ContentAlignment.MiddleLeft;
        _title.BackColor = Theme.Cream;

        _notice.Name = "RestockNotice";
        _notice.Dock = DockStyle.Top;
        _notice.Height = 28;
        _notice.Font = Theme.Body(Theme.TextSm);
        _notice.ForeColor = Theme.Muted;
        _notice.TextAlign = ContentAlignment.MiddleLeft;

        _add = HeaderButton("Add New Restock Form", primary: true);
        _add.Click += async (_, _) => await OpenAddAsync();
        _add.Visible = Has(PermissionCodes.SubmitRepf);

        _viewDetails = FooterButton("View Details", primary: true);
        _viewDetails.Click += async (_, _) => await OpenSelectedAsync();

        _allocate = FooterButton("Allocate", primary: true);
        _allocate.Click += async (_, _) => await OpenAllocateAsync();
        _allocate.Visible = Has(PermissionCodes.IssuePo);

        _summary.Dock = DockStyle.Top;
        _summary.Height = 30;
        _summary.Font = Theme.Body(Theme.TextSm, FontStyle.Bold);
        _summary.ForeColor = Theme.Ink;
        _summary.TextAlign = ContentAlignment.MiddleLeft;

        BuildListPane();
        BuildDetailPane();

        Panel card = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(20, 16, 20, 0) };
        card.Controls.Add(_listPane);
        card.Controls.Add(_detailPane);

        Panel header = new() { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Cream };
        header.Controls.Add(_title);
        header.Controls.Add(_add);

        // Add order: card fills, then the notice, then the header at the top.
        Controls.Add(card);
        Controls.Add(_notice);
        Controls.Add(header);

        ShowList();
        Load += async (_, _) => await LoadListAsync();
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

    private bool Has(string code) => _permissions.TryGetValue(code, out bool granted) && granted;

    private void BuildListPane()
    {
        _listPane.Dock = DockStyle.Fill;
        _listPane.BackColor = Theme.White;

        FlowLayoutPanel filters = new()
        {
            Dock = DockStyle.Top,
            Height = 56,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.White,
            Padding = new Padding(0, 10, 0, 10),
        };
        filters.Controls.Add(new InputFrame(_search) { Width = 320 });
        _status.Width = 180;
        _status.Margin = new Padding(12, 0, 0, 0);
        filters.Controls.Add(_status);

        FlowLayoutPanel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 60,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.White,
            Padding = new Padding(0, 10, 0, 10),
        };
        footer.Controls.Add(_viewDetails);

        _forms.Dock = DockStyle.Fill;
        _listPane.Controls.Add(_forms);
        _listPane.Controls.Add(footer);
        _listPane.Controls.Add(filters);
    }

    private void BuildDetailPane()
    {
        _detailPane.Dock = DockStyle.Fill;
        _detailPane.BackColor = Theme.White;
        _detailPane.Visible = false;

        FlowLayoutPanel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 60,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.White,
            Padding = new Padding(0, 10, 0, 10),
        };
        footer.Controls.Add(_allocate);

        _lines.Dock = DockStyle.Fill;
        _detailPane.Controls.Add(_lines);
        _detailPane.Controls.Add(footer);
        _detailPane.Controls.Add(_summary);
    }

    private static Button HeaderButton(string text, bool primary)
    {
        Button button = new()
        {
            Text = text,
            Dock = DockStyle.Right,
            AutoSize = true,
            Height = 38,
            Padding = new Padding(16, 0, 16, 0),
            Margin = new Padding(10, 0, 0, 0),
        };

        if (primary)
        {
            Theme.StylePrimary(button);
        }
        else
        {
            Theme.StyleSecondary(button);
        }

        Theme.Round(button, Theme.RadiusControl);
        return button;
    }

    private static Button FooterButton(string text, bool primary)
    {
        Button button = new()
        {
            Text = text,
            AutoSize = true,
            Height = 38,
            Padding = new Padding(16, 0, 16, 0),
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

        Theme.Round(button, Theme.RadiusControl);
        return button;
    }

    /// <summary>Web form badges: Submitted is sun at 20%, Completed is sage at 20%, anything else is gray.</summary>
    private static (Color Fore, Color Back) FormPill(string text) => text switch
    {
        "Submitted" => (Theme.Ink, Theme.Tint(Theme.Sun, 0.20f)),
        "Completed" => (Theme.Teal, Theme.Tint(Theme.Sage, 0.20f)),
        _ => (Theme.Muted, Theme.Border),
    };

    /// <summary>Web line badges: Waiting is sun at 20%, Allocated and Received are sage at 20%.</summary>
    private static (Color Fore, Color Back) LinePill(string text) => text switch
    {
        "Waiting" => (Theme.Ink, Theme.Tint(Theme.Sun, 0.20f)),
        "Allocated" or "Received" => (Theme.Teal, Theme.Tint(Theme.Sage, 0.20f)),
        _ => (Theme.Muted, Theme.Border),
    };

    private static string Humanize(string text)
    {
        return string.Join(" ", text.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }

    private static string LineLabel(string status) => status switch
    {
        "pending" => "Waiting",
        "allocated" => "Allocated",
        "received" => "Received",
        _ => Humanize(status),
    };

    private static string Quantity(decimal value, string unit) => $"{ViewText.Number(value)} {unit}";

    // ---------- list ----------

    private async Task LoadListAsync()
    {
        try
        {
            _allForms = await _purchasing.GetRestockFormsAsync(_cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            ApplyFilters();
        }
        catch (OperationCanceledException)
        {
            // The view was closed while loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            _forms.ShowMessage(ex.Message, isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            _forms.ShowMessage(LoadError, isError: true);
        }
    }

    /// <summary>Applies the form code search and the status filter (web renderList).</summary>
    private void ApplyFilters()
    {
        string query = _search.Text.Trim();
        string choice = _status.SelectedItem as string ?? AllForms;

        IEnumerable<RestockFormRow> rows = _allForms.Where(f =>
            (choice == AllForms
                || (choice == SubmittedOnly && f.Status == "submitted")
                || (choice == CompletedOnly && f.Status == "completed"))
            && (query.Length == 0 || f.Code.Contains(query, StringComparison.OrdinalIgnoreCase)));

        DataTable table = ViewText.NewTable("RESTOCK FORM", "SUBMITTED", "ITEMS", "STATUS", "FormId");
        foreach (RestockFormRow f in rows)
        {
            table.Rows.Add(
                f.Code,
                f.SubmittedAt is { } at ? ViewText.DateTimeText(at) : "Not recorded",
                f.LineCount == 1 ? "1 item" : $"{f.LineCount} items",
                Humanize(f.Status),
                f.Id.ToString());
        }

        _forms.ShowRows(table, _allForms.Count == 0
            ? "No Restock Forms yet."
            : "No Restock Forms match these filters.");
        UpdateButtons();
    }

    // ---------- detail ----------

    private async Task OpenSelectedAsync()
    {
        DataRow? row = _forms.Grid.SelectedRow;
        if (row is null || !Guid.TryParse(row["FormId"].ToString(), out Guid formId))
        {
            return;
        }

        await ShowDetailAsync(formId, notice: null);
    }

    /// <summary>Loads one form and shows its lines (web renderDetail).</summary>
    public async Task ShowDetailAsync(Guid formId, string? notice)
    {
        try
        {
            RestockFormDetail? detail = await _purchasing.GetRestockFormAsync(formId, _cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            if (detail is null)
            {
                SetNotice("This Restock Form was not found, or your role cannot see it.", isError: true);
                ShowList();
                return;
            }

            _detail = detail;
            _inDetail = true;
            _title.Text = detail.Code;
            _summary.Text = $"{detail.Code}   \u00b7   Status: {Humanize(detail.Status)}";

            DataTable table = ViewText.NewTable("ITEM", "REQUESTED", "ALLOCATED", "REMAINING", "STATUS", "LineId");
            foreach (RestockFormLineRow l in detail.Lines)
            {
                table.Rows.Add(
                    $"{l.ItemName}\n{l.ItemCode}",
                    Quantity(l.Requested, l.UnitName),
                    Quantity(l.Allocated, l.UnitName),
                    Quantity(l.Remaining, l.UnitName),
                    LineLabel(l.Status),
                    l.Id.ToString());
            }

            _lines.ShowRows(table, "This Restock Form has no lines.");

            _listPane.Visible = false;
            _detailPane.Visible = true;
            _add.Visible = false;

            SetNotice(notice ?? string.Empty, isError: false);
            UpdateButtons();
        }
        catch (OperationCanceledException)
        {
            // The view was closed while loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            SetNotice(ex.Message, isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            SetNotice(LoadError, isError: true);
        }
    }

    private void ShowList()
    {
        _inDetail = false;
        _detail = null;
        _title.Text = "Restock Form";
        _listPane.Visible = true;
        _detailPane.Visible = false;
        _add.Visible = Has(PermissionCodes.SubmitRepf);
        UpdateButtons();
    }

    /// <summary>
    /// The shared Back bar calls this. On the detail page it returns to the list; on the list it goes to Inventory.
    /// One Back control only, so the page has no duplicate.
    /// </summary>
    public void GoBack() => BackClicked();

    /// <summary>On the list, Back goes to Inventory. On the detail page, it returns to the list (web back link).</summary>
    private void BackClicked()
    {
        if (_inDetail)
        {
            SetNotice(string.Empty, isError: false);
            ShowList();
            return;
        }

        BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private RestockFormLineRow? SelectedLine()
    {
        DataRow? row = _lines.Grid.SelectedRow;
        if (_detail is null || row is null || !Guid.TryParse(row["LineId"].ToString(), out Guid id))
        {
            return null;
        }

        return _detail.Lines.FirstOrDefault(l => l.Id == id);
    }

    private void UpdateButtons()
    {
        _viewDetails.Enabled = _forms.Grid.SelectedRow is not null;

        bool canAllocate = Has(PermissionCodes.IssuePo) && _detail is not null && _detail.Status != "completed";
        _allocate.Visible = _inDetail && canAllocate;
        _allocate.Enabled = SelectedLine() is { Remaining: > 0 };
    }

    private void SetNotice(string text, bool isError)
    {
        _notice.Text = text;
        _notice.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    // ---------- popups ----------

    /// <summary>Add New Restock Form (web openNewForm). Submitting opens the new form's detail page.</summary>
    private async Task OpenAddAsync()
    {
        try
        {
            IReadOnlyList<PurchasingItemOption> items = await _purchasing.GetItemsAsync(_cancellation.Token);
            IReadOnlyList<StockItemRow> stock = await _inventory.GetItemsAsync(InventoryListFilter.Active, _cancellation.Token);
            HashSet<Guid> suggested = stock
                .Where(s => s.Level is StockLevel.LowStock or StockLevel.OutOfStock)
                .Select(s => s.ItemId)
                .ToHashSet();

            using AddRestockFormPopup dialog = new(_purchasing, items, suggested);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.Result is { } result)
            {
                await ShowDetailAsync(result.FormId, dialog.ResultMessage);
            }
        }
        catch (OperationCanceledException)
        {
            // The view was closed while the popup was loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            SetNotice(ex.Message, isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            SetNotice(LoadError, isError: true);
        }
    }

    /// <summary>Allocate the selected line to an issued purchase order (web openAllocate).</summary>
    private async Task OpenAllocateAsync()
    {
        RestockFormLineRow? line = SelectedLine();
        if (line is null || _detail is null)
        {
            return;
        }

        try
        {
            IReadOnlyList<RestockPoLineOption> poLines = await _purchasing.GetOpenPoLinesForItemAsync(line.ItemId, _cancellation.Token);
            using AllocateRestockPopup dialog = new(_purchasing, line, poLines);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
            {
                await ShowDetailAsync(_detail.Id, dialog.ResultMessage);
            }
        }
        catch (OperationCanceledException)
        {
            // The view was closed while the popup was loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            SetNotice(ex.Message, isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            SetNotice(LoadError, isError: true);
        }
    }
}
