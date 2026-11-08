using EnviroWatch.Identity.Api.Domain.SubscriptionSync;
using Npgsql;

namespace EnviroWatch.Identity.Api.Data;

public sealed class PostgresSnapshotOutbox : ISnapshotOutbox
{
    private readonly NpgsqlDataSource _db;

    public PostgresSnapshotOutbox(NpgsqlDataSource db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<PendingUser>> ReadPendingAsync(int limit, CancellationToken ct)
    {
        // MỘT câu lệnh = một ảnh MVCC ở READ COMMITTED, nên version và subscription luôn khớp nhau (design §2.1). Không khóa dòng:
        // publisher gọi broker ngay sau đó, giữ khóa users trong lúc ấy sẽ bắt API của chính người đó phải chờ.
        await using var cmd = _db.CreateCommand(
            """
            SELECT u.id, u.email, u.display_name, u.status, u.version, s.region_id, s.min_severity, s.rule_ids, s.enabled
              FROM (SELECT id, email, display_name, status, version
                      FROM users
                     WHERE published_version < version
                     ORDER BY id
                     LIMIT @limit) u
              LEFT JOIN subscriptions s ON s.user_id = u.id
             ORDER BY u.id
            """);
        cmd.Parameters.AddWithValue("limit", limit);

        var result = new List<PendingUser>();
        List<PendingSubscription>? current = null;
        var currentId = Guid.Empty;

        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var id = r.GetGuid(0);
            if (current is null || id != currentId)
            {
                current = [];
                currentId = id;
                result.Add(new PendingUser(id, r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4), current));
            }

            // LEFT JOIN: user chưa có subscription nào cho một dòng toàn NULL ở phần phải.
            if (!r.IsDBNull(5))
            {
                current.Add(new PendingSubscription(
                    r.GetGuid(5), r.GetString(6), r.IsDBNull(7) ? null : r.GetFieldValue<Guid[]>(7), r.GetBoolean(8)));
            }
        }

        return result;
    }

    public async Task MarkPublishedAsync(Guid userId, long version, CancellationToken ct)
    {
        // "AND published_version < @v": hai publisher chạy chồng cũng không kéo lùi; tệ nhất là gửi trùng, Notification tự bỏ qua.
        await using var cmd = _db.CreateCommand("UPDATE users SET published_version = @v WHERE id = @id AND published_version < @v");
        cmd.Parameters.Add(Sql.Uuid("id", userId));
        cmd.Parameters.AddWithValue("v", version);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<long> CountPendingAsync(CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand("SELECT count(*) FROM users WHERE published_version < version");
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }
}
