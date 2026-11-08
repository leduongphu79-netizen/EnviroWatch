using EnviroWatch.Notification.Worker.Domain.Inbox;
using Npgsql;
using NpgsqlTypes;

namespace EnviroWatch.Notification.Worker.Tests.Infrastructure;

/// <summary>Dòng thông báo mẫu cho test API đọc.</summary>
public static class InboxData
{
    public const string DefaultPayload = """{"advice":"Stay in.","conditions":[{"metric":"aqi","value":162,"threshold":151,"comparator":">="}]}""";

    public static InboxEntry Entry(DateTimeOffset createdAt, string? payload = null, Guid? region = null, Guid? rule = null, Guid? id = null, DateTimeOffset? readAt = null) => new(
        id ?? Guid.NewGuid(),
        region ?? TestData.Hanoi.Id,
        rule ?? TestData.AqiUnhealthy,
        "single",
        "warning",
        "[EnviroWatch] WARNING: Unhealthy air quality in Hanoi",
        "Unhealthy air quality has been detected in Hanoi, Vietnam.",
        payload ?? DefaultPayload,
        createdAt.AddMinutes(-1),
        createdAt,
        readAt);

    /// <summary>Ghi thẳng một dòng (kèm subscription để thỏa FK) vào database test.</summary>
    public static async Task InsertAsync(NpgsqlDataSource db, Guid userId, InboxEntry e)
    {
        await using var sub = db.CreateCommand(
            """
            INSERT INTO subscriptions (id, user_id, email, display_name, region_id, min_severity, origin)
            VALUES (@id, @user, @email, '', @region, 'warning', 'identity')
            ON CONFLICT ON CONSTRAINT ux_subscriptions_user_region DO NOTHING
            """);
        sub.Parameters.AddWithValue("id", Guid.NewGuid());
        sub.Parameters.AddWithValue("user", userId);
        sub.Parameters.AddWithValue("email", $"inbox-{userId:N}@test.invalid");
        sub.Parameters.AddWithValue("region", e.RegionId);
        await sub.ExecuteNonQueryAsync();

        await using var cmd = db.CreateCommand(
            """
            INSERT INTO notifications (id, user_id, subscription_id, region_id, rule_id, alert_since, kind, severity, title, body, payload, created_at, read_at)
            SELECT @id, @user, s.id, @region, @rule, @since, @kind, @severity, @title, @body, @payload, @created, @read
            FROM subscriptions s WHERE s.user_id = @user AND s.region_id = @region
            """);
        cmd.Parameters.AddWithValue("id", e.Id);
        cmd.Parameters.AddWithValue("user", userId);
        cmd.Parameters.AddWithValue("region", e.RegionId);
        cmd.Parameters.AddWithValue("rule", e.RuleId);
        cmd.Parameters.AddWithValue("since", e.AlertSince.ToUniversalTime().AddTicks(Random.Shared.Next(1, 100_000) * 10));
        cmd.Parameters.AddWithValue("kind", e.Kind);
        cmd.Parameters.AddWithValue("severity", e.Severity);
        cmd.Parameters.AddWithValue("title", e.Title);
        cmd.Parameters.AddWithValue("body", e.Body);
        cmd.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = e.PayloadJson });
        cmd.Parameters.AddWithValue("created", e.CreatedAt.ToUniversalTime());
        cmd.Parameters.Add(new NpgsqlParameter("read", NpgsqlDbType.TimestampTz) { Value = (object?)e.ReadAt?.ToUniversalTime() ?? DBNull.Value });
        await cmd.ExecuteNonQueryAsync();
    }
}
