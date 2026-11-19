using System.Data;
using Microsoft.Data.SqlClient;
using Tropascape.Data.Database;
using Tropascape.Domain.Models;

namespace Tropascape.Data;

/// <summary>
/// Local sign-in against TropascapeDb. Verifies the PBKDF2 password hash stored in dbo.profiles.
/// </summary>
public sealed class AuthRepository
{
    private readonly string _connectionString;

    public AuthRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    /// <summary>
    /// Returns a session when the email and password match a profile. Returns null otherwise.
    /// Account status is checked separately by the caller.
    /// </summary>
    public async Task<UserSession?> SignInAsync(string email, string password, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT id, email, password_hash
            FROM dbo.profiles
            WHERE email = @email;
            """;

        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            await using var command = new SqlCommand(sql, connection);
            command.Parameters.Add("@email", SqlDbType.NVarChar, 256).Value = email;

            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            Guid userId = reader.GetGuid(0);
            string userEmail = reader.GetString(1);
            string? storedHash = reader.IsDBNull(2) ? null : reader.GetString(2);

            if (storedHash is null || !PasswordHasher.Verify(password, storedHash))
            {
                return null;
            }

            return new UserSession
            {
                UserId = userId.ToString(),
                Email = userEmail,
            };
        }
        catch (SqlException ex)
        {
            throw new DataAccessException("Could not reach the database. Try again.", ex);
        }
    }

    /// <summary>
    /// The database holds the session state, so there is no server-side session to end.
    /// The caller clears the in-memory session.
    /// </summary>
    public Task SignOutAsync() => Task.CompletedTask;
}
