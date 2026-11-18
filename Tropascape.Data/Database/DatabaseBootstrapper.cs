using System.Data;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Tropascape.Data.Config;

namespace Tropascape.Data.Database;

/// <summary>
/// Creates TropascapeDb if it is missing, runs Database\SchemaAndSeed.sql on startup, and sets the default CEO password.
/// </summary>
public static class DatabaseBootstrapper
{
    private const string SchemaFileName = "SchemaAndSeed.sql";

    // Default development login for the seeded CEO account. Move to a secure setting before deployment.
    private const string DefaultCeoEmail = "admin";
    private const string DefaultCeoPassword = "admin";

    /// <summary>
    /// Creates the database if needed, applies the schema and seed, and returns the app connection string.
    /// </summary>
    public static async Task<string> InitializeAsync(CancellationToken cancellationToken = default)
    {
        var server = await DatabaseConfig.ResolveServerAsync(cancellationToken);

        await CreateDatabaseIfMissingAsync(server, cancellationToken);
        await RunSchemaScriptAsync(server, cancellationToken);
        await MigrateReceiptPhotosFromDiskAsync(server, cancellationToken);
        await SetDefaultCeoPasswordAsync(server, cancellationToken);

        return DatabaseConfig.AppConnectionString(server);
    }

    private static async Task CreateDatabaseIfMissingAsync(string server, CancellationToken cancellationToken)
    {
        const string sql = "IF DB_ID(N'TropascapeDb') IS NULL CREATE DATABASE TropascapeDb;";

        await using var connection = new SqlConnection(DatabaseConfig.MasterConnectionString(server));
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task RunSchemaScriptAsync(string server, CancellationToken cancellationToken)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Database", SchemaFileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Database schema script was not found.", path);
        }

        var script = await File.ReadAllTextAsync(path, cancellationToken);

        await using var connection = new SqlConnection(DatabaseConfig.AppConnectionString(server));
        await connection.OpenAsync(cancellationToken);

        // Split on GO batch separators, as SSMS does.
        foreach (var batch in SplitBatches(script))
        {
            await using var command = new SqlCommand(batch, connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    /// <summary>The local folder that held receipt photos before they moved into SQL Server.</summary>
    private static string LegacyPhotoRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tropascape", "ReceiptPhotos");

    /// <summary>
    /// One-time move of receipt photos from the local folder into dbo.delivery_receipt_photos.photo_bytes. Runs on every start,
    /// but only touches rows that still have no bytes and whose file is inside the photo folder. A file is deleted only after
    /// its bytes are saved, and empty folders are removed at the end. Does nothing if the photo_bytes column is missing.
    /// </summary>
    private static async Task MigrateReceiptPhotosFromDiskAsync(string server, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(DatabaseConfig.AppConnectionString(server));
        await connection.OpenAsync(cancellationToken);

        await using (var check = new SqlCommand("SELECT COL_LENGTH(N'dbo.delivery_receipt_photos', N'photo_bytes');", connection))
        {
            if (await check.ExecuteScalarAsync(cancellationToken) is not int)
            {
                return; // the column is not there yet
            }
        }

        var pending = new List<(Guid Id, string RelativePath)>();

        await using (var read = new SqlCommand(
            "SELECT id, file_path FROM dbo.delivery_receipt_photos WHERE photo_bytes IS NULL;", connection))
        {
            await using var reader = await read.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                pending.Add((reader.GetGuid(0), reader.GetString(1)));
            }
        }

        string root = Path.GetFullPath(LegacyPhotoRoot);

        foreach (var (id, relativePath) in pending)
        {
            string full;
            try
            {
                full = Path.GetFullPath(Path.Combine(root, relativePath));
            }
            catch (ArgumentException)
            {
                continue;
            }

            // Never read a file from outside the photo folder.
            if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            {
                continue;
            }

            byte[] bytes = await File.ReadAllBytesAsync(full, cancellationToken);

            await using var write = new SqlCommand(
                "UPDATE dbo.delivery_receipt_photos SET photo_bytes = @bytes WHERE id = @id AND photo_bytes IS NULL;", connection);
            write.Parameters.Add("@bytes", SqlDbType.VarBinary, -1).Value = bytes;
            write.Parameters.AddWithValue("@id", id);

            if (await write.ExecuteNonQueryAsync(cancellationToken) == 1)
            {
                TryDeleteFile(full);
            }
        }

        RemoveEmptyFolders(root);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // The bytes are already saved. A file that cannot be deleted stays on disk.
        }
        catch (UnauthorizedAccessException)
        {
            // The bytes are already saved. A file that cannot be deleted stays on disk.
        }
    }

    private static void RemoveEmptyFolders(string root)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        try
        {
            foreach (string folder in Directory.GetDirectories(root))
            {
                RemoveEmptyFolders(folder);
            }

            if (!Directory.EnumerateFileSystemEntries(root).Any())
            {
                Directory.Delete(root);
            }
        }
        catch (IOException)
        {
            // A folder that cannot be removed is left in place.
        }
        catch (UnauthorizedAccessException)
        {
            // A folder that cannot be removed is left in place.
        }
    }

    /// <summary>
    /// Sets the default CEO password hash only when the account has no hash (NULL or empty).
    /// An existing hash is never overwritten.
    /// </summary>
    private static async Task SetDefaultCeoPasswordAsync(string server, CancellationToken cancellationToken)
    {
        const string existsSql = "SELECT COUNT(1) FROM dbo.profiles WHERE email = @email;";

        // Matches a NULL hash, an empty hash, or a whitespace-only hash. Any existing non-empty hash is left alone.
        const string updateSql = """
            UPDATE dbo.profiles
            SET password_hash = @hash
            WHERE email = @email
              AND (password_hash IS NULL OR LTRIM(RTRIM(password_hash)) = N'');
            """;

        await using var connection = new SqlConnection(DatabaseConfig.AppConnectionString(server));
        await connection.OpenAsync(cancellationToken);

        // A missing account is an error, not a silent skip. The schema script always creates it.
        await using (var exists = new SqlCommand(existsSql, connection))
        {
            exists.Parameters.Add("@email", SqlDbType.NVarChar, 256).Value = DefaultCeoEmail;
            int count = Convert.ToInt32(await exists.ExecuteScalarAsync(cancellationToken));
            if (count == 0)
            {
                throw new InvalidOperationException(
                    $"The default account '{DefaultCeoEmail}' was not found in dbo.profiles after the schema script ran.");
            }
        }

        // PasswordHasher produces the same iterations.salt.hash format that AuthRepository verifies at sign-in.
        await using var write = new SqlCommand(updateSql, connection);
        write.Parameters.Add("@hash", SqlDbType.NVarChar, 400).Value = PasswordHasher.Hash(DefaultCeoPassword);
        write.Parameters.Add("@email", SqlDbType.NVarChar, 256).Value = DefaultCeoEmail;
        await write.ExecuteNonQueryAsync(cancellationToken);
    }

    private static IEnumerable<string> SplitBatches(string script)
    {
        var current = new List<string>();

        foreach (var line in script.Split('\n'))
        {
            if (line.Trim().Equals("GO", StringComparison.OrdinalIgnoreCase))
            {
                if (current.Count > 0)
                {
                    yield return string.Join('\n', current);
                    current.Clear();
                }
            }
            else
            {
                current.Add(line);
            }
        }

        if (current.Any(l => !string.IsNullOrWhiteSpace(l)))
        {
            yield return string.Join('\n', current);
        }
    }
}

/// <summary>
/// PBKDF2-SHA256 password hashing with a random 16-byte salt.
/// Stored format: iterations.salt.hash (Base64 parts).
/// </summary>
public static class PasswordHasher
{
    private const int Iterations = 210_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return $"{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[0], out var iterations))
        {
            return false;
        }

        var salt = Convert.FromBase64String(parts[1]);
        var expected = Convert.FromBase64String(parts[2]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
