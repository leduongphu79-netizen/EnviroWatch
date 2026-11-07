using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Subscriptions;
using Npgsql;

namespace EnviroWatch.Identity.Api.Data;

public sealed class PostgresSubscriptionStore : ISubscriptionStore
{
    private const string Columns = "id, user_id, region_id, min_severity, rule_ids, enabled, created_at, updated_at";

    private readonly NpgsqlDataSource _db;

    public PostgresSubscriptionStore(NpgsqlDataSource db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<UserSubscription>> ListAsync(Guid userId, CancellationToken ct)
    {
        // WHERE user_id = @user là ranh giới chống IDOR: mọi đọc đều lọc theo người gọi.
        await using var cmd = _db.CreateCommand($"SELECT {Columns} FROM subscriptions WHERE user_id = @user ORDER BY created_at, region_id");
        cmd.Parameters.Add(Sql.Uuid("user", userId));
        var list = new List<UserSubscription>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(Read(r));
        }

        return list;
    }

    public async Task<UpsertOutcome> UpsertAsync(
        Guid userId, Guid regionId, string minSeverity, IReadOnlyList<Guid>? ruleIds, bool enabled,
        int maxPerUser, DateTimeOffset now, CancellationToken ct)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        // Khóa dòng user: hai PUT song song của cùng một người chạy tuần tự, nên "đếm rồi chèn" không vượt giới hạn.
        await using (var lockUser = new NpgsqlCommand("SELECT 1 FROM users WHERE id = @user FOR UPDATE", conn, tx))
        {
            lockUser.Parameters.Add(Sql.Uuid("user", userId));
            if (await lockUser.ExecuteScalarAsync(ct) is null)
            {
                return new UpsertOutcome(UpsertStatus.UserMissing, null);
            }
        }

        UserSubscription? row;
        await using (var update = new NpgsqlCommand(
            $"""
            UPDATE subscriptions SET min_severity = @severity, rule_ids = @rules, enabled = @enabled, updated_at = @now
             WHERE user_id = @user AND region_id = @region
            RETURNING {Columns}
            """, conn, tx))
        {
            AddValues(update, userId, regionId, minSeverity, ruleIds, enabled, now);
            row = await SingleAsync(update, ct);
        }

        var status = UpsertStatus.Updated;
        if (row is null)
        {
            await using (var count = new NpgsqlCommand("SELECT count(*) FROM subscriptions WHERE user_id = @user", conn, tx))
            {
                count.Parameters.Add(Sql.Uuid("user", userId));
                if (Convert.ToInt64(await count.ExecuteScalarAsync(ct)) >= maxPerUser)
                {
                    return new UpsertOutcome(UpsertStatus.LimitReached, null);
                }
            }

            await using var insert = new NpgsqlCommand(
                $"""
                INSERT INTO subscriptions ({Columns})
                VALUES (@id, @user, @region, @severity, @rules, @enabled, @now, @now)
                RETURNING {Columns}
                """, conn, tx);
            insert.Parameters.Add(Sql.Uuid("id", Guid.NewGuid()));
            AddValues(insert, userId, regionId, minSeverity, ruleIds, enabled, now);
            row = await SingleAsync(insert, ct);
            status = UpsertStatus.Created;
        }

        await using (var bump = new NpgsqlCommand("UPDATE users SET version = version + 1 WHERE id = @user", conn, tx))
        {
            bump.Parameters.Add(Sql.Uuid("user", userId));
            await bump.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return new UpsertOutcome(status, row);
    }

    public async Task<bool> DeleteAsync(Guid userId, Guid regionId, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            """
            WITH deleted AS (
              DELETE FROM subscriptions WHERE user_id = @user AND region_id = @region RETURNING user_id
            )
            UPDATE users SET version = version + 1 WHERE id IN (SELECT user_id FROM deleted)
            """);
        cmd.Parameters.Add(Sql.Uuid("user", userId));
        cmd.Parameters.Add(Sql.Uuid("region", regionId));
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    private static void AddValues(
        NpgsqlCommand cmd, Guid userId, Guid regionId, string minSeverity, IReadOnlyList<Guid>? ruleIds, bool enabled, DateTimeOffset now)
    {
        cmd.Parameters.Add(Sql.Uuid("user", userId));
        cmd.Parameters.Add(Sql.Uuid("region", regionId));
        cmd.Parameters.Add(Sql.Text("severity", minSeverity));
        cmd.Parameters.Add(Sql.UuidArray("rules", ruleIds));
        cmd.Parameters.AddWithValue("enabled", enabled);
        cmd.Parameters.Add(Sql.Time("now", now));
    }

    private static async Task<UserSubscription?> SingleAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    private static UserSubscription Read(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.GetString(3),
        r.IsDBNull(4) ? null : r.GetFieldValue<Guid[]>(4),
        r.GetBoolean(5), r.GetTime(6), r.GetTime(7));
}
