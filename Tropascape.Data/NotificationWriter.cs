using Microsoft.Data.SqlClient;

namespace Tropascape.Data;

/// <summary>
/// Writes notification rows inside an existing transaction, so a notification is saved only if the event it reports is saved.
/// Recipient rules follow the web triggers (migrations 028, 038, 061, 062, 074).
/// </summary>
internal static class NotificationWriter
{
    /// <summary>Active accounts that hold a permission through an active role (the same rule as users_with_permission, migration 024).</summary>
    public static async Task<List<Guid>> HoldersAsync(SqlConnection connection, SqlTransaction transaction, string permissionCode, CancellationToken ct)
    {
        await using SqlCommand command = new("""
            SELECT DISTINCT ur.user_id
            FROM dbo.user_roles ur
            JOIN dbo.roles r ON r.id = ur.role_id AND r.active = 1
            JOIN dbo.role_permissions rp ON rp.role_id = r.id
            JOIN dbo.permissions p ON p.id = rp.permission_id
            JOIN dbo.profiles pr ON pr.id = ur.user_id
            WHERE ur.revoked_at IS NULL
              AND pr.account_status = N'active'
              AND p.permission_code = @code;
            """, connection, transaction);
        command.Parameters.AddWithValue("@code", permissionCode);

        var holders = new List<Guid>();
        await using SqlDataReader reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            holders.Add(reader.GetGuid(0));
        }

        return holders;
    }

    /// <summary>Notifies everyone who holds a permission, optionally except one person (the actor).</summary>
    public static async Task NotifyPermissionAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        string permissionCode,
        string type,
        string sourceType,
        Guid? sourceId,
        Guid? exceptUserId,
        CancellationToken ct)
    {
        List<Guid> holders = await HoldersAsync(connection, transaction, permissionCode, ct);
        await InsertAsync(connection, transaction, holders.Where(h => h != exceptUserId), type, sourceType, sourceId, ct);
    }

    /// <summary>Notifies one person. Does nothing when the person is unknown.</summary>
    public static Task NotifyUserAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        Guid? userId,
        string type,
        string sourceType,
        Guid? sourceId,
        CancellationToken ct)
    {
        if (userId is not { } recipient)
        {
            return Task.CompletedTask;
        }

        return InsertAsync(connection, transaction, new[] { recipient }, type, sourceType, sourceId, ct);
    }

    public static async Task InsertAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        IEnumerable<Guid> recipients,
        string type,
        string sourceType,
        Guid? sourceId,
        CancellationToken ct)
    {
        foreach (Guid recipient in recipients.Distinct())
        {
            await using SqlCommand insert = new("""
                INSERT INTO dbo.notifications (id, recipient_id, notification_type, source_type, source_id)
                VALUES (@id, @recipient, @type, @sourceType, @sourceId);
                """, connection, transaction);
            insert.Parameters.AddWithValue("@id", Guid.NewGuid());
            insert.Parameters.AddWithValue("@recipient", recipient);
            insert.Parameters.AddWithValue("@type", type);
            insert.Parameters.AddWithValue("@sourceType", sourceType);
            insert.Parameters.AddWithValue("@sourceId", (object?)sourceId ?? DBNull.Value);
            await insert.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>True when this type was already sent for this source in the last 24 hours (migration 028 rule).</summary>
    public static async Task<bool> RecentlyNotifiedAsync(SqlConnection connection, SqlTransaction transaction, string type, Guid sourceId, CancellationToken ct)
    {
        await using SqlCommand check = new("""
            SELECT COUNT(1) FROM dbo.notifications
            WHERE notification_type = @type
              AND source_id = @sourceId
              AND created_at > DATEADD(HOUR, -24, SYSDATETIMEOFFSET());
            """, connection, transaction);
        check.Parameters.AddWithValue("@type", type);
        check.Parameters.AddWithValue("@sourceId", sourceId);
        return Convert.ToInt32(await check.ExecuteScalarAsync(ct)) > 0;
    }
}
