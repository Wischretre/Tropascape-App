using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Tropascape.Data.Database;
using Tropascape.Data.Queries;
using Tropascape.Domain.Models;

namespace Tropascape.Data;

/// <summary>
/// Settings reads and transactional writes against TropascapeDb: profiles, employee accounts, roles, role permissions,
/// system settings, and thresholds (read only). Every write runs in one transaction and writes an activity_logs row,
/// following migrations 032 (roles and activation), 039 (password changes), and the web Settings services.
/// Business checks (self-protection, last CEO, role validity) run inside the transaction against the database.
/// </summary>
public sealed class SettingsRepository
{
    private const string LoadError = "Could not load settings. Try again.";
    private const string SaveError = "Could not save. Try again.";
    private const string CeoRoleCode = "ceo";
    private const string ManageRolesCode = "manage_roles";

    private static readonly string[] AccountEventActions =
    [
        "roles_changed",
        "account_created",
        "account_activated",
        "account_deactivated",
        "password_changed_by_ceo",
    ];

    private readonly string _connectionString;

    public SettingsRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    private sealed record LinkRow(Guid UserId, string RoleCode, string RoleName);

    // ---------- reads ----------

    public async Task<MyProfile?> GetMyProfileAsync(Guid userId, CancellationToken ct = default)
    {
        IReadOnlyList<MyProfile> rows = await SqlQuery.ListAsync(_connectionString, """
            SELECT pr.full_name, pr.email, pr.account_status,
                   ISNULL((SELECT TOP (1) r.role_name
                           FROM dbo.user_roles ur
                           JOIN dbo.roles r ON r.id = ur.role_id
                           WHERE ur.user_id = pr.id AND ur.revoked_at IS NULL AND r.active = 1
                           ORDER BY r.role_name), N'') AS role_name
            FROM dbo.profiles pr
            WHERE pr.id = @id;
            """,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = userId,
            r => new MyProfile(
                userId,
                r.GetString(0),
                r.GetString(1),
                r.GetString(2) == "active",
                r.GetString(3),
                false),
            LoadError,
            ct);

        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>Every employee profile with the role codes and names it currently holds.</summary>
    public async Task<IReadOnlyList<EmployeeRow>> ListEmployeesAsync(CancellationToken ct = default)
    {
        IReadOnlyList<(Guid Id, string Name, string Email, string Status)> profiles = await SqlQuery.ListAsync(
            _connectionString,
            "SELECT id, full_name, email, account_status FROM dbo.profiles ORDER BY full_name, email;",
            null,
            r => (r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3)),
            LoadError,
            ct);

        IReadOnlyList<LinkRow> links = await SqlQuery.ListAsync(
            _connectionString,
            """
            SELECT ur.user_id, r.role_code, r.role_name
            FROM dbo.user_roles ur
            JOIN dbo.roles r ON r.id = ur.role_id
            WHERE ur.revoked_at IS NULL
            ORDER BY r.role_name;
            """,
            null,
            r => new LinkRow(r.GetGuid(0), r.GetString(1), r.GetString(2)),
            LoadError,
            ct);

        return profiles.Select(p =>
        {
            var mine = links.Where(l => l.UserId == p.Id).ToList();
            return new EmployeeRow(
                p.Id,
                p.Name,
                p.Email,
                p.Status == "active",
                mine.Select(l => l.RoleCode).ToList(),
                mine.Count == 0 ? "No roles" : string.Join(", ", mine.Select(l => l.RoleName)));
        }).ToList();
    }

    public Task<IReadOnlyList<RoleRow>> ListRolesAsync(CancellationToken ct = default)
    {
        return SqlQuery.ListAsync(
            _connectionString,
            """
            SELECT r.id, r.role_code, r.role_name, r.active,
                   (SELECT COUNT(1) FROM dbo.user_roles ur
                      JOIN dbo.profiles p ON p.id = ur.user_id
                     WHERE ur.role_id = r.id AND ur.revoked_at IS NULL AND p.account_status = N'active'),
                   (SELECT COUNT(1) FROM dbo.role_permissions rp WHERE rp.role_id = r.id)
            FROM dbo.roles r
            ORDER BY r.role_name;
            """,
            null,
            r => new RoleRow(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.GetBoolean(3),
                r.GetInt32(4),
                r.GetInt32(5),
                r.GetString(1) == CeoRoleCode),
            LoadError,
            ct);
    }

    public Task<IReadOnlyList<RoleOption>> ListActiveRolesAsync(CancellationToken ct = default)
    {
        return SqlQuery.ListAsync(
            _connectionString,
            "SELECT id, role_code, role_name FROM dbo.roles WHERE active = 1 ORDER BY role_name;",
            null,
            r => new RoleOption(r.GetGuid(0), r.GetString(1), r.GetString(2)),
            LoadError,
            ct);
    }

    public async Task<RolePermissions?> GetRolePermissionsAsync(Guid roleId, CancellationToken ct = default)
    {
        IReadOnlyList<(string Code, string Name)> header = await SqlQuery.ListAsync(
            _connectionString,
            "SELECT role_code, role_name FROM dbo.roles WHERE id = @id;",
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = roleId,
            r => (r.GetString(0), r.GetString(1)),
            LoadError,
            ct);

        if (header.Count == 0)
        {
            return null;
        }

        IReadOnlyList<PermissionRow> permissions = await SqlQuery.ListAsync(
            _connectionString,
            """
            SELECT p.permission_code, ISNULL(p.description, N''),
                   CASE WHEN rp.role_id IS NULL THEN 0 ELSE 1 END
            FROM dbo.permissions p
            LEFT JOIN dbo.role_permissions rp ON rp.permission_id = p.id AND rp.role_id = @id
            ORDER BY p.permission_code;
            """,
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = roleId,
            r => new PermissionRow(r.GetString(0), r.GetString(1), r.GetInt32(2) == 1),
            LoadError,
            ct);

        return new RolePermissions(roleId, header[0].Code, header[0].Name, header[0].Code == CeoRoleCode, permissions);
    }

    public Task<IReadOnlyList<SettingRow>> ListSettingsAsync(CancellationToken ct = default)
    {
        return SqlQuery.ListAsync(
            _connectionString,
            """
            SELECT s.[key], s.value, s.updated_at, pr.full_name
            FROM dbo.system_settings s
            LEFT JOIN dbo.profiles pr ON pr.id = s.updated_by
            ORDER BY s.[key];
            """,
            null,
            r => new SettingRow(
                r.GetString(0),
                r.GetString(1),
                r.GetFieldValue<DateTimeOffset>(2),
                r.IsDBNull(3) ? null : r.GetString(3)),
            LoadError,
            ct);
    }

    public async Task<string?> GetSettingValueAsync(string key, CancellationToken ct = default)
    {
        IReadOnlyList<string> rows = await SqlQuery.ListAsync(
            _connectionString,
            "SELECT value FROM dbo.system_settings WHERE [key] = @key;",
            p => p.Add("@key", SqlDbType.NVarChar, 200).Value = key,
            r => r.GetString(0),
            LoadError,
            ct);

        return rows.Count == 0 ? null : rows[0];
    }

    public Task<IReadOnlyList<ThresholdRow>> ListThresholdsAsync(CancellationToken ct = default)
    {
        return SqlQuery.ListAsync(
            _connectionString,
            """
            SELECT i.id, i.item_code, i.name, un.unit_code,
                   ISNULL(t.minimum_qty_base, 0), ISNULL(t.target_qty_base, 0), t.bulk_threshold_base, i.active
            FROM dbo.inventory_items i
            JOIN dbo.units_of_measure un ON un.id = i.base_unit_id
            LEFT JOIN dbo.inventory_thresholds t ON t.item_id = i.id
            ORDER BY i.name;
            """,
            null,
            r => new ThresholdRow(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetDecimal(4),
                r.GetDecimal(5),
                r.IsDBNull(6) ? (decimal?)null : r.GetDecimal(6),
                r.GetBoolean(7)),
            LoadError,
            ct);
    }

    /// <summary>The newest account events from the activity log, with the affected employee's name.</summary>
    public async Task<IReadOnlyList<AccountEventRow>> ListAccountEventsAsync(int limit, CancellationToken ct = default)
    {
        string inList = string.Join(",", AccountEventActions.Select(a => "N'" + a + "'"));

        IReadOnlyList<(string Action, DateTimeOffset At, string? Name, string? Metadata)> rows = await SqlQuery.ListAsync(
            _connectionString,
            $"""
            SELECT TOP (@limit) a.action, a.occurred_at, p.full_name, a.metadata
            FROM dbo.activity_logs a
            LEFT JOIN dbo.profiles p ON p.id = a.entity_id
            WHERE a.action IN ({inList})
            ORDER BY a.occurred_at DESC;
            """,
            p => p.Add("@limit", SqlDbType.Int).Value = limit,
            r => (r.GetString(0), r.GetFieldValue<DateTimeOffset>(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)),
            LoadError,
            ct);

        return rows.Select(r => new AccountEventRow(r.Action, r.At, r.Name, RolesFromMetadata(r.Metadata))).ToList();
    }

    /// <summary>True when the password matches the stored hash for the user.</summary>
    public async Task<bool> VerifyPasswordAsync(Guid userId, string password, CancellationToken ct = default)
    {
        IReadOnlyList<string?> rows = await SqlQuery.ListAsync(
            _connectionString,
            "SELECT password_hash FROM dbo.profiles WHERE id = @id;",
            p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = userId,
            r => r.IsDBNull(0) ? null : r.GetString(0),
            LoadError,
            ct);

        return rows.Count > 0 && rows[0] is { } hash && PasswordHasher.Verify(password, hash);
    }

    // ---------- accounts ----------

    /// <summary>Creates an active account with the given roles, in one transaction. The email must be unused (case ignored).</summary>
    public Task<Guid> CreateEmployeeAsync(Guid actorId, string fullName, string email, string password, IReadOnlyList<string> roleCodes, CancellationToken ct = default)
    {
        return WriteAsync(async (connection, transaction) =>
        {
            int existing = Convert.ToInt32(await ScalarAsync(connection, transaction,
                "SELECT COUNT(1) FROM dbo.profiles WHERE LOWER(email) = LOWER(@email);",
                p => p.AddWithValue("@email", email), ct), CultureInfo.InvariantCulture);

            if (existing > 0)
            {
                throw new DataAccessException("An account with this email already exists.");
            }

            Guid userId = Guid.NewGuid();

            await using (SqlCommand insert = Cmd(connection, transaction, """
                INSERT INTO dbo.profiles (id, full_name, email, password_hash, account_status)
                VALUES (@id, @name, @email, @hash, N'active');
                """))
            {
                insert.Parameters.AddWithValue("@id", userId);
                insert.Parameters.AddWithValue("@name", fullName);
                insert.Parameters.AddWithValue("@email", email);
                insert.Parameters.AddWithValue("@hash", PasswordHasher.Hash(password));
                await insert.ExecuteNonQueryAsync(ct);
            }

            foreach (string code in roleCodes.Distinct())
            {
                await GrantRoleAsync(connection, transaction, userId, code, actorId, ct);
            }

            await LogAsync(connection, transaction, actorId, "account_created", "profile", userId, RolesJson(roleCodes), ct);
            return userId;
        }, ct);
    }

    public Task<bool> UpdateEmployeeNameAsync(Guid userId, string fullName, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            await using SqlCommand update = Cmd(connection, transaction,
                "UPDATE dbo.profiles SET full_name = @name WHERE id = @id;");
            update.Parameters.AddWithValue("@name", fullName);
            update.Parameters.AddWithValue("@id", userId);

            if (await update.ExecuteNonQueryAsync(ct) == 0)
            {
                throw new DataAccessException("This account no longer exists.");
            }

            return true;
        }, ct);
    }

    /// <summary>Replaces an employee's roles. Roles not chosen are revoked, chosen roles are granted or restored. Logged as roles_changed.</summary>
    public Task<bool> SetEmployeeRolesAsync(Guid actorId, Guid targetId, IReadOnlyList<string> roleCodes, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            if (targetId == actorId
                && !roleCodes.Contains(CeoRoleCode)
                && await IsActiveCeoAsync(connection, transaction, actorId, ct))
            {
                throw new DataAccessException("You cannot remove the CEO role from your own account.");
            }

            await RequireExistingProfileAsync(connection, transaction, targetId, ct);

            // Revoke the roles that were not chosen (history is kept: revoked_at is set, not deleted)
            var parameterNames = roleCodes.Select((_, i) => "@c" + i).ToList();
            await using (SqlCommand revoke = Cmd(connection, transaction, $"""
                UPDATE ur
                SET ur.revoked_at = SYSDATETIMEOFFSET()
                FROM dbo.user_roles ur
                JOIN dbo.roles r ON r.id = ur.role_id
                WHERE ur.user_id = @userId
                  AND ur.revoked_at IS NULL
                  AND r.role_code NOT IN ({string.Join(",", parameterNames)});
                """))
            {
                revoke.Parameters.AddWithValue("@userId", targetId);
                for (int i = 0; i < roleCodes.Count; i++)
                {
                    revoke.Parameters.AddWithValue(parameterNames[i], roleCodes[i]);
                }

                await revoke.ExecuteNonQueryAsync(ct);
            }

            foreach (string code in roleCodes.Distinct())
            {
                await GrantRoleAsync(connection, transaction, targetId, code, actorId, ct);
            }

            await LogAsync(connection, transaction, actorId, "roles_changed", "profile", targetId, RolesJson(roleCodes), ct);
            return true;
        }, ct);
    }

    /// <summary>Activates or deactivates an account. Deactivating your own account or the last active CEO is refused.</summary>
    public Task<bool> SetEmployeeActiveAsync(Guid actorId, Guid targetId, bool active, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            if (!active)
            {
                if (targetId == actorId)
                {
                    throw new DataAccessException("You cannot deactivate your own account.");
                }

                if (await IsActiveCeoAsync(connection, transaction, targetId, ct)
                    && await CountActiveCeosAsync(connection, transaction, ct) <= 1)
                {
                    throw new DataAccessException("At least one active CEO must remain.");
                }
            }

            await using SqlCommand update = Cmd(connection, transaction, """
                UPDATE dbo.profiles
                SET account_status = @status,
                    deactivated_at = CASE WHEN @active = 1 THEN NULL ELSE SYSDATETIMEOFFSET() END
                WHERE id = @id;
                """);
            update.Parameters.AddWithValue("@status", active ? "active" : "inactive");
            update.Parameters.AddWithValue("@active", active ? 1 : 0);
            update.Parameters.AddWithValue("@id", targetId);

            if (await update.ExecuteNonQueryAsync(ct) == 0)
            {
                throw new DataAccessException("This account no longer exists.");
            }

            await LogAsync(connection, transaction, actorId, active ? "account_activated" : "account_deactivated", "profile", targetId, null, ct);
            return true;
        }, ct);
    }

    /// <summary>A manager sets another employee's password. Your own password is changed through My Profile instead (migration 039).</summary>
    public Task<bool> ResetEmployeePasswordAsync(Guid actorId, Guid targetId, string password, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            if (targetId == actorId)
            {
                throw new DataAccessException("Use My Profile to change your own password.");
            }

            await using SqlCommand update = Cmd(connection, transaction,
                "UPDATE dbo.profiles SET password_hash = @hash WHERE id = @id;");
            update.Parameters.AddWithValue("@hash", PasswordHasher.Hash(password));
            update.Parameters.AddWithValue("@id", targetId);

            if (await update.ExecuteNonQueryAsync(ct) == 0)
            {
                throw new DataAccessException("This account no longer exists.");
            }

            await LogAsync(connection, transaction, actorId, "password_changed_by_ceo", "profile", targetId, "{}", ct);
            return true;
        }, ct);
    }

    public Task<bool> ChangeOwnPasswordAsync(Guid userId, string password, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            await using SqlCommand update = Cmd(connection, transaction,
                "UPDATE dbo.profiles SET password_hash = @hash WHERE id = @id;");
            update.Parameters.AddWithValue("@hash", PasswordHasher.Hash(password));
            update.Parameters.AddWithValue("@id", userId);
            return await update.ExecuteNonQueryAsync(ct) > 0;
        }, ct);
    }

    // ---------- roles and permissions ----------

    /// <summary>Creates an active role with no permissions. The code must be unused.</summary>
    public Task<Guid> CreateRoleAsync(Guid actorId, string code, string name, CancellationToken ct = default)
    {
        return WriteAsync(async (connection, transaction) =>
        {
            int existing = Convert.ToInt32(await ScalarAsync(connection, transaction,
                "SELECT COUNT(1) FROM dbo.roles WHERE role_code = @code;",
                p => p.AddWithValue("@code", code), ct), CultureInfo.InvariantCulture);

            if (existing > 0)
            {
                throw new DataAccessException("A role with this code already exists. Use a different name.");
            }

            Guid roleId = Guid.NewGuid();

            await using (SqlCommand insert = Cmd(connection, transaction, """
                INSERT INTO dbo.roles (id, role_code, role_name, active) VALUES (@id, @code, @name, 1);
                """))
            {
                insert.Parameters.AddWithValue("@id", roleId);
                insert.Parameters.AddWithValue("@code", code);
                insert.Parameters.AddWithValue("@name", name);
                await insert.ExecuteNonQueryAsync(ct);
            }

            await LogAsync(connection, transaction, actorId, "role_created", "role", roleId, JsonSerializer.Serialize(new { code }), ct);
            return roleId;
        }, ct);
    }

    /// <summary>
    /// Replaces the permissions of one role. The CEO role always keeps every permission. A role cannot lose manage_roles
    /// unless another active role keeps it, so the permission matrix can always be managed.
    /// </summary>
    public Task<bool> SaveRolePermissionsAsync(Guid actorId, Guid roleId, IReadOnlyList<string> codes, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            string? roleCode = await ScalarAsync(connection, transaction,
                "SELECT role_code FROM dbo.roles WHERE id = @id;",
                p => p.AddWithValue("@id", roleId), ct) as string;

            if (roleCode is null)
            {
                throw new DataAccessException("This role no longer exists.");
            }

            IReadOnlyList<string> target = roleCode == CeoRoleCode
                ? await AllPermissionCodesAsync(connection, transaction, ct)
                : codes.Distinct().ToList();

            if (!target.Contains(ManageRolesCode))
            {
                int keepers = Convert.ToInt32(await ScalarAsync(connection, transaction, """
                    SELECT COUNT(1)
                    FROM dbo.role_permissions rp
                    JOIN dbo.permissions p ON p.id = rp.permission_id
                    JOIN dbo.roles r ON r.id = rp.role_id
                    WHERE p.permission_code = N'manage_roles' AND r.active = 1 AND rp.role_id <> @id;
                    """, p => p.AddWithValue("@id", roleId), ct), CultureInfo.InvariantCulture);

                if (keepers == 0)
                {
                    throw new DataAccessException("At least one active role must keep the manage roles permission.");
                }
            }

            await using (SqlCommand clear = Cmd(connection, transaction, "DELETE FROM dbo.role_permissions WHERE role_id = @id;"))
            {
                clear.Parameters.AddWithValue("@id", roleId);
                await clear.ExecuteNonQueryAsync(ct);
            }

            foreach (string code in target)
            {
                await using SqlCommand grant = Cmd(connection, transaction, """
                    INSERT INTO dbo.role_permissions (role_id, permission_id)
                    SELECT @roleId, p.id FROM dbo.permissions p WHERE p.permission_code = @code;
                    """);
                grant.Parameters.AddWithValue("@roleId", roleId);
                grant.Parameters.AddWithValue("@code", code);

                if (await grant.ExecuteNonQueryAsync(ct) == 0)
                {
                    throw new DataAccessException("Unknown permission: " + code);
                }
            }

            await LogAsync(connection, transaction, actorId, "role_permissions_changed", "role", roleId,
                JsonSerializer.Serialize(new { permissions = target }), ct);
            return true;
        }, ct);
    }

    // ---------- system settings ----------

    /// <summary>Creates or replaces one system setting. The value must be valid JSON (also enforced by the table).</summary>
    public Task<bool> SaveSettingAsync(Guid actorId, string key, string jsonValue, CancellationToken ct = default)
    {
        return WriteAsync<bool>(async (connection, transaction) =>
        {
            await using SqlCommand merge = Cmd(connection, transaction, """
                MERGE dbo.system_settings AS target
                USING (SELECT @key AS [key]) AS source
                   ON target.[key] = source.[key]
                WHEN MATCHED THEN
                    UPDATE SET value = @value, updated_by = @actor, updated_at = SYSDATETIMEOFFSET()
                WHEN NOT MATCHED THEN
                    INSERT ([key], value, updated_by) VALUES (@key, @value, @actor);
                """);
            merge.Parameters.AddWithValue("@key", key);
            merge.Parameters.AddWithValue("@value", jsonValue);
            merge.Parameters.AddWithValue("@actor", actorId);
            await merge.ExecuteNonQueryAsync(ct);

            await LogAsync(connection, transaction, actorId, "setting_changed", "system_setting", null,
                JsonSerializer.Serialize(new { key }), ct);
            return true;
        }, ct);
    }

    // ---------- helpers ----------

    private static async Task GrantRoleAsync(SqlConnection connection, SqlTransaction transaction, Guid userId, string roleCode, Guid actorId, CancellationToken ct)
    {
        await using SqlCommand grant = Cmd(connection, transaction, """
            MERGE dbo.user_roles AS target
            USING (SELECT @userId AS user_id, r.id AS role_id FROM dbo.roles r WHERE r.role_code = @code AND r.active = 1) AS source
               ON target.user_id = source.user_id AND target.role_id = source.role_id
            WHEN MATCHED AND target.revoked_at IS NOT NULL THEN
                UPDATE SET revoked_at = NULL, assigned_by = @actor, assigned_at = SYSDATETIMEOFFSET()
            WHEN NOT MATCHED THEN
                INSERT (user_id, role_id, assigned_by) VALUES (source.user_id, source.role_id, @actor)
            ;
            """);
        grant.Parameters.AddWithValue("@userId", userId);
        grant.Parameters.AddWithValue("@code", roleCode);
        grant.Parameters.AddWithValue("@actor", actorId);

        // Zero rows means the role code does not exist or is inactive (an existing active grant changes nothing and also returns 0 when unchanged).
        int changed = await grant.ExecuteNonQueryAsync(ct);
        if (changed == 0)
        {
            bool exists = Convert.ToInt32(await ScalarAsync(connection, transaction,
                "SELECT COUNT(1) FROM dbo.roles WHERE role_code = @code AND active = 1;",
                p => p.AddWithValue("@code", roleCode), ct), CultureInfo.InvariantCulture) > 0;

            if (!exists)
            {
                throw new DataAccessException("Unknown or inactive role: " + roleCode);
            }
        }
    }

    private static async Task<bool> IsActiveCeoAsync(SqlConnection connection, SqlTransaction transaction, Guid userId, CancellationToken ct)
    {
        int count = Convert.ToInt32(await ScalarAsync(connection, transaction, """
            SELECT COUNT(1)
            FROM dbo.user_roles ur
            JOIN dbo.roles r ON r.id = ur.role_id
            JOIN dbo.profiles p ON p.id = ur.user_id
            WHERE ur.user_id = @id AND r.role_code = N'ceo' AND r.active = 1
              AND ur.revoked_at IS NULL AND p.account_status = N'active';
            """, p => p.AddWithValue("@id", userId), ct), CultureInfo.InvariantCulture);

        return count > 0;
    }

    private static async Task<int> CountActiveCeosAsync(SqlConnection connection, SqlTransaction transaction, CancellationToken ct)
    {
        return Convert.ToInt32(await ScalarAsync(connection, transaction, """
            SELECT COUNT(DISTINCT ur.user_id)
            FROM dbo.user_roles ur
            JOIN dbo.roles r ON r.id = ur.role_id
            JOIN dbo.profiles p ON p.id = ur.user_id
            WHERE r.role_code = N'ceo' AND r.active = 1
              AND ur.revoked_at IS NULL AND p.account_status = N'active';
            """, null, ct), CultureInfo.InvariantCulture);
    }

    private static async Task RequireExistingProfileAsync(SqlConnection connection, SqlTransaction transaction, Guid userId, CancellationToken ct)
    {
        object? found = await ScalarAsync(connection, transaction,
            "SELECT 1 FROM dbo.profiles WHERE id = @id;",
            p => p.AddWithValue("@id", userId), ct);

        if (found is null)
        {
            throw new DataAccessException("This account no longer exists.");
        }
    }

    private static async Task<IReadOnlyList<string>> AllPermissionCodesAsync(SqlConnection connection, SqlTransaction transaction, CancellationToken ct)
    {
        var codes = new List<string>();

        await using SqlCommand command = Cmd(connection, transaction, "SELECT permission_code FROM dbo.permissions;");
        await using SqlDataReader reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            codes.Add(reader.GetString(0));
        }

        return codes;
    }

    private static string RolesJson(IEnumerable<string> roleCodes)
    {
        return JsonSerializer.Serialize(new { roles = roleCodes.Distinct().ToArray() });
    }

    private static string? RolesFromMetadata(string? metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(metadata);
            if (document.RootElement.TryGetProperty("roles", out JsonElement roles) && roles.ValueKind == JsonValueKind.Array)
            {
                return string.Join(", ", roles.EnumerateArray().Select(r => r.GetString()).Where(r => r is not null));
            }
        }
        catch (JsonException)
        {
            // Not role metadata; show nothing.
        }

        return null;
    }

    private static async Task LogAsync(SqlConnection connection, SqlTransaction transaction, Guid actorId, string action, string entityType, Guid? entityId, string? metadata, CancellationToken ct)
    {
        await using SqlCommand log = Cmd(connection, transaction, """
            INSERT INTO dbo.activity_logs (actor_id, action, entity_type, entity_id, metadata)
            VALUES (@actor, @action, @entityType, @entityId, @metadata);
            """);
        log.Parameters.AddWithValue("@actor", actorId);
        log.Parameters.AddWithValue("@action", action);
        log.Parameters.AddWithValue("@entityType", entityType);
        log.Parameters.AddWithValue("@entityId", (object?)entityId ?? DBNull.Value);
        log.Parameters.AddWithValue("@metadata", (object?)metadata ?? DBNull.Value);
        await log.ExecuteNonQueryAsync(ct);
    }

    private static async Task<object?> ScalarAsync(SqlConnection connection, SqlTransaction transaction, string sql, Action<SqlParameterCollection>? add, CancellationToken ct)
    {
        await using SqlCommand command = Cmd(connection, transaction, sql);
        add?.Invoke(command.Parameters);
        return await command.ExecuteScalarAsync(ct);
    }

    private static SqlCommand Cmd(SqlConnection connection, SqlTransaction transaction, string sql)
    {
        return new SqlCommand(sql, connection, transaction);
    }

    /// <summary>Runs one unit of work in a transaction. Commits on success, rolls back on any failure.</summary>
    private async Task<T> WriteAsync<T>(Func<SqlConnection, SqlTransaction, Task<T>> work, CancellationToken ct)
    {
        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(ct);

            await using SqlTransaction transaction = connection.BeginTransaction();

            try
            {
                T result = await work(connection, transaction);
                await transaction.CommitAsync(ct);
                return result;
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
        }
        catch (SqlException ex)
        {
            throw new DataAccessException(SaveError, ex);
        }
    }
}
