using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Tropascape.Data.Queries;
using Tropascape.Domain.Models;

namespace Tropascape.Data;

/// <summary>Reads and marks notifications for one recipient. A user can only ever read or mark their own rows.</summary>
public sealed class NotificationRepository
{
    private const string LoadError = "Could not load notifications. Try again.";
    private const string SaveError = "Could not update notifications. Try again.";

    private readonly string _connectionString;

    public NotificationRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    public Task<IReadOnlyList<NotificationRow>> ListAsync(Guid userId, int limit, CancellationToken ct = default)
    {
        const string sql = """
            SELECT TOP (@limit) n.id, n.notification_type, n.source_type, n.source_id, n.created_at, n.status
            FROM dbo.notifications n
            WHERE n.recipient_id = @userId
            ORDER BY n.created_at DESC;
            """;

        return SqlQuery.ListAsync(
            _connectionString,
            sql,
            p =>
            {
                p.Add("@limit", SqlDbType.Int).Value = limit;
                p.Add("@userId", SqlDbType.UniqueIdentifier).Value = userId;
            },
            r =>
            {
                string type = r.GetString(1);
                return new NotificationRow(
                    r.GetGuid(0),
                    type,
                    NotificationTypes.Label(type),
                    r.IsDBNull(2) ? null : r.GetString(2),
                    r.IsDBNull(3) ? (Guid?)null : r.GetGuid(3),
                    r.GetFieldValue<DateTimeOffset>(4),
                    r.GetString(5) == "unread");
            },
            LoadError,
            ct);
    }

    public async Task<int> UnreadCountAsync(Guid userId, CancellationToken ct = default)
    {
        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(ct);

            await using SqlCommand command = new(
                "SELECT COUNT(1) FROM dbo.notifications WHERE recipient_id = @userId AND status = N'unread';",
                connection);
            command.Parameters.AddWithValue("@userId", userId);
            return Convert.ToInt32(await command.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }
        catch (SqlException ex)
        {
            throw new DataAccessException(LoadError, ex);
        }
    }

    /// <summary>Marks one of the user's notifications as read. Returns false when it was already read or is not theirs.</summary>
    public async Task<bool> MarkReadAsync(Guid userId, Guid notificationId, CancellationToken ct = default)
    {
        return await UpdateAsync(
            """
            UPDATE dbo.notifications
            SET status = N'read', read_at = SYSDATETIMEOFFSET()
            WHERE id = @id AND recipient_id = @userId AND status = N'unread';
            """,
            userId,
            notificationId,
            ct);
    }

    /// <summary>Marks every unread notification of the user as read.</summary>
    public async Task<bool> MarkAllReadAsync(Guid userId, CancellationToken ct = default)
    {
        return await UpdateAsync(
            """
            UPDATE dbo.notifications
            SET status = N'read', read_at = SYSDATETIMEOFFSET()
            WHERE recipient_id = @userId AND status = N'unread';
            """,
            userId,
            null,
            ct);
    }

    private async Task<bool> UpdateAsync(string sql, Guid userId, Guid? notificationId, CancellationToken ct)
    {
        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(ct);

            await using SqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@userId", userId);

            if (notificationId is { } id)
            {
                command.Parameters.AddWithValue("@id", id);
            }

            return await command.ExecuteNonQueryAsync(ct) > 0;
        }
        catch (SqlException ex)
        {
            throw new DataAccessException(SaveError, ex);
        }
    }
}
