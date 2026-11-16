using Microsoft.Data.SqlClient;

namespace Tropascape.Data.Config;

/// <summary>
/// Local SQL Server connection settings. Tries .\SQLEXPRESS first, then (localdb)\MSSQLLocalDB.
/// </summary>
public static class DatabaseConfig
{
    public const string DatabaseName = "TropascapeDb";

    private const string ExpressServer = @".\SQLEXPRESS";
    private const string LocalDbServer = @"(localdb)\MSSQLLocalDB";

    /// <summary>Connection string to the master database, used to create TropascapeDb.</summary>
    public static string MasterConnectionString(string server) =>
        $"Server={server};Database=master;Integrated Security=True;TrustServerCertificate=True;";

    /// <summary>Connection string to TropascapeDb.</summary>
    public static string AppConnectionString(string server) =>
        $"Server={server};Database={DatabaseName};Integrated Security=True;TrustServerCertificate=True;";

    /// <summary>
    /// Returns the first server name that accepts a connection, or throws if neither is reachable.
    /// </summary>
    public static async Task<string> ResolveServerAsync(CancellationToken cancellationToken = default)
    {
        foreach (var server in new[] { ExpressServer, LocalDbServer })
        {
            try
            {
                await using var connection = new SqlConnection(MasterConnectionString(server));
                await connection.OpenAsync(cancellationToken);
                return server;
            }
            catch (SqlException)
            {
                // Try the next server.
            }
        }

        throw new InvalidOperationException(
            "Could not connect to SQL Server. Install SQL Server Express (.\\SQLEXPRESS) or SQL Server LocalDB.");
    }
}
