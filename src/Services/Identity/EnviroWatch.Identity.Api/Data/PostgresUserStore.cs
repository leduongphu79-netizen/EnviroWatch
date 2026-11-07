using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using Npgsql;

namespace EnviroWatch.Identity.Api.Data;

public sealed class PostgresUserStore : IUserStore
{
    private const string Columns =
        "id, email, display_name, password_hash, role, status, token_version, version, created_at, updated_at, disabled_at, disabled_by, disabled_reason";

    private readonly NpgsqlDataSource _db;

    public PostgresUserStore(NpgsqlDataSource db)
    {
        _db = db;
    }

    public async Task<bool> TryCreateAsync(UserAccount u, CancellationToken ct)
    {
        // ON CONFLICT thay vì SELECT trước: hai đăng ký song song cùng email thì đúng một dòng được chèn. Không bắt 23505 để
        // khỏi phụ thuộc message lỗi (Npgsql vốn đã che Detail chứa email nếu không bật Include Error Detail).
        await using var cmd = _db.CreateCommand(
            $"""
            INSERT INTO users ({Columns})
            VALUES (@id, @email, @name, @hash, @role, @status, @tv, @version, @created, @updated, NULL, NULL, NULL)
            ON CONFLICT ON CONSTRAINT ux_users_email DO NOTHING
            """);
        cmd.Parameters.Add(Sql.Uuid("id", u.Id));
        cmd.Parameters.Add(Sql.Text("email", u.Email));
        cmd.Parameters.Add(Sql.Text("name", u.DisplayName));
        cmd.Parameters.Add(Sql.Text("hash", u.PasswordHash));
        cmd.Parameters.Add(Sql.Text("role", u.Role));
        cmd.Parameters.Add(Sql.Text("status", u.Status));
        cmd.Parameters.AddWithValue("tv", u.TokenVersion);
        cmd.Parameters.AddWithValue("version", u.Version);
        cmd.Parameters.Add(Sql.Time("created", u.CreatedAt));
        cmd.Parameters.Add(Sql.Time("updated", u.UpdatedAt));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public Task<UserAccount?> FindByIdAsync(Guid id, CancellationToken ct) =>
        SingleAsync($"SELECT {Columns} FROM users WHERE id = @id", ct, Sql.Uuid("id", id));

    public Task<UserAccount?> FindByEmailAsync(string normalizedEmail, CancellationToken ct) =>
        SingleAsync($"SELECT {Columns} FROM users WHERE email = @email", ct, Sql.Text("email", normalizedEmail));

    public Task<UserAccount?> UpdateDisplayNameAsync(Guid id, string displayName, DateTimeOffset now, CancellationToken ct) =>
        SingleAsync(
            $"UPDATE users SET display_name = @name, version = version + 1, updated_at = @now WHERE id = @id RETURNING {Columns}",
            ct, Sql.Uuid("id", id), Sql.Text("name", displayName), Sql.Time("now", now));

    public async Task<bool> UpdatePasswordHashAsync(Guid id, string passwordHash, bool bumpTokenVersion, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            """
            UPDATE users
               SET password_hash = @hash,
                   token_version = token_version + CASE WHEN @bump THEN 1 ELSE 0 END,
                   updated_at = @now
             WHERE id = @id
            """);
        cmd.Parameters.Add(Sql.Uuid("id", id));
        cmd.Parameters.Add(Sql.Text("hash", passwordHash));
        cmd.Parameters.AddWithValue("bump", bumpTokenVersion);
        cmd.Parameters.Add(Sql.Time("now", now));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<UserAccount?> SetStatusAsync(Guid id, string status, Guid? changedBy, string? reason, DateTimeOffset now, CancellationToken ct)
    {
        // "AND status <> @status": đã ở trạng thái đó thì không đổi gì (không tăng token_version / version lần nữa).
        var changed = await SingleAsync(
            $"""
            UPDATE users
               SET status = @status,
                   disabled_at     = CASE WHEN @status = 'disabled' THEN @now    END,
                   disabled_by     = CASE WHEN @status = 'disabled' THEN @by     END,
                   disabled_reason = CASE WHEN @status = 'disabled' THEN @reason END,
                   token_version   = token_version + CASE WHEN @status = 'disabled' THEN 1 ELSE 0 END,
                   version         = version + 1,
                   updated_at      = @now
             WHERE id = @id AND status <> @status
            RETURNING {Columns}
            """,
            ct, Sql.Uuid("id", id), Sql.Text("status", status), Sql.Uuid("by", changedBy), Sql.Text("reason", reason), Sql.Time("now", now));

        return changed ?? await FindByIdAsync(id, ct);
    }

    public async Task<UserAccount?> SetRoleAsync(Guid id, string role, DateTimeOffset now, CancellationToken ct)
    {
        var changed = await SingleAsync(
            $"""
            UPDATE users SET role = @role, token_version = token_version + 1, updated_at = @now
             WHERE id = @id AND role <> @role
            RETURNING {Columns}
            """,
            ct, Sql.Uuid("id", id), Sql.Text("role", role), Sql.Time("now", now));

        return changed ?? await FindByIdAsync(id, ct);
    }

    public async Task<bool> BumpTokenVersionAsync(Guid id, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand("UPDATE users SET token_version = token_version + 1, updated_at = @now WHERE id = @id");
        cmd.Parameters.Add(Sql.Uuid("id", id));
        cmd.Parameters.Add(Sql.Time("now", now));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<UserPage> ListAsync(UserQuery query, CancellationToken ct)
    {
        const string Filter = "(@role IS NULL OR role = @role) AND (@status IS NULL OR status = @status)";

        await using var count = _db.CreateCommand($"SELECT count(*) FROM users WHERE {Filter}");
        count.Parameters.Add(Sql.Text("role", query.Role));
        count.Parameters.Add(Sql.Text("status", query.Status));
        var total = Convert.ToInt64(await count.ExecuteScalarAsync(ct));

        await using var cmd = _db.CreateCommand(
            $"SELECT {Columns} FROM users WHERE {Filter} ORDER BY created_at, id LIMIT @limit OFFSET @offset");
        cmd.Parameters.Add(Sql.Text("role", query.Role));
        cmd.Parameters.Add(Sql.Text("status", query.Status));
        cmd.Parameters.AddWithValue("limit", query.PageSize);
        cmd.Parameters.AddWithValue("offset", (long)(query.Page - 1) * query.PageSize);

        var items = new List<UserAccount>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            items.Add(Read(reader));
        }

        return new UserPage(items, query.Page, query.PageSize, total);
    }

    private async Task<UserAccount?> SingleAsync(string sql, CancellationToken ct, params NpgsqlParameter[] parameters)
    {
        await using var cmd = _db.CreateCommand(sql);
        cmd.Parameters.AddRange(parameters);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Read(reader) : null;
    }

    private static UserAccount Read(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5),
        r.GetInt32(6), r.GetInt64(7), r.GetTime(8), r.GetTime(9), r.GetTimeOrNull(10), r.GetGuidOrNull(11), r.GetStringOrNull(12));
}
