using EnviroWatch.Contracts.Regions;
using EnviroWatch.Notification.Worker.Domain;
using Npgsql;

namespace EnviroWatch.Notification.Worker.Data;

/// <summary>
/// Phase 1: ghi danh sách người đăng ký demo từ cấu hình vào <c>subscriptions</c> (<c>origin='seed'</c>).
/// </summary>
/// <remarks>
/// Upsert theo <c>(user_id, region_id)</c>; chỉ cập nhật dòng có <c>origin='seed'</c> (không bao giờ đè dữ
/// liệu từ Identity). Chỉ thêm / cập nhật, KHÔNG xóa — bỏ một dòng khỏi cấu hình không xóa đăng ký
/// trong DB; muốn tắt thì đặt <c>Enabled: false</c>. Phase 2: tắt seeder, thêm consumer event của Identity.
/// </remarks>
public sealed class SubscriptionSeeder
{
    private readonly NpgsqlDataSource _db;

    public SubscriptionSeeder(NpgsqlDataSource db)
    {
        _db = db;
    }

    /// <summary>Trả về số dòng được thêm hoặc cập nhật. Cấu hình phải đã qua <see cref="NotificationOptionsValidator"/>.</summary>
    public async Task<int> SeedAsync(IEnumerable<SeedSubscriptionOptions> items, DateTimeOffset now, CancellationToken ct)
    {
        var affected = 0;

        foreach (var s in items)
        {
            var region = RegionCatalog.FindBySlug(s.Region)
                ?? throw new InvalidOperationException($"Seed region '{TextSanitizer.ForLog(s.Region)}' không có trong RegionCatalog.");

            Guid[]? ruleIds = s.Rules is { Count: > 0 }
                ? s.Rules.Select(code => (AlertRuleDisplay.FindByCode(code)
                        ?? throw new InvalidOperationException($"Seed rule '{TextSanitizer.ForLog(code)}' không tồn tại.")).Id)
                    .ToArray()
                : null;

            await using var cmd = _db.CreateCommand(
                """
                INSERT INTO subscriptions
                  (id, user_id, email, display_name, region_id, min_severity, rule_ids, enabled, origin, created_at, updated_at)
                VALUES
                  (@id, @user, @email, @name, @region, @severity, @rules, @enabled, 'seed', @now, @now)
                ON CONFLICT ON CONSTRAINT ux_subscriptions_user_region DO UPDATE
                  SET email = EXCLUDED.email,
                      display_name = EXCLUDED.display_name,
                      min_severity = EXCLUDED.min_severity,
                      rule_ids = EXCLUDED.rule_ids,
                      enabled = EXCLUDED.enabled,
                      updated_at = EXCLUDED.updated_at
                  WHERE subscriptions.origin = 'seed'
                    AND (subscriptions.email, subscriptions.display_name, subscriptions.min_severity,
                         subscriptions.rule_ids, subscriptions.enabled)
                        IS DISTINCT FROM
                        (EXCLUDED.email, EXCLUDED.display_name, EXCLUDED.min_severity,
                         EXCLUDED.rule_ids, EXCLUDED.enabled)
                """);
            cmd.Parameters.AddWithValue("id", Guid.NewGuid());
            cmd.Parameters.AddWithValue("user", s.UserId);
            cmd.Parameters.AddWithValue("email", s.Email);
            cmd.Parameters.AddWithValue("name", TextSanitizer.Clean(s.Name, EmailRenderer.MaxNameLength));
            cmd.Parameters.AddWithValue("region", region.Id);
            cmd.Parameters.AddWithValue("severity", s.MinSeverity);
            cmd.Parameters.Add(new NpgsqlParameter("rules", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Uuid)
            {
                Value = (object?)ruleIds ?? DBNull.Value
            });
            cmd.Parameters.AddWithValue("enabled", s.Enabled);
            cmd.Parameters.AddWithValue("now", now.ToUniversalTime());

            affected += await cmd.ExecuteNonQueryAsync(ct);
        }

        return affected;
    }

    /// <summary>
    /// Tắt mọi dòng seed khi seed đã tắt (docs/subscription-sync-design.md §4.2): tắt cờ thôi chỉ dừng GHI, các dòng cũ vẫn <c>enabled</c> và vẫn
    /// nhận mail. Không xóa vì <c>notifications</c> có thể đang trỏ tới. Bật seed lại thì <see cref="SeedAsync"/> bật chúng lên.
    /// </summary>
    /// <returns>Số dòng vừa tắt.</returns>
    public async Task<int> RetireAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand("UPDATE subscriptions SET enabled = false, updated_at = @now WHERE origin = 'seed' AND enabled");
        cmd.Parameters.AddWithValue("now", now.ToUniversalTime());
        return await cmd.ExecuteNonQueryAsync(ct);
    }
}
