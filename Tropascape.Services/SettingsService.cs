using System.Text.Json;
using System.Text.RegularExpressions;
using Tropascape.Data;
using Tropascape.Domain.Models;

namespace Tropascape.Services;

/// <summary>
/// Settings and administration. Every method checks the database permission before it returns or saves anything.
///
/// Permissions (from the web Settings services and migrations 032, 039):
///   My Profile (name, password):        any signed-in user; name edits need manage_accounts (web: CEO only)
///   Employee list, role counts, events:  manage_accounts or manage_roles
///   Create account:                      manage_accounts; choosing roles also needs manage_roles
///   Edit name, activate, deactivate, reset password: manage_accounts
///   Change roles:                        manage_roles
///   Roles and permission matrix:         manage_roles (the CEO role always keeps all permissions)
///   System settings and SMTP:            manage_settings
///   Thresholds (read only):              manage_settings or configure_thresholds
/// </summary>
public sealed class SettingsService
{
    public const int MinPasswordLength = 8;
    public const int MaxNameLength = 200;
    public const int MaxRoleNameLength = 100;

    private const string AccessDenied = "You do not have permission to open Settings.";
    private const string SmtpKey = "smtp";
    private const int DefaultSmtpPort = 587;

    private static readonly Regex EmailPattern = new(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.CultureInvariant);
    private static readonly Regex SettingKeyPattern = new(@"^[a-z][a-z0-9_.]{0,199}$", RegexOptions.CultureInvariant);
    private static readonly Regex NonCodeCharacters = new(@"[^a-z0-9]+", RegexOptions.CultureInvariant);

    private static readonly string[] AccountAccessCodes = [PermissionCodes.ManageAccounts, PermissionCodes.ManageRoles];
    private static readonly string[] ThresholdAccessCodes = [PermissionCodes.ManageSettings, PermissionCodes.ConfigureThresholds];

    private readonly SettingsRepository _repository;
    private readonly PermissionService _permissions;

    public SettingsService(SettingsRepository repository, PermissionService permissions)
    {
        _repository = repository;
        _permissions = permissions;
    }

    // ---------- My Profile ----------

    public async Task<MyProfile> GetMyProfileAsync(CancellationToken cancellationToken = default)
    {
        Guid me = CurrentUser();
        MyProfile? profile = await ServiceGuard.RunAsync(() => _repository.GetMyProfileAsync(me, cancellationToken));
        if (profile is null)
        {
            throw new ServiceException("Your account could not be found. Sign in again.");
        }

        bool canEditName = await _permissions.HasAsync(PermissionCodes.ManageAccounts);
        return profile with { CanEditName = canEditName };
    }

    /// <summary>Checks the current password, then saves the new one. The check stops a stranger at an open screen.</summary>
    public async Task ChangeMyPasswordAsync(string currentPassword, string newPassword, string confirmation, CancellationToken cancellationToken = default)
    {
        Guid me = CurrentUser();

        if (string.IsNullOrEmpty(currentPassword) || string.IsNullOrEmpty(newPassword) || string.IsNullOrEmpty(confirmation))
        {
            throw new ServiceException("Fill in all three password fields.");
        }

        ValidatePassword(newPassword, confirmation);

        bool matches = await ServiceGuard.RunAsync(() => _repository.VerifyPasswordAsync(me, currentPassword, cancellationToken));
        if (!matches)
        {
            throw new ServiceException("Current password is incorrect.");
        }

        await ServiceGuard.RunAsync(() => _repository.ChangeOwnPasswordAsync(me, newPassword, cancellationToken));
    }

    /// <summary>Changes a person's full name. Needs manage_accounts; the web app allows this to the CEO only.</summary>
    public async Task UpdateEmployeeNameAsync(Guid userId, string fullName, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageAccounts, "Only the CEO can change a name.");
        string name = ValidateName(fullName);
        await ServiceGuard.RunAsync(() => _repository.UpdateEmployeeNameAsync(userId, name, cancellationToken));
    }

    // ---------- employees ----------

    public async Task<IReadOnlyList<EmployeeRow>> GetEmployeesAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccountAccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListEmployeesAsync(cancellationToken));
    }

    /// <summary>Creates an active account. A password is required; it is hashed before it is stored.</summary>
    public async Task<Guid> CreateEmployeeAsync(
        string fullName,
        string email,
        string password,
        string confirmation,
        IReadOnlyList<string> roleCodes,
        CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageAccounts, "You do not have permission to create accounts.");

        string name = ValidateName(fullName);
        string address = (email ?? string.Empty).Trim();
        if (!EmailPattern.IsMatch(address))
        {
            throw new ServiceException("Enter a valid email address.");
        }

        ValidatePassword(password, confirmation);

        if (roleCodes.Count == 0)
        {
            throw new ServiceException("Choose at least one role.");
        }

        await RequireAsync(PermissionCodes.ManageRoles, "Choosing roles needs the manage roles permission.");

        Guid me = CurrentUser();
        return await ServiceGuard.RunAsync(() => _repository.CreateEmployeeAsync(me, name, address, password, roleCodes, cancellationToken));
    }

    public async Task SetEmployeeRolesAsync(Guid userId, IReadOnlyList<string> roleCodes, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageRoles, "You do not have permission to change roles.");

        if (roleCodes.Count == 0)
        {
            throw new ServiceException("Choose at least one role.");
        }

        Guid me = CurrentUser();
        await ServiceGuard.RunAsync(() => _repository.SetEmployeeRolesAsync(me, userId, roleCodes, cancellationToken));
    }

    public async Task SetEmployeeActiveAsync(Guid userId, bool active, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageAccounts, "You do not have permission to activate or deactivate accounts.");
        Guid me = CurrentUser();
        await ServiceGuard.RunAsync(() => _repository.SetEmployeeActiveAsync(me, userId, active, cancellationToken));
    }

    public async Task ResetEmployeePasswordAsync(Guid userId, string password, string confirmation, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageAccounts, "You do not have permission to reset passwords.");
        ValidatePassword(password, confirmation);
        Guid me = CurrentUser();
        await ServiceGuard.RunAsync(() => _repository.ResetEmployeePasswordAsync(me, userId, password, cancellationToken));
    }

    public async Task<IReadOnlyList<AccountEventRow>> GetAccountEventsAsync(int limit = 5, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccountAccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListAccountEventsAsync(limit, cancellationToken));
    }

    // ---------- roles and permissions ----------

    public async Task<IReadOnlyList<RoleRow>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccountAccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListRolesAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<RoleOption>> GetActiveRolesAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccountAccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListActiveRolesAsync(cancellationToken));
    }

    /// <summary>Creates a role with no permissions. Its code is made from the name (lowercase letters, digits, underscores).</summary>
    public async Task<Guid> CreateRoleAsync(string name, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageRoles, "You do not have permission to create roles.");

        string roleName = (name ?? string.Empty).Trim();
        if (roleName.Length == 0)
        {
            throw new ServiceException("Enter a role name.");
        }

        if (roleName.Length > MaxRoleNameLength)
        {
            throw new ServiceException($"The role name is limited to {MaxRoleNameLength} characters.");
        }

        string code = NonCodeCharacters.Replace(roleName.ToLowerInvariant(), "_").Trim('_');
        if (code.Length < 2)
        {
            throw new ServiceException("The role name needs at least two letters or digits.");
        }

        Guid me = CurrentUser();
        return await ServiceGuard.RunAsync(() => _repository.CreateRoleAsync(me, code, roleName, cancellationToken));
    }

    public async Task<RolePermissions> GetRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageRoles, "You do not have permission to view role permissions.");
        RolePermissions? role = await ServiceGuard.RunAsync(() => _repository.GetRolePermissionsAsync(roleId, cancellationToken));
        return role ?? throw new ServiceException("This role no longer exists.");
    }

    /// <summary>Saves the permissions of one role. Codes must be known permission codes. The CEO role is always saved with all of them.</summary>
    public async Task SaveRolePermissionsAsync(Guid roleId, IReadOnlyList<string> codes, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageRoles, "You do not have permission to change role permissions.");

        foreach (string code in codes)
        {
            if (!PermissionCodes.All.Contains(code))
            {
                throw new ServiceException("Unknown permission: " + code);
            }
        }

        Guid me = CurrentUser();
        await ServiceGuard.RunAsync(() => _repository.SaveRolePermissionsAsync(me, roleId, codes, cancellationToken));
    }

    // ---------- system and SMTP settings ----------

    public async Task<IReadOnlyList<SettingRow>> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageSettings, "You do not have permission to view system settings.");
        return await ServiceGuard.RunAsync(() => _repository.ListSettingsAsync(cancellationToken));
    }

    /// <summary>Reads the SMTP settings. Missing settings show the defaults; the password is never returned, only whether it is set.</summary>
    public async Task<SmtpSettingsModel> GetSmtpSettingsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageSettings, "You do not have permission to view SMTP settings.");

        string? json = await ServiceGuard.RunAsync(() => _repository.GetSettingValueAsync(SmtpKey, cancellationToken));
        bool passwordSet = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(SmtpEmailSender.PasswordVariable));

        if (json is null)
        {
            return new SmtpSettingsModel(string.Empty, DefaultSmtpPort, string.Empty, string.Empty, true, passwordSet);
        }

        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        return new SmtpSettingsModel(
            ReadText(root, "host"),
            root.TryGetProperty("port", out JsonElement port) && port.TryGetInt32(out int value) ? value : DefaultSmtpPort,
            ReadText(root, "username"),
            ReadText(root, "from"),
            !root.TryGetProperty("enableSsl", out JsonElement ssl) || ssl.ValueKind != JsonValueKind.False,
            passwordSet);
    }

    /// <summary>
    /// Saves the SMTP settings. Host and from address are required, because the email worker needs both.
    /// The password is not saved here: set TROPASCAPE_SMTP_PASSWORD in the environment.
    /// </summary>
    public async Task SaveSmtpSettingsAsync(string host, int port, string username, string from, bool enableSsl, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageSettings, "You do not have permission to change SMTP settings.");

        string hostName = (host ?? string.Empty).Trim();
        string sender = (from ?? string.Empty).Trim();
        string user = (username ?? string.Empty).Trim();

        if (hostName.Length == 0 || hostName.Length > 200 || hostName.Any(char.IsWhiteSpace))
        {
            throw new ServiceException("Enter the SMTP host name (no spaces).");
        }

        if (port is < 1 or > 65535)
        {
            throw new ServiceException("The port must be between 1 and 65535.");
        }

        if (!EmailPattern.IsMatch(sender))
        {
            throw new ServiceException("Enter a valid from address.");
        }

        if (user.Length > 256)
        {
            throw new ServiceException("The username is too long.");
        }

        string json = JsonSerializer.Serialize(new
        {
            host = hostName,
            port,
            username = user,
            from = sender,
            enableSsl,
        });

        Guid me = CurrentUser();
        await ServiceGuard.RunAsync(() => _repository.SaveSettingAsync(me, SmtpKey, json, cancellationToken));
    }

    /// <summary>Creates or replaces one other system setting. The value must be valid JSON. Use the SMTP editor for 'smtp'.</summary>
    public async Task SaveSettingAsync(string key, string jsonValue, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ManageSettings, "You do not have permission to change system settings.");

        string name = (key ?? string.Empty).Trim();
        if (!SettingKeyPattern.IsMatch(name))
        {
            throw new ServiceException("A setting key uses lowercase letters, digits, dots, and underscores, and starts with a letter.");
        }

        if (name == SmtpKey)
        {
            throw new ServiceException("Change the SMTP settings in the SMTP editor.");
        }

        string value = (jsonValue ?? string.Empty).Trim();
        try
        {
            using JsonDocument document = JsonDocument.Parse(value);
        }
        catch (JsonException)
        {
            throw new ServiceException("The value must be valid JSON, for example 25 or \"text\" or {\"enabled\": true}.");
        }

        Guid me = CurrentUser();
        await ServiceGuard.RunAsync(() => _repository.SaveSettingAsync(me, name, value, cancellationToken));
    }

    // ---------- thresholds (read only; edited on the Inventory screen) ----------

    public async Task<IReadOnlyList<ThresholdRow>> GetThresholdsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, ThresholdAccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListThresholdsAsync(cancellationToken));
    }

    // ---------- helpers ----------

    private static void ValidatePassword(string password, string confirmation)
    {
        if (password.Length < MinPasswordLength)
        {
            throw new ServiceException($"The password must be at least {MinPasswordLength} characters.");
        }

        if (password != confirmation)
        {
            throw new ServiceException("The password and the confirmation do not match.");
        }
    }

    private static string ValidateName(string fullName)
    {
        string name = (fullName ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new ServiceException("Enter the full name.");
        }

        if (name.Length > MaxNameLength)
        {
            throw new ServiceException($"The name is limited to {MaxNameLength} characters.");
        }

        return name;
    }

    private static string ReadText(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out JsonElement element) && element.ValueKind == JsonValueKind.String
            ? (element.GetString() ?? string.Empty).Trim()
            : string.Empty;
    }

    private Guid CurrentUser() => Guid.Parse(_permissions.CurrentUserId());

    /// <summary>The signed-in user's id, so the screen can hide actions that are not allowed on your own account.</summary>
    public Guid SignedInUserId() => CurrentUser();

    private async Task RequireAsync(string code, string denyMessage)
    {
        if (!await _permissions.HasAsync(code))
        {
            throw new ServiceException(denyMessage);
        }
    }

    private async Task RequireAnyAsync(string denyMessage, IReadOnlyList<string> codes)
    {
        if (!await _permissions.HasAnyAsync(codes.ToArray()))
        {
            throw new ServiceException(denyMessage);
        }
    }
}
