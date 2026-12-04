using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using Tropascape.Domain.Models;
using Tropascape.Services;
using Tropascape.WinForms.Components;

namespace Tropascape.WinForms.Views;

/// <summary>
/// Settings, laid out like the web page (Settings.js, AccountRoles.js, CreateAccountForm.js):
///   Title; a notice line; one rounded card holding the tabs and the active tab.
///   Tabs: My Profile (everyone) and Employee Roles (only with manage_accounts or manage_roles).
///   My Profile: a profile banner, Full name (editable) and Email (read only), and Save profile on the left;
///     Change Password (current, new, confirm, with show/hide) and Update password on the right.
///   Employee Roles: title with View All Employees and Create Account (manage_accounts); three summary tiles;
///     Recent Role Changes (latest 5) and Roles at a Glance (active holders per role).
///   View All Employees and Create Account open their own popups (SettingsDialogs.cs).
/// Tabs switch without database work; ReloadAsync loads everything. Services check the permission again on every call.
/// </summary>
public sealed class SettingsView : UserControl, IReloadableView
{
    private const string ProfileKey = "profile";
    private const string RolesKey = "roles";
    private const string LoadError = "Could not load settings. Try again.";
    private const string ActionError = "Something went wrong. Try again.";

    private readonly SettingsService _service;
    private readonly IReadOnlyDictionary<string, bool> _permissions;
    private readonly Guid _me;
    private readonly bool _canAccounts;
    private readonly bool _canRoles;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly List<string> _pageKeys = new();
    private readonly List<string> _tabNames = new();

    private MyProfile? _profile;
    private List<EmployeeRow> _employees = new();
    private List<RoleOption> _roles = new();

    private readonly Label _notice = DeliveryUi.MakeLabel(string.Empty, muted: true);
    private readonly TabStripBar _tabs = new() { Dock = DockStyle.Top };
    private readonly Panel _profilePane = new() { Dock = DockStyle.Fill, BackColor = Theme.White };
    private readonly Panel _rolesPane = new() { Dock = DockStyle.Fill, BackColor = Theme.White };

    // My Profile
    private readonly Label _initials = new();
    private readonly Label _profileName = new();
    private readonly Label _profileRole = new();
    private readonly Label _profileStatus = new();
    private readonly TextBox _nameBox = DeliveryUi.MakeText();
    private readonly TextBox _emailBox = DeliveryUi.MakeText();
    private readonly Label _profileMsg = DeliveryUi.MakeLabel(string.Empty, muted: true);
    private readonly Label _pwMsg = DeliveryUi.MakeLabel(string.Empty, muted: true);
    private TextBox _pwCurrent = new();
    private TextBox _pwNew = new();
    private TextBox _pwConfirm = new();
    private Button _saveProfile = null!;
    private Button _pwSubmit = null!;

    // Employee Roles
    private Button _openAll = null!;
    private Button _createAccount = null!;
    private KpiCard _totalKpi = new("Total Employees", "0", Icons.Requisition);
    private KpiCard _activeKpi = new("Active", "0", Icons.Check);
    private KpiCard _inactiveKpi = new("Inactive", "0", Icons.Ban);
    private FlowLayoutPanel _recentList = new();
    private FlowLayoutPanel _coverageList = new();

    public SettingsView(SettingsService service, IReadOnlyDictionary<string, bool> permissions)
    {
        _service = service;
        _permissions = permissions;
        _me = service.SignedInUserId();
        _canAccounts = Has(PermissionCodes.ManageAccounts);
        _canRoles = Has(PermissionCodes.ManageRoles);

        Dock = DockStyle.Fill;
        BackColor = Theme.Cream;
        AutoScaleMode = AutoScaleMode.None;

        _saveProfile = DeliveryUi.MakeButton("Save profile", primary: true, (_, _) => SaveProfileClicked());
        _pwSubmit = DeliveryUi.MakeButton("Update password", primary: true, (_, _) => UpdatePasswordClicked());
        _openAll = DeliveryUi.MakeButton("View All Employees", primary: false, (_, _) => OpenAllEmployees());
        _createAccount = DeliveryUi.MakeButton("Create Account", primary: true, (_, _) => CreateAccount());
        _createAccount.Visible = _canAccounts;
        _openAll.Visible = _canAccounts || _canRoles;

        BuildProfilePane();
        _pageKeys.Add(ProfileKey);
        _tabNames.Add("My Profile");

        if (_canAccounts || _canRoles)
        {
            BuildRolesPane();
            _pageKeys.Add(RolesKey);
            _tabNames.Add("Employee Roles");
        }

        _tabs.SetTabs(_tabNames.ToArray());
        _tabs.SelectionChanged += (_, _) => ShowSelectedPage();

        BuildLayout();
        ShowSelectedPage();
    }

    /// <summary>Loads the profile and, with permission, the employee roles. Called on first show, at sign-in preload, and after a write.</summary>
    public async Task ReloadAsync()
    {
        await LoadProfileAsync();

        if (_canAccounts || _canRoles)
        {
            await LoadRolesAsync();
        }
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

    // ---------- layout ----------

    private void BuildLayout()
    {
        Label title = new()
        {
            Dock = DockStyle.Fill,
            Text = "Settings",
            Font = Theme.Body(26f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.Cream,
        };

        Panel header = new() { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Cream };
        header.Controls.Add(title);

        // Card: tabs at the top, the active tab fills the rest
        Card card = new() { Dock = DockStyle.Fill, Radius = 12, Padding = Padding.Empty };
        Panel inner = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(20, 0, 20, 0) };
        inner.Controls.Add(_rolesPane);
        inner.Controls.Add(_profilePane);
        inner.Controls.Add(_tabs);
        card.Controls.Add(inner);

        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Theme.Cream,
            Padding = Padding.Empty,
        };

        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));   // 0 header
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // 1 notice
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 14));   // 2 gap
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // 3 card

        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(_notice, 0, 1);
        layout.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Cream }, 0, 2);
        layout.Controls.Add(card, 0, 3);

        Controls.Add(layout);
    }

    private void BuildProfilePane()
    {
        // Left card: banner (initials, name, role, status) above Full name, Email, and Save profile
        Card left = new() { Dock = DockStyle.Fill, Radius = 12, Padding = Padding.Empty, Margin = new Padding(0, 0, 10, 0) };
        Panel leftInner = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(4) };

        _emailBox.ReadOnly = true;
        TableLayoutPanel details = DeliveryUi.NewGrid();
        DeliveryUi.AddRow(details, "Full name", _nameBox);
        DeliveryUi.AddRow(details, "Email", _emailBox);
        DeliveryUi.AddFull(details, DeliveryUi.Inline(_saveProfile, _profileMsg));

        FlowLayoutPanel banner = new()
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.Sand,
            Padding = new Padding(20, 20, 20, 20),
        };

        _initials.Size = new Size(64, 64);
        _initials.BackColor = Theme.White;
        _initials.ForeColor = Theme.Clay;
        _initials.Font = Theme.Body(18f, FontStyle.Bold);
        _initials.TextAlign = ContentAlignment.MiddleCenter;
        _initials.Text = "--";
        using (GraphicsPath circle = new())
        {
            circle.AddEllipse(0, 0, _initials.Width, _initials.Height);
            _initials.Region = new Region(circle);
        }

        _profileName.AutoSize = true;
        _profileName.Font = Theme.Body(16f, FontStyle.Bold);
        _profileName.ForeColor = Theme.Ink;
        _profileName.BackColor = Theme.Sand;
        _profileName.Text = "Loading…";

        _profileRole.AutoSize = true;
        _profileRole.Font = Theme.Body(10f);
        _profileRole.ForeColor = Theme.Muted;
        _profileRole.BackColor = Theme.Sand;

        _profileStatus.AutoSize = true;
        _profileStatus.Font = Theme.Body(9.5f, FontStyle.Bold);
        _profileStatus.Padding = new Padding(10, 4, 10, 4);
        _profileStatus.BackColor = Theme.White;

        banner.Controls.Add(_initials);
        banner.Controls.Add(_profileName);
        banner.Controls.Add(_profileRole);
        banner.Controls.Add(_profileStatus);

        leftInner.Controls.Add(details);
        leftInner.Controls.Add(banner);
        left.Controls.Add(leftInner);

        // Right card: Change Password
        Card right = new() { Dock = DockStyle.Fill, Radius = 12, Padding = Padding.Empty, Margin = new Padding(10, 0, 0, 0) };
        Panel rightInner = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(4) };

        TableLayoutPanel password = DeliveryUi.NewGrid();
        DeliveryUi.AddFull(password, DeliveryUi.MakeHeading("Change Password"));
        DeliveryUi.AddRow(password, "Current password", PasswordRow(out _pwCurrent));
        DeliveryUi.AddRow(password, "New password", PasswordRow(out _pwNew));
        DeliveryUi.AddRow(password, "Confirm new password", PasswordRow(out _pwConfirm));
        DeliveryUi.AddFull(password, DeliveryUi.Inline(_pwSubmit, _pwMsg));

        rightInner.Controls.Add(password);
        right.Controls.Add(rightInner);

        TableLayoutPanel split = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.White,
            Padding = new Padding(0, 4, 0, 0),
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        split.Controls.Add(left, 0, 0);
        split.Controls.Add(right, 1, 0);

        _profilePane.Controls.Add(split);
    }

    /// <summary>A password box with a Show/Hide toggle. Returns the row; the box comes back through out.</summary>
    private static FlowLayoutPanel PasswordRow(out TextBox box)
    {
        TextBox field = new()
        {
            UseSystemPasswordChar = true,
            MaxLength = 256,
            Width = 300,
            Font = Theme.Body(9.5f),
            Margin = new Padding(0, 0, 6, 0),
        };

        Button toggle = DeliveryUi.MakeButton("Show", primary: false, (sender, _) =>
        {
            field.UseSystemPasswordChar = !field.UseSystemPasswordChar;
            if (sender is Button button)
            {
                button.Text = field.UseSystemPasswordChar ? "Show" : "Hide";
            }
        });

        box = field;
        return DeliveryUi.Inline(field, toggle);
    }

    private void BuildRolesPane()
    {
        // Header: title on the left, actions on the right
        Label title = new()
        {
            Text = "Employee Roles",
            AutoSize = true,
            Dock = DockStyle.Left,
            Font = Theme.Body(15f, FontStyle.Bold),
            ForeColor = Theme.Ink,
        };

        FlowLayoutPanel actions = DeliveryUi.Inline(_openAll, _createAccount);
        actions.Dock = DockStyle.Right;

        Panel header = new() { Dock = DockStyle.Top, Height = 56, BackColor = Theme.White, Padding = new Padding(0, 8, 0, 8) };
        header.Controls.Add(actions);
        header.Controls.Add(title);

        // Summary tiles (web: three sand cards)
        TableLayoutPanel summary = new()
        {
            Dock = DockStyle.Top,
            Height = 76,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Theme.White,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        for (int i = 0; i < 3; i++)
        {
            summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / 3));
        }

        summary.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        KpiCard[] kpis = { _totalKpi, _activeKpi, _inactiveKpi };
        for (int i = 0; i < kpis.Length; i++)
        {
            kpis[i].Dock = DockStyle.Fill;
            kpis[i].Margin = i < kpis.Length - 1 ? new Padding(0, 0, 16, 0) : new Padding(0);
            summary.Controls.Add(kpis[i], i, 0);
        }

        // Bottom: Recent Role Changes and Roles at a Glance
        TableLayoutPanel bottom = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.White,
            Margin = new Padding(0, 16, 0, 0),
            Padding = Padding.Empty,
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        Card recent = SectionCard("Recent Role Changes", "Latest 5", null, out _recentList);
        Card coverage = SectionCard("Roles at a Glance", string.Empty, "Active employees per role. A role with 0 has nobody assigned.", out _coverageList);
        coverage.Margin = new Padding(10, 0, 0, 0);
        recent.Margin = new Padding(0, 0, 10, 0);
        bottom.Controls.Add(recent, 0, 0);
        bottom.Controls.Add(coverage, 1, 0);

        Panel rolesBody = new() { Dock = DockStyle.Fill, BackColor = Theme.White };
        rolesBody.Controls.Add(bottom);
        rolesBody.Controls.Add(summary);

        _rolesPane.Controls.Add(rolesBody);
        _rolesPane.Controls.Add(header);
    }

    /// <summary>One summary tile: title and note on the left, the count on the right.</summary>
    private static Card Tile(string title, string note, out Label value)
    {
        Label count = new()
        {
            Dock = DockStyle.Right,
            AutoSize = false,
            Width = 90,
            Text = "0",
            TextAlign = ContentAlignment.MiddleRight,
            Font = Theme.Body(18f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            BackColor = Theme.Sand,
        };

        FlowLayoutPanel text = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.Sand,
        };
        text.Controls.Add(new Label { Text = title, AutoSize = true, Font = Theme.Body(10f, FontStyle.Bold), ForeColor = Theme.Muted, BackColor = Theme.Sand });
        text.Controls.Add(new Label { Text = note, AutoSize = true, Font = Theme.Body(9f), ForeColor = Theme.Muted, BackColor = Theme.Sand });

        Panel body = new() { Dock = DockStyle.Fill, BackColor = Theme.Sand, Padding = new Padding(16, 12, 16, 12) };
        body.Controls.Add(text);
        body.Controls.Add(count);

        Card card = new() { Dock = DockStyle.Fill, Radius = 12, Padding = Padding.Empty, Margin = new Padding(0, 0, 10, 0) };
        card.Controls.Add(body);

        value = count;
        return card;
    }

    /// <summary>A bordered section with a title, an optional right-side label and note, and a scrolling list.</summary>
    private static Card SectionCard(string title, string side, string? note, out FlowLayoutPanel list)
    {
        FlowLayoutPanel content = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Theme.White,
        };

        Label titleLabel = new()
        {
            Text = title,
            AutoSize = true,
            Dock = DockStyle.Left,
            Font = Theme.Body(14f, FontStyle.Bold),
            ForeColor = Theme.Ink,
        };

        Label sideLabel = new()
        {
            Text = side,
            AutoSize = true,
            Dock = DockStyle.Right,
            Font = Theme.Body(9.5f),
            ForeColor = Theme.Muted,
        };

        Panel heading = new() { Dock = DockStyle.Top, Height = 28, BackColor = Theme.White };
        heading.Controls.Add(sideLabel);
        heading.Controls.Add(titleLabel);

        Panel inner = new() { Dock = DockStyle.Fill, BackColor = Theme.White, Padding = new Padding(20) };
        inner.Controls.Add(content);

        if (note is not null)
        {
            inner.Controls.Add(new Label
            {
                Text = note,
                Dock = DockStyle.Top,
                Height = 22,
                Font = Theme.Body(9.5f),
                ForeColor = Theme.Muted,
            });
        }

        inner.Controls.Add(heading);

        Card card = new() { Dock = DockStyle.Fill, Radius = 12, Padding = Padding.Empty };
        card.Controls.Add(inner);

        list = content;
        return card;
    }

    // ---------- tabs ----------

    private void ShowSelectedPage()
    {
        string key = _pageKeys[_tabs.SelectedIndex];
        _profilePane.Visible = key == ProfileKey;
        _rolesPane.Visible = key == RolesKey;
    }

    // ---------- loading ----------

    private async Task LoadProfileAsync()
    {
        try
        {
            MyProfile profile = await _service.GetMyProfileAsync(_cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            _profile = profile;
            string role = string.IsNullOrWhiteSpace(profile.RoleName) ? "No role" : profile.RoleName;

            _initials.Text = Initials(profile.FullName);
            _profileName.Text = profile.FullName;
            _profileRole.Text = role;
            _profileStatus.Text = profile.Active ? "Active account" : "Inactive account";
            _profileStatus.ForeColor = profile.Active ? Theme.Teal : Theme.Danger;

            _nameBox.Text = profile.FullName;
            _emailBox.Text = profile.Email;
            _nameBox.ReadOnly = !profile.CanEditName;
            _saveProfile.Enabled = profile.CanEditName;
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

    private async Task LoadRolesAsync()
    {
        try
        {
            List<EmployeeRow> employees = (await _service.GetEmployeesAsync(_cancellation.Token)).ToList();
            List<RoleOption> roles = (await _service.GetActiveRolesAsync(_cancellation.Token)).ToList();
            IReadOnlyList<AccountEventRow> events = await _service.GetAccountEventsAsync(5, _cancellation.Token);
            if (IsDisposed)
            {
                return;
            }

            _employees = employees;
            _roles = roles;
            RenderRoles(events);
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

    private void RenderRoles(IReadOnlyList<AccountEventRow> events)
    {
        int total = _employees.Count;
        int active = _employees.Count(e => e.Active);
        _totalKpi.SetValue(total.ToString(CultureInfo.InvariantCulture));
        _activeKpi.SetValue(active.ToString(CultureInfo.InvariantCulture));
        _inactiveKpi.SetValue((total - active).ToString(CultureInfo.InvariantCulture));

        ClearList(_recentList);
        if (events.Count == 0)
        {
            AddEmptyNote(_recentList, "No role changes recorded yet.");
        }

        foreach (AccountEventRow e in events)
        {
            string detail = string.IsNullOrWhiteSpace(e.Detail) ? string.Empty : " · " + e.Detail;
            AddListRow(_recentList, EventLabel(e.Action), (e.TargetName ?? "Employee") + detail, DeliveryUi.Stamp(e.OccurredAt), Theme.White, Theme.Muted);
        }

        ClearList(_coverageList);
        if (_roles.Count == 0)
        {
            AddEmptyNote(_coverageList, "No active roles.");
        }

        foreach (RoleOption role in _roles)
        {
            int holders = _employees.Count(e => e.Active && e.RoleCodes.Contains(role.Code));
            AddListRow(
                _coverageList,
                role.Name,
                null,
                holders.ToString(CultureInfo.InvariantCulture),
                holders > 0 ? Theme.Tint(Theme.Sage, 0.35f) : Theme.Sand,
                Theme.Ink);
        }
    }

    private static void AddListRow(FlowLayoutPanel list, string title, string? subtitle, string right, Color rightBack, Color rightFore)
    {
        int width = Math.Max(200, list.ClientSize.Width - 8);
        Panel row = new()
        {
            Width = width,
            Height = subtitle is null ? 42 : 60,
            BackColor = Theme.White,
            Margin = new Padding(0, 0, 0, 6),
        };

        Label badge = new()
        {
            Text = right,
            AutoSize = true,
            Dock = DockStyle.Right,
            Padding = new Padding(8, 3, 8, 3),
            BackColor = rightBack,
            ForeColor = rightFore,
            Font = Theme.Body(9.5f, FontStyle.Bold),
        };

        if (subtitle is not null)
        {
            row.Controls.Add(new Label { Text = subtitle, Dock = DockStyle.Top, Height = 20, Font = Theme.Body(9.5f), ForeColor = Theme.Muted });
        }

        row.Controls.Add(new Label { Text = title, Dock = DockStyle.Top, Height = 22, Font = Theme.Body(11.5f, FontStyle.Bold), ForeColor = Theme.Ink });
        row.Controls.Add(badge);
        list.Controls.Add(row);
    }

    private static void AddEmptyNote(FlowLayoutPanel list, string text)
    {
        list.Controls.Add(new Label { Text = text, AutoSize = true, Font = Theme.Body(9.5f), ForeColor = Theme.Muted, Margin = new Padding(0, 8, 0, 0) });
    }

    private static void ClearList(FlowLayoutPanel list)
    {
        foreach (Control child in list.Controls)
        {
            child.Dispose();
        }

        list.Controls.Clear();
    }

    // ---------- actions ----------

    private async void SaveProfileClicked()
    {
        if (_profile is null)
        {
            return;
        }

        string name = _nameBox.Text.Trim();
        if (name.Length == 0)
        {
            SetProfileMessage("Enter the full name.", isError: true);
            return;
        }

        _saveProfile.Enabled = false;
        try
        {
            await _service.UpdateEmployeeNameAsync(_profile.UserId, name, _cancellation.Token);
            SetProfileMessage("Profile saved.", isError: false);
            DataChanges.Raise();
            await LoadProfileAsync();
        }
        catch (OperationCanceledException)
        {
            // The view was closed during the save.
        }
        catch (ServiceException ex)
        {
            SetProfileMessage(ex.Message, isError: true);
        }
        catch (Exception)
        {
            SetProfileMessage(ActionError, isError: true);
        }
        finally
        {
            if (!IsDisposed)
            {
                _saveProfile.Enabled = _profile?.CanEditName == true;
            }
        }
    }

    private async void UpdatePasswordClicked()
    {
        string current = _pwCurrent.Text;
        string next = _pwNew.Text;
        string confirm = _pwConfirm.Text;

        // The same checks and wording as the web page, before the service is called
        if (current.Length == 0 || next.Length == 0 || confirm.Length == 0)
        {
            SetPasswordMessage("Fill in all three password fields.", isError: true);
            return;
        }

        if (next != confirm)
        {
            SetPasswordMessage("The new password and the confirmation do not match.", isError: true);
            return;
        }

        if (next.Length < SettingsService.MinPasswordLength)
        {
            SetPasswordMessage($"The new password must be at least {SettingsService.MinPasswordLength} characters.", isError: true);
            return;
        }

        _pwSubmit.Enabled = false;
        try
        {
            await _service.ChangeMyPasswordAsync(current, next, confirm, _cancellation.Token);
            _pwCurrent.Clear();
            _pwNew.Clear();
            _pwConfirm.Clear();
            SetPasswordMessage("Password updated.", isError: false);
        }
        catch (OperationCanceledException)
        {
            // The view was closed during the change.
        }
        catch (ServiceException ex)
        {
            SetPasswordMessage(ex.Message, isError: true);
        }
        catch (Exception)
        {
            SetPasswordMessage(ActionError, isError: true);
        }
        finally
        {
            if (!IsDisposed)
            {
                _pwSubmit.Enabled = true;
            }
        }
    }

    private async void OpenAllEmployees()
    {
        using AllEmployeesDialog dialog = new(_service, _permissions, _me, _roles);
        dialog.ShowDialog(FindForm());
        if (dialog.Changed)
        {
            await RefreshCurrentAsync("Employee changes saved.");
        }
    }

    private async void CreateAccount()
    {
        using CreateEmployeeDialog dialog = new(_service, _roles);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
        {
            await RefreshCurrentAsync(dialog.ResultMessage);
        }
    }

    private async Task RefreshCurrentAsync(string? notice)
    {
        await ReloadAsync();
        DataChanges.Raise();

        if (notice is not null)
        {
            SetNotice(notice, isError: false);
        }
    }

    // ---------- helpers ----------

    private void SetNotice(string text, bool isError)
    {
        _notice.Text = text;
        _notice.ForeColor = isError ? Theme.Danger : Theme.Muted;
    }

    private void SetProfileMessage(string text, bool isError)
    {
        _profileMsg.Text = text;
        _profileMsg.ForeColor = isError ? Theme.Danger : Theme.Teal;
    }

    private void SetPasswordMessage(string text, bool isError)
    {
        _pwMsg.Text = text;
        _pwMsg.ForeColor = isError ? Theme.Danger : Theme.Teal;
    }

    private static string Initials(string name)
    {
        string[] words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return "--";
        }

        string first = words[0][..1];
        string second = words.Length > 1 ? words[1][..1] : string.Empty;
        return (first + second).ToUpperInvariant();
    }

    private static string EventLabel(string action)
    {
        return action switch
        {
            "roles_changed" => "Roles Changed",
            "account_created" => "Account Created",
            "account_activated" => "Account Activated",
            "account_deactivated" => "Account Deactivated",
            "password_changed_by_ceo" => "Password Changed",
            "role_created" => "Role Created",
            "role_permissions_changed" => "Permissions Changed",
            "setting_changed" => "Setting Changed",
            _ => action,
        };
    }
}
