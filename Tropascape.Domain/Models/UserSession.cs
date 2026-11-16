namespace Tropascape.Domain.Models;

/// <summary>
/// The signed-in user's session. Held in memory only. Never written to disk.
/// </summary>
public sealed class UserSession
{
    public required string UserId { get; init; }

    public required string Email { get; init; }

    /// <summary>Full name from dbo.profiles. Empty when not loaded.</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>First active role name, for the sidebar badge. Empty when not loaded.</summary>
    public string RoleName { get; init; } = string.Empty;
}
