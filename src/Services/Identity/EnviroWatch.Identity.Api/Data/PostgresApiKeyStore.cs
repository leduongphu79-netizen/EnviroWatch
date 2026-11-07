using EnviroWatch.Identity.Api.Domain.ApiKeys;
using Npgsql;
using NpgsqlTypes;

namespace EnviroWatch.Identity.Api.Data;

public sealed class PostgresApiKeyStore : IApiKeyStore
{
    private const string Columns = "id, user_id, key_id, secret_hash, name, scopes, created_at, last_used_at, revoked_at";

    private readonly NpgsqlDataSource _db;

    public PostgresApiKeyStore(NpgsqlDataSource db)
    {
        _db = db;
    }

    public async Task<bool> TryCreateAsync(ApiKey key, int maxActive, CancellationToken ct)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        // Khóa dòng user: "đếm rồi chèn" của cùng một người chạy tuần tự.
        await using (var lockUser = new NpgsqlCommand("SELECT 1 FROM users WHERE id = @user FOR UPDATE", conn, tx))
        {
            lockUser.Parameters.Add(Sql.Uuid("user", key.UserId));
            if (await lockUser.ExecuteScalarAsync(ct) is null)
            {
                return false;
            }
        }

        await using (var count = new NpgsqlCommand("SELECT count(*) FROM api_keys WHERE user_id = @user AND revoked_at IS NULL", conn, tx))
        {
            count.Parameters.Add(Sql.Uuid("user", key.UserId));
            if (Convert.ToInt64(await count.ExecuteScalarAsync(ct)) >= maxActive)
            {
                return false;
            }
        }

        await using (var insert = new NpgsqlCommand(
            $"INSERT INTO api_keys ({Columns}) VALUES (@id, @user, @keyId, @hash, @name, @scopes, @created, NULL, NULL)", conn, tx))
        {
            insert.Parameters.Add(Sql.Uuid("id", key.Id));
            insert.Parameters.Add(Sql.Uuid("user", key.UserId));
            insert.Parameters.Add(Sql.Text("keyId", key.KeyId));
            insert.Parameters.Add(Sql.Bytes("hash", key.SecretHash));
            insert.Parameters.Add(Sql.Text("name", key.Name));
            insert.Parameters.Add(new NpgsqlParameter("scopes", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = key.Scopes.ToArray() });
            insert.Parameters.Add(Sql.Time("created", key.CreatedAt));
            await insert.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<ApiKey>> ListAsync(Guid userId, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand($"SELECT {Columns} FROM api_keys WHERE user_id = @user ORDER BY created_at, id");
        cmd.Parameters.Add(Sql.Uuid("user", userId));
        var list = new List<ApiKey>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(Read(r));
        }

        return list;
    }

    public async Task<bool> RevokeAsync(Guid userId, Guid id, DateTimeOffset now, CancellationToken ct)
    {
        // COALESCE giữ mốc thu hồi đầu tiên; vẫn trả về 1 dòng nên thu hồi lại là idempotent (204), còn key của người khác là 0 dòng (404).
        await using var cmd = _db.CreateCommand(
            "UPDATE api_keys SET revoked_at = COALESCE(revoked_at, @now) WHERE id = @id AND user_id = @user");
        cmd.Parameters.Add(Sql.Uuid("id", id));
        cmd.Parameters.Add(Sql.Uuid("user", userId));
        cmd.Parameters.Add(Sql.Time("now", now));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<ApiKey?> FindByKeyIdAsync(string keyId, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand($"SELECT {Columns} FROM api_keys WHERE key_id = @keyId");
        cmd.Parameters.Add(Sql.Text("keyId", keyId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    private static ApiKey Read(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetFieldValue<byte[]>(3), r.GetString(4), r.GetFieldValue<string[]>(5),
        r.GetTime(6), r.GetTimeOrNull(7), r.GetTimeOrNull(8));
}
