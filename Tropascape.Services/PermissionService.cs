using Tropascape.Data;
using Tropascape.Domain.Models;

namespace Tropascape.Services;

/// <summary>
/// Permission checks against the database (dbo.user_roles to dbo.role_permissions).
/// LoadAsync sets menu visibility once after sign-in. HasAsync is checked live by services before they return protected data.
/// </summary>
public sealed class PermissionService
{
    private readonly AccountRepository _account;
    private readonly SessionService _session;

    public PermissionService(AccountRepository account, SessionService session)
    {
        _account = account;
        _session = session;
    }

    public async Task<Dictionary<string, bool>> LoadAsync()
    {
        string userId = CurrentUserId();

        try
        {
            Task<KeyValuePair<string, bool>>[] checks = PermissionCodes.All
                .Select(async code => new KeyValuePair<string, bool>(
                    code,
                    await _account.HasPermissionAsync(userId, code)))
                .ToArray();

            KeyValuePair<string, bool>[] results = await Task.WhenAll(checks);

            return results.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        }
        catch (DataAccessException ex)
        {
            throw new ServiceException(ex.Message);
        }
    }

    /// <summary>True when the signed-in user holds the code through an active role. Checked against the database now.</summary>
    public Task<bool> HasAsync(string permissionCode)
    {
        return ServiceGuard.RunAsync(() => _account.HasPermissionAsync(CurrentUserId(), permissionCode));
    }

    /// <summary>True when the signed-in user holds at least one of the codes. Stops at the first grant.</summary>
    public async Task<bool> HasAnyAsync(params string[] permissionCodes)
    {
        foreach (string code in permissionCodes)
        {
            if (await HasAsync(code))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The signed-in user's id. Throws when no session is active.</summary>
    public string CurrentUserId()
    {
        return _session.Current?.UserId
            ?? throw new ServiceException("Your session has ended. Sign in again.");
    }
}
