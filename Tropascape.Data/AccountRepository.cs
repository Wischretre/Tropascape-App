using System.Data;
using Microsoft.Data.SqlClient;

namespace Tropascape.Data;

/// <summary>
/// Reads account status and permissions from TropascapeDb.
/// Permission rule: an active profile, with an active role not revoked, whose role grants the code.
/// </summary>
public sealed class AccountRepository
{
    public const string ActiveStatus = "active";

    private readonly string _connectionString;

    public AccountRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    /// <summary>Returns "active" or "inactive", or null when the profile does not exist.</summary>
    public async Task<string?> GetAccountStatusAsync(string userId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT account_status
            FROM dbo.profiles
            WHERE id = @id;
            """;

        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            await using var command = new SqlCommand(sql, connection);
            command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = Guid.Parse(userId);

            object? value = await command.ExecuteScalarAsync(cancellationToken);
            return value as string;
        }
        catch (SqlException ex)
        {
            throw new DataAccessException("Could not confirm your account. Try again.", ex);
        }
    }

    /// <summary>Returns the full name and the first active role name, or null when the profile does not exist.</summary>
    public async Task<(string FullName, string RoleName)?> GetProfileSummaryAsync(string userId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT pr.full_name,
                   ISNULL((SELECT TOP (1) r.role_name
                           FROM dbo.user_roles ur
                           JOIN dbo.roles r ON r.id = ur.role_id
                           WHERE ur.user_id = pr.id AND ur.revoked_at IS NULL AND r.active = 1
                           ORDER BY r.role_name), N'') AS role_name
            FROM dbo.profiles pr
            WHERE pr.id = @id;
            """;

        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            await using var command = new SqlCommand(sql, connection);
            command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = Guid.Parse(userId);

            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            return (reader.GetString(0), reader.GetString(1));
        }
        catch (SqlException ex)
        {
            throw new DataAccessException("Could not load your profile. Try again.", ex);
        }
    }

    /// <summary>
    /// True when the user holds the permission code through an active role. An active CEO role (role_code 'ceo')
    /// grants every permission, as the owner requires, so new permission codes never lock the CEO out.
    /// </summary>
    public async Task<bool> HasPermissionAsync(string userId, string permissionCode, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT CASE WHEN EXISTS (
                SELECT 1
                FROM dbo.user_roles ur
                JOIN dbo.roles r ON r.id = ur.role_id
                JOIN dbo.role_permissions rp ON rp.role_id = r.id
                JOIN dbo.permissions p ON p.id = rp.permission_id
                JOIN dbo.profiles pr ON pr.id = ur.user_id
                WHERE ur.user_id = @userId
                  AND ur.revoked_at IS NULL
                  AND r.active = 1
                  AND pr.account_status = N'active'
                  AND p.permission_code = @code
            ) OR EXISTS (
                SELECT 1
                FROM dbo.user_roles ur
                JOIN dbo.roles r ON r.id = ur.role_id
                JOIN dbo.profiles pr ON pr.id = ur.user_id
                WHERE ur.user_id = @userId
                  AND ur.revoked_at IS NULL
                  AND r.active = 1
                  AND pr.account_status = N'active'
                  AND r.role_code = N'ceo'
            ) THEN CAST(1 AS BIT) ELSE CAST(0 AS BIT) END;
            """;

        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            await using var command = new SqlCommand(sql, connection);
            command.Parameters.Add("@userId", SqlDbType.UniqueIdentifier).Value = Guid.Parse(userId);
            command.Parameters.Add("@code", SqlDbType.NVarChar, 100).Value = permissionCode;

            object? value = await command.ExecuteScalarAsync(cancellationToken);
            return value is bool granted && granted;
        }
        catch (SqlException ex)
        {
            throw new DataAccessException("Could not load your permissions. Try again.", ex);
        }
    }
}
