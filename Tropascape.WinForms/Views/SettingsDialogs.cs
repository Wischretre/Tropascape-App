using System.Data;
using System.Drawing;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Shared dialog shell for the Settings popups. A subclass adds its rows, then calls Finish(). Save runs SaveAsync;
/// the dialog closes only when it succeeds, and any service message is shown in the dialog.
/// </summary>
public abstract class SettingsDialogBase : Form
{
    private readonly TableLayoutPanel _grid = DeliveryUi.NewGrid();
    private readonly Label _error = DeliveryUi.MakeLabel(string.Empty);
    private readonly Button _save;
    private readonly Button _cancel;

    protected SettingsDialogBase(string title, int width, int height, string saveText)
    {
        DeliveryUi.StyleDialog(this, title, width, height, resizable: false);

        _error.ForeColor = Theme.Danger;
        _error.Name = "SettingsDialogError";
        _save = DeliveryUi.MakeButton(saveText, primary: true, (_, _) => SaveClicked());
        _save.Name = "SettingsSaveButton";
        _cancel = DeliveryUi.MakeButton("Cancel", primary: false, (_, _) => DialogResult = DialogResult.Cancel);
    }

    /// <summary>The grid that rows are added to before Finish() is called.</summary>
    protected TableLayoutPanel Body => _grid;

    protected Button SaveButton => _save;

    /// <summary>Saves the dialog's content. Throws ServiceException with a message the user can read.</summary>
    protected abstract Task SaveAsync();

    /// <summary>Adds the error line and buttons, then shows the form. Call after the subclass has added its rows.</summary>
    protected void Finish()
    {
        DeliveryUi.AddFull(_grid, _error);
        DeliveryUi.AddFull(_grid, DeliveryUi.ButtonBar(_save, _cancel));
        Controls.Add(_grid);
        AcceptButton = _save;
        CancelButton = _cancel;
    }

    protected void ShowError(string text)
    {
        _error.Text = text;
    }

    protected static TextBox PasswordBox()
    {
        return new TextBox
        {
            UseSystemPasswordChar = true,
            MaxLength = 256,
            Width = 340,
            Font = Theme.Body(9.5f),
            Margin = new Padding(0, 0, 0, 6),
        };
    }

    private async void SaveClicked()
    {
        _save.Enabled = false;
        ShowError(string.Empty);

        try
        {
            await SaveAsync();
            if (!IsDisposed)
            {
                DialogResult = DialogResult.OK;
            }
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            ShowError(ex.Message);
            _save.Enabled = true;
        }
        catch (Exception) when (!IsDisposed)
        {
            ShowError("Something went wrong. Try again.");
            _save.Enabled = true;
        }
    }
}

/// <summary>
/// Create Account (web CreateAccountForm.js). The CEO types the first password; the server creates the login with it.
/// The roles come from the active role list; the service also checks the manage_roles permission for them.
/// </summary>
public sealed class CreateEmployeeDialog : SettingsDialogBase
{
    private readonly SettingsService _service;
    private readonly TextBox _name = DeliveryUi.MakeText();
    private readonly TextBox _email = DeliveryUi.MakeText();
    private readonly TextBox _password = PasswordBox();
    private readonly TextBox _confirm = PasswordBox();
    private readonly List<(string Code, CheckBox Box)> _roles = new();

    public CreateEmployeeDialog(SettingsService service, IReadOnlyList<RoleOption> roles)
        : base("Create Account", 680, 940, "Create Account")
    {
        _service = service;

        Body.Padding = new Padding(28, 20, 28, 12);
        DeliveryUi.AddFull(Body, new Label
        {
            Text = "Create Account",
            AutoSize = true,
            ForeColor = Theme.Ink,
            Font = Theme.Body(18f, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 8),
        });
        AddField(Body, "Full name *", _name);
        AddField(Body, "Email *", _email);
        AddField(Body, "Initial password *", _password);
        AddField(Body, "Confirm password *", _confirm);

        FlowLayoutPanel roleList = new()
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 6),
        };

        foreach (RoleOption role in roles)
        {
            var box = new CheckBox { Text = role.Name, AutoSize = true, Font = Theme.Body(9.5f) };
            _roles.Add((role.Code, box));
            roleList.Controls.Add(box);
        }

        AddField(Body, "Roles *", roleList);
        DeliveryUi.AddFull(Body, DeliveryUi.MakeLabel("Share the password with the employee in person. No email is sent.", muted: true));
        Finish();
    }

    /// <summary>Bold caption above a full-width field, as in the Inventory and Purchasing popups.</summary>
    private static void AddField(TableLayoutPanel grid, string caption, Control field)
    {
        DeliveryUi.AddFull(grid, new Label
        {
            Text = caption,
            AutoSize = true,
            ForeColor = Theme.Ink,
            Font = Theme.Body(10.5f, FontStyle.Bold),
            Margin = new Padding(0, 14, 0, 6),
        });
        DeliveryUi.AddFull(grid, field is TextBox box ? new InputFrame(box) { Width = 380 } : field);
    }

    /// <summary>Message for the Settings screen after a successful create.</summary>
    public string ResultMessage { get; private set; } = "Account created.";

    protected override async Task SaveAsync()
    {
        List<string> codes = _roles.Where(r => r.Box.Checked).Select(r => r.Code).ToList();

        string email = _email.Text.Trim();
        await _service.CreateEmployeeAsync(_name.Text, email, _password.Text, _confirm.Text, codes);
        ResultMessage = $"Account created for {email}. Share the password with the employee in person.";
    }
}

/// <summary>Chooses the roles of one employee (web Edit Roles). At least one role is required.</summary>
public sealed class EditRolesDialog : SettingsDialogBase
{
    private readonly SettingsService _service;
    private readonly EmployeeRow _employee;
    private readonly List<(string Code, CheckBox Box)> _roles = new();

    public EditRolesDialog(SettingsService service, EmployeeRow employee, IReadOnlyList<RoleOption> roles)
        : base("Edit Roles", 480, 440, "Save Roles")
    {
        _service = service;
        _employee = employee;

        FlowLayoutPanel list = new()
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
        };

        foreach (RoleOption role in roles)
        {
            var box = new CheckBox
            {
                Text = role.Name,
                AutoSize = true,
                Checked = employee.RoleCodes.Contains(role.Code),
                Font = Theme.Body(9.5f),
            };
            _roles.Add((role.Code, box));
            list.Controls.Add(box);
        }

        DeliveryUi.AddRow(Body, "Employee", DeliveryUi.MakeLabel(employee.FullName));
        DeliveryUi.AddRow(Body, "Roles", list);
        DeliveryUi.AddFull(Body, DeliveryUi.MakeLabel("Roles not chosen are revoked. Their history is kept.", muted: true));
        Finish();
    }

    protected override Task SaveAsync()
    {
        List<string> codes = _roles.Where(r => r.Box.Checked).Select(r => r.Code).ToList();
        return _service.SetEmployeeRolesAsync(_employee.Id, codes);
    }
}

/// <summary>Change Password for another employee (web Change Password popup). Tell the employee the new password in person.</summary>
public sealed class EmployeePasswordDialog : SettingsDialogBase
{
    private readonly SettingsService _service;
    private readonly EmployeeRow _employee;
    private readonly TextBox _password = PasswordBox();
    private readonly TextBox _confirm = PasswordBox();

    public EmployeePasswordDialog(SettingsService service, EmployeeRow employee)
        : base("Change Password", 460, 300, "Save Password")
    {
        _service = service;
        _employee = employee;

        DeliveryUi.AddRow(Body, "Employee", DeliveryUi.MakeLabel(employee.FullName));
        DeliveryUi.AddRow(Body, "New password", _password);
        DeliveryUi.AddRow(Body, "Confirm new password", _confirm);
        DeliveryUi.AddFull(Body, DeliveryUi.MakeLabel("At least 8 characters. Tell the employee the new password in person.", muted: true));
        Finish();
    }

    protected override Task SaveAsync()
    {
        return _service.ResetEmployeePasswordAsync(_employee.Id, _password.Text, _confirm.Text);
    }
}

/// <summary>
/// View All Employees (web AccountRoles.js openAllEmployees): search, a table of 5 employees per page,
/// row selection, and action buttons at the bottom left. Activate is only for inactive accounts, Deactivate only for
/// active ones, and Change Password and Deactivate are not offered for your own account.
/// </summary>
public sealed class AllEmployeesDialog : Form
{
    private const int PageSize = 5;
    private const string LoadError = "Could not load employees. Try again.";
    private const string ActionError = "Something went wrong. Try again.";

    private readonly SettingsService _service;
    private readonly IReadOnlyDictionary<string, bool> _permissions;
    private readonly Guid _me;
    private readonly IReadOnlyList<RoleOption> _roles;
    private readonly CancellationTokenSource _cancellation = new();
    private List<EmployeeRow> _employees = new();

    private readonly TextBox _search = new() { Width = 320, Font = Theme.Body(10f), PlaceholderText = "Search employee name..." };
    private readonly Label _notice = DeliveryUi.MakeLabel(string.Empty, muted: true);
    private readonly GridHost _grid = new() { Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel _actions = new()
    {
        AutoSize = true,
        WrapContents = false,
        FlowDirection = FlowDirection.LeftToRight,
        Dock = DockStyle.Left,
    };
    private readonly Button _editRoles;
    private readonly Button _changePassword;
    private readonly Button _activate;
    private readonly Button _deactivate;

    public AllEmployeesDialog(SettingsService service, IReadOnlyDictionary<string, bool> permissions, Guid me, IReadOnlyList<RoleOption> roles)
    {
        _service = service;
        _permissions = permissions;
        _me = me;
        _roles = roles;

        DeliveryUi.StyleDialog(this, "View All Employees", 840, 560, resizable: true);
        MinimumSize = new Size(700, 480);

        _editRoles = DeliveryUi.MakeButton("Edit Roles", primary: false, (_, _) => EditRolesClicked());
        _changePassword = DeliveryUi.MakeButton("Change Password", primary: false, (_, _) => ChangePasswordClicked());
        _activate = DeliveryUi.MakeButton("Activate", primary: false, (_, _) => SetActiveClicked(activate: true));
        _deactivate = DeliveryUi.MakeButton("Deactivate", primary: false, (_, _) => SetActiveClicked(activate: false));
        Button close = DeliveryUi.MakeButton("Close", primary: false, (_, _) => DialogResult = DialogResult.Cancel);

        _editRoles.Visible = Has(PermissionCodes.ManageRoles);
        _changePassword.Visible = Has(PermissionCodes.ManageAccounts);
        _activate.Visible = Has(PermissionCodes.ManageAccounts);
        _deactivate.Visible = Has(PermissionCodes.ManageAccounts);
        _actions.Controls.Add(_editRoles);
        _actions.Controls.Add(_changePassword);
        _actions.Controls.Add(_activate);
        _actions.Controls.Add(_deactivate);

        _grid.Grid.MarkStatusColumn("STATUS");
        _grid.Grid.HideColumn("AccountId");
        _grid.Grid.PageSize = PageSize;
        _grid.Grid.SelectionChanged += (_, _) => UpdateButtons();

        // The table's own bottom bar shows "Showing X–Y of Z" and the page buttons (5 per page, as on the web).
        _search.TextChanged += (_, _) => Render();

        Panel searchRow = new() { Dock = DockStyle.Top, Height = 44, BackColor = Theme.Cream, Padding = new Padding(0, 8, 0, 0) };
        _search.Dock = DockStyle.Left;
        searchRow.Controls.Add(_search);

        _notice.Dock = DockStyle.Top;
        _notice.Height = 22;

        Panel top = new() { Dock = DockStyle.Top, Height = 76, BackColor = Theme.Cream };
        top.Controls.Add(searchRow);
        top.Controls.Add(_notice);

        FlowLayoutPanel right = new()
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.White,
        };
        right.Controls.Add(close);

        Panel footer = new() { Dock = DockStyle.Bottom, Height = 60, BackColor = Theme.White, Padding = new Padding(0, 12, 0, 12) };
        footer.Controls.Add(_actions);
        footer.Controls.Add(right);

        Panel root = new() { Dock = DockStyle.Fill, BackColor = Theme.Cream, Padding = new Padding(20, 16, 20, 16) };
        root.Controls.Add(_grid);
        root.Controls.Add(footer);
        root.Controls.Add(top);
        Controls.Add(root);

        CancelButton = close;
        UpdateButtons();
        Shown += async (_, _) => await LoadAsync();
    }

    /// <summary>True when an action changed data, so the Settings screen should refresh.</summary>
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

    private async Task LoadAsync()
    {
        try
        {
            IReadOnlyList<EmployeeRow> rows = await _service.GetEmployeesAsync(_cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            _employees = rows.ToList();
            Render();
        }
        catch (OperationCanceledException)
        {
            // The dialog closed while loading.
        }
        catch (ServiceException ex) when (!IsDisposed)
        {
            ShowNotice(ex.Message, isError: true);
        }
        catch (Exception) when (!IsDisposed)
        {
            ShowNotice(LoadError, isError: true);
        }
    }

    private void Render()
    {
        string query = _search.Text.Trim();
        List<EmployeeRow> list = _employees
            .Where(e => query.Length == 0 || e.FullName.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();

        // The table filters and pages the list itself, so no second pager is drawn here.
        DataTable table = DeliveryUi.NewTable("EMPLOYEE", "STATUS", "ROLES", "AccountId");
        foreach (EmployeeRow e in list)
        {
            string name = e.FullName + (e.Id == _me ? " (you)" : string.Empty);
            string roles = string.IsNullOrWhiteSpace(e.RoleNames) ? "No roles" : e.RoleNames;
            table.Rows.Add(name, e.Active ? "Active" : "Inactive", roles, e.Id.ToString());
        }

        _grid.ShowRows(table, query.Length > 0 ? "No employees match this search." : "No employees yet.");

        UpdateButtons();
    }

    private EmployeeRow? SelectedEmployee()
    {
        DataRow? row = _grid.Grid.SelectedRow;
        if (row is null || !Guid.TryParse(row["AccountId"].ToString(), out Guid id))
        {
            return null;
        }

        return _employees.FirstOrDefault(e => e.Id == id);
    }

    private void UpdateButtons()
    {
        EmployeeRow? account = SelectedEmployee();
        bool isMe = account is not null && account.Id == _me;

        _editRoles.Enabled = account is not null;
        _changePassword.Enabled = account is not null && !isMe;
        _activate.Enabled = account is not null && !isMe && !account.Active;
        _deactivate.Enabled = account is not null && !isMe && account.Active;
    }

    private void ShowNotice(string text, bool isError)
    {
        _notice.Text = text;
        _notice.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    private async void EditRolesClicked()
    {
        EmployeeRow? account = SelectedEmployee();
        if (account is null)
        {
            return;
        }

        using EditRolesDialog dialog = new(_service, account, _roles);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        Changed = true;
        await LoadAsync();
        ShowNotice("Roles saved. Changes apply the next time the employee loads a page.", isError: false);
    }

    private void ChangePasswordClicked()
    {
        EmployeeRow? account = SelectedEmployee();
        if (account is null)
        {
            return;
        }

        using EmployeePasswordDialog dialog = new(_service, account);
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            Changed = true;
            ShowNotice("Password changed. Tell the employee the new password in person.", isError: false);
        }
    }

    private async void SetActiveClicked(bool activate)
    {
        EmployeeRow? account = SelectedEmployee();
        if (account is null)
        {
            return;
        }

        string question = activate
            ? $"Activate {account.FullName}? The employee can sign in and use their permissions again."
            : $"Deactivate {account.FullName}? The employee cannot sign in or use any permission until the account is activated again. Their history is kept.";

        using ConfirmActionForm confirm = new(
            activate ? "Activate Account" : "Deactivate Account",
            question,
            activate ? "Activate" : "Deactivate",
            danger: !activate);

        if (confirm.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            await _service.SetEmployeeActiveAsync(account.Id, activate, _cancellation.Token);
            Changed = true;
            await LoadAsync();
            ShowNotice(activate ? "Account activated." : "Account deactivated.", isError: false);
        }
        catch (OperationCanceledException)
        {
            // The dialog closed during the change.
        }
        catch (ServiceException ex)
        {
            ShowNotice(ex.Message, isError: true);
        }
        catch (Exception)
        {
            ShowNotice(ActionError, isError: true);
        }
    }
}
