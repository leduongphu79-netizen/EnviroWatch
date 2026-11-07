using EnviroWatch.Identity.Api.Domain;
using Npgsql;

namespace EnviroWatch.Identity.Api.Data;

public sealed class PostgresRefreshTokenStore : IRefreshTokenStore
{
    private const string Columns =
        "id, user_id, family_id, token_hash, created_at, expires_at, family_expires_at, revoked_at, revoked_reason";

    private readonly NpgsqlDataSource _db;

    public PostgresRefreshTokenStore(NpgsqlDataSource db)
    {
        _db = db;
    }

    public async Task CreateAsync(RefreshTokenRecord t, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            $"INSERT INTO refresh_tokens ({Columns}) VALUES (@id, @user, @family, @hash, @created, @expires, @familyExpires, NULL, NULL)");
        cmd.Parameters.Add(Sql.Uuid("id", t.Id));
        cmd.Parameters.Add(Sql.Uuid("user", t.UserId));
        cmd.Parameters.Add(Sql.Uuid("family", t.FamilyId));
        cmd.Parameters.Add(Sql.Bytes("hash", t.TokenHash));
        cmd.Parameters.Add(Sql.Time("created", t.CreatedAt));
        cmd.Parameters.Add(Sql.Time("expires", t.ExpiresAt));
        cmd.Parameters.Add(Sql.Time("familyExpires", t.FamilyExpiresAt));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<RefreshTokenRecord?> FindAsync(byte[] tokenHash, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand($"SELECT {Columns} FROM refresh_tokens WHERE token_hash = @hash");
        cmd.Parameters.Add(Sql.Bytes("hash", tokenHash));
        return await SingleAsync(cmd, ct);
    }

    public async Task<RefreshTokenRecord?> RotateAsync(
        byte[] presentedHash, Guid newId, byte[] newHash, DateTimeOffset now, TimeSpan slidingLifetime, CancellationToken ct)
    {
        // MỘT câu lệnh: UPDATE khóa dòng cũ; yêu cầu song song chờ khóa rồi đánh giá lại WHERE (revoked_at đã có) → 0 dòng →
        // không INSERT gì. Vì vậy một token chỉ xoay được đúng một lần.
        await using var cmd = _db.CreateCommand(
            $"""
            WITH old AS (
              UPDATE refresh_tokens
                 SET revoked_at = @now, revoked_reason = 'rotated'
               WHERE token_hash = @old AND revoked_at IS NULL AND expires_at > @now AND family_expires_at > @now
              RETURNING user_id, family_id, family_expires_at
            )
            INSERT INTO refresh_tokens ({Columns})
            SELECT @id, user_id, family_id, @new, @now, LEAST(@now + @sliding, family_expires_at), family_expires_at, NULL, NULL
              FROM old
            RETURNING {Columns}
            """);
        cmd.Parameters.Add(Sql.Bytes("old", presentedHash));
        cmd.Parameters.Add(Sql.Bytes("new", newHash));
        cmd.Parameters.Add(Sql.Uuid("id", newId));
        cmd.Parameters.Add(Sql.Time("now", now));
        cmd.Parameters.AddWithValue("sliding", slidingLifetime);
        return await SingleAsync(cmd, ct);
    }

    public Task<int> RevokeFamilyAsync(Guid familyId, string reason, DateTimeOffset now, CancellationToken ct) =>
        RevokeAsync("family_id = @target", familyId, reason, now, ct);

    public Task<int> RevokeAllForUserAsync(Guid userId, string reason, DateTimeOffset now, CancellationToken ct) =>
        RevokeAsync("user_id = @target", userId, reason, now, ct);

    public async Task<int> DeleteExpiredAsync(DateTimeOffset before, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand("DELETE FROM refresh_tokens WHERE expires_at < @before OR family_expires_at < @before");
        cmd.Parameters.Add(Sql.Time("before", before));
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<int> RevokeAsync(string where, Guid target, string reason, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            $"UPDATE refresh_tokens SET revoked_at = @now, revoked_reason = @reason WHERE {where} AND revoked_at IS NULL");
        cmd.Parameters.Add(Sql.Uuid("target", target));
        cmd.Parameters.Add(Sql.Text("reason", reason));
        cmd.Parameters.Add(Sql.Time("now", now));
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<RefreshTokenRecord?> SingleAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct))
        {
            return null;
        }

        return new RefreshTokenRecord(
            r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.GetFieldValue<byte[]>(3),
            r.GetTime(4), r.GetTime(5), r.GetTime(6), r.GetTimeOrNull(7), r.GetStringOrNull(8));
    }
}
