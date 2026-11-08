using EnviroWatch.Notification.Worker.Domain.SubscriptionSync;
using Npgsql;
using NpgsqlTypes;

namespace EnviroWatch.Notification.Worker.Data;

/// <summary>
/// Áp snapshot lên read model (docs/subscription-sync-design.md §3.3), bốn bước trong MỘT giao dịch.
/// </summary>
/// <remarks>
/// Không bao giờ <c>DELETE</c> ở <c>subscriptions</c>: <c>notifications.subscription_id</c> là khóa ngoại <c>NO ACTION</c>, và cooldown
/// tính theo <c>subscription.Id</c>; xóa rồi tạo lại sẽ lỗi FK hoặc cho người dùng né được cooldown.
/// </remarks>
public sealed class PostgresSubscriptionSyncStore : ISubscriptionSyncStore
{
    private readonly NpgsqlDataSource _db;

    public PostgresSubscriptionSyncStore(NpgsqlDataSource db)
    {
        _db = db;
    }

    public async Task<SyncOutcome> ApplyAsync(SubscriptionSyncPlan plan, DateTimeOffset now, CancellationToken ct)
    {
        var at = now.ToUniversalTime();
        var regions = plan.Entries.Select(e => e.RegionId).ToArray();

        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        // (1) Cổng Version: nguyên tử, và khóa theo user nên hai snapshot của cùng một người không đan xen. "<" nghiêm ngặt: bằng nhau là giao lại.
        await using (var gate = new NpgsqlCommand(
            """
            INSERT INTO subscription_sync_state (user_id, version, updated_at) VALUES (@user, @version, @now)
            ON CONFLICT (user_id) DO UPDATE SET version = EXCLUDED.version, updated_at = EXCLUDED.updated_at
              WHERE subscription_sync_state.version < EXCLUDED.version
            RETURNING version
            """, conn, tx))
        {
            gate.Parameters.AddWithValue("user", plan.UserId);
            gate.Parameters.AddWithValue("version", plan.Version);
            gate.Parameters.AddWithValue("now", at);
            if (await gate.ExecuteScalarAsync(ct) is null)
            {
                return SyncOutcome.Stale;
            }
        }

        // (2) Có dòng rồi thì GIỮ id. WHERE origin: đối xứng với seeder, hai bên không bao giờ đè dữ liệu của nhau.
        foreach (var entry in plan.Entries)
        {
            await using var upsert = new NpgsqlCommand(
                """
                INSERT INTO subscriptions
                  (id, user_id, email, display_name, region_id, min_severity, rule_ids, enabled, origin, created_at, updated_at)
                VALUES
                  (@id, @user, @email, @name, @region, @severity, @rules, true, 'identity', @now, @now)
                ON CONFLICT ON CONSTRAINT ux_subscriptions_user_region DO UPDATE
                  SET email = EXCLUDED.email, display_name = EXCLUDED.display_name, min_severity = EXCLUDED.min_severity,
                      rule_ids = EXCLUDED.rule_ids, enabled = true, updated_at = EXCLUDED.updated_at
                  WHERE subscriptions.origin = 'identity'
                """, conn, tx);
            upsert.Parameters.AddWithValue("id", Guid.NewGuid());
            upsert.Parameters.AddWithValue("user", plan.UserId);
            upsert.Parameters.AddWithValue("email", plan.Email!);
            upsert.Parameters.AddWithValue("name", plan.DisplayName);
            upsert.Parameters.AddWithValue("region", entry.RegionId);
            upsert.Parameters.AddWithValue("severity", entry.MinSeverity);
            upsert.Parameters.Add(new NpgsqlParameter("rules", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
            {
                Value = (object?)entry.RuleIds?.ToArray() ?? DBNull.Value,
            });
            upsert.Parameters.AddWithValue("now", at);
            await upsert.ExecuteNonQueryAsync(ct);
        }

        // (3) Về hưu: tắt và xóa dữ liệu cá nhân, GIỮ dòng. Mảng rỗng thì "<> ALL" đúng với mọi dòng, tức về hưu tất cả.
        int retired;
        await using (var retire = new NpgsqlCommand(
            """
            UPDATE subscriptions SET enabled = false, email = '', display_name = '', updated_at = @now
             WHERE user_id = @user AND origin = 'identity' AND region_id <> ALL(@regions) AND (enabled OR email <> '')
            """, conn, tx))
        {
            retire.Parameters.AddWithValue("user", plan.UserId);
            retire.Parameters.AddWithValue("regions", regions);
            retire.Parameters.AddWithValue("now", at);
            retired = await retire.ExecuteNonQueryAsync(ct);
        }

        // (4) Sweeper có thể gửi lại tới 6 giờ sau; người đã hủy hoặc bị khóa không được nhận mail muộn. 'sending' đang gửi, không thu hồi được.
        int cancelled;
        await using (var cancel = new NpgsqlCommand(
            """
            UPDATE notification_deliveries d SET status = 'abandoned', detail = 'subscription-sync: recipient no longer subscribed'
              FROM notifications n
             WHERE n.id = d.notification_id AND n.user_id = @user AND n.region_id <> ALL(@regions) AND d.status IN ('pending','failed')
            """, conn, tx))
        {
            cancel.Parameters.AddWithValue("user", plan.UserId);
            cancel.Parameters.AddWithValue("regions", regions);
            cancelled = await cancel.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return new SyncOutcome(true, retired, cancelled);
    }
}
