namespace Tropascape.Domain.Models;

/// <summary>The signed-in user's own profile.</summary>
public sealed record MyProfile(Guid UserId, string FullName, string Email, bool Active, string RoleName, bool CanEditName);

/// <summary>One employee account with its active role codes.</summary>
public sealed record EmployeeRow(
    Guid Id,
    string FullName,
    string Email,
    bool Active,
    IReadOnlyList<string> RoleCodes,
    string RoleNames);

/// <summary>A role with how many active employees hold it and how many permissions it grants.</summary>
public sealed record RoleRow(
    Guid Id,
    string Code,
    string Name,
    bool Active,
    int HolderCount,
    int PermissionCount,
    bool IsCeo);

/// <summary>An active role, for checkboxes.</summary>
public sealed record RoleOption(Guid Id, string Code, string Name);

/// <summary>One permission and whether a role grants it.</summary>
public sealed record PermissionRow(string Code, string Description, bool Granted);

/// <summary>Every permission for one role.</summary>
public sealed record RolePermissions(
    Guid RoleId,
    string RoleCode,
    string RoleName,
    bool IsCeo,
    IReadOnlyList<PermissionRow> Permissions);

/// <summary>One row of system_settings.</summary>
public sealed record SettingRow(string Key, string Value, DateTimeOffset UpdatedAt, string? UpdatedBy);

/// <summary>SMTP settings as shown in the editor. The password is never stored; PasswordConfigured says whether the environment variable is set.</summary>
public sealed record SmtpSettingsModel(
    string Host,
    int Port,
    string Username,
    string From,
    bool EnableSsl,
    bool PasswordConfigured);

/// <summary>Stock thresholds of one item, shown read-only on the Settings screen.</summary>
public sealed record ThresholdRow(
    Guid ItemId,
    string ItemCode,
    string Name,
    string Unit,
    decimal Minimum,
    decimal Target,
    decimal? Bulk,
    bool Active);

/// <summary>One account event from the activity log, for the Recent Role Changes list.</summary>
public sealed record AccountEventRow(string Action, DateTimeOffset OccurredAt, string? TargetName, string? Detail);
