using System.Data;
using Microsoft.Data.SqlClient;

namespace Tropascape.Data.Queries;

/// <summary>
/// Runs a read query and maps each row. Converts SQL failures into DataAccessException with a user-safe message.
/// </summary>
internal static class SqlQuery
{
    public static async Task<IReadOnlyList<T>> ListAsync<T>(
        string connectionString,
        string sql,
        Action<SqlParameterCollection>? addParameters,
        Func<SqlDataReader, T> map,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);

            await using var command = new SqlCommand(sql, connection);
            addParameters?.Invoke(command.Parameters);

            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);

            var rows = new List<T>();
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(map(reader));
            }

            return rows;
        }
        catch (SqlException ex)
        {
            throw new DataAccessException(errorMessage, ex);
        }
    }

    /// <summary>Adds @today as a DATE parameter (the Philippine business date).</summary>
    public static void AddToday(SqlParameterCollection parameters, DateOnly today)
    {
        parameters.Add("@today", SqlDbType.Date).Value = today.ToDateTime(TimeOnly.MinValue);
    }
}
