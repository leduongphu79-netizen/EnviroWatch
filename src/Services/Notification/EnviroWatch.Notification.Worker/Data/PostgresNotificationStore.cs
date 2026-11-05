using EnviroWatch.Notification.Worker.Domain;
using Npgsql;
using NpgsqlTypes;

namespace EnviroWatch.Notification.Worker.Data;

/// <summary>
/// <see cref="INotificationStore"/> trên <c>notification_db</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item>Idempotency: <c>INSERT ... ON CONFLICT ON CONSTRAINT ux_notifications_alert_user DO NOTHING</c>.</item>
///   <item>Claim nguyên tử: mỗi claim là MỘT câu <c>UPDATE ... RETURNING</c> có điều kiện trạng thái trong
///   <c>WHERE</c>. Ở READ COMMITTED, hai UPDATE tranh cùng một dòng thì câu sau chờ câu trước commit rồi
///   đánh giá lại <c>WHERE</c> trên phiên bản mới (đã là <c>sending</c>) ⇒ không khớp ⇒ chỉ một bên nhận dòng.
///   Sweeper thêm <c>FOR UPDATE SKIP LOCKED</c> để bỏ qua dòng consumer đang giữ thay vì chờ.</item>
///   <item>Mọi <c>Mark*</c> có <c>AND status = 'sending'</c>.</item>
/// </list>
/// Dùng Npgsql trực tiếp (không qua EF) để kiểm soát chính xác SQL của các câu trên.
/// </remarks>
public sealed class PostgresNotificationStore : INotificationStore
{
    private const string ClaimedColumns =
        "d.id, d.notification_id, n.subscription_id, d.recipient, d.recipient_name, d.subject, d.body_text, d.body_html, d.alert_tag, d.attempts";

    private readonly NpgsqlDataSource _db;

    public PostgresNotificationStore(NpgsqlDataSource db)
    {
        _db = db;
    }

    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetLastEmailSentAsync(
        IReadOnlyCollection<Guid> subscriptionIds, Guid ruleId, Guid regionId, DateTimeOffset sentAfter, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            """
            SELECT n.subscription_id, max(d.sent_at)
            FROM notification_deliveries d
            JOIN notifications n ON n.id = d.notification_id
            WHERE d.status = 'sent' AND d.sent_at >= @after
              AND n.rule_id = @rule AND n.region_id = @region
              AND n.subscription_id = ANY(@subs)
            GROUP BY n.subscription_id
            """);
        cmd.Parameters.AddWithValue("after", Utc(sentAfter));
        cmd.Parameters.AddWithValue("rule", ruleId);
        cmd.Parameters.AddWithValue("region", regionId);
        cmd.Parameters.AddWithValue("subs", subscriptionIds.ToArray());

        var result = new Dictionary<Guid, DateTimeOffset>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result[reader.GetGuid(0)] = reader.GetFieldValue<DateTimeOffset>(1);
        }

        return result;
    }

    public async Task<int> InsertPlannedAsync(
        AlertNotice notice, IReadOnlyList<PlannedNotification> items, Guid? sourceMessageId, DateTimeOffset now, CancellationToken ct)
    {
        if (items.Count == 0)
        {
            return 0;
        }

        var payload = NoticePayload.ToJson(notice);
        var inserted = 0;

        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        foreach (var p in items)
        {
            await using var insertNotification = new NpgsqlCommand(
                """
                INSERT INTO notifications
                  (id, user_id, subscription_id, region_id, rule_id, alert_since, kind, severity,
                   title, body, payload, source_message_id, created_at)
                VALUES
                  (@id, @user, @sub, @region, @rule, @since, @kind, @severity,
                   @title, @body, @payload, @msg, @now)
                ON CONFLICT ON CONSTRAINT ux_notifications_alert_user DO NOTHING
                RETURNING id
                """, conn, tx);
            insertNotification.Parameters.AddWithValue("id", p.NotificationId);
            insertNotification.Parameters.AddWithValue("user", p.Subscription.UserId);
            insertNotification.Parameters.AddWithValue("sub", p.Subscription.Id);
            insertNotification.Parameters.AddWithValue("region", notice.Key.RegionId);
            insertNotification.Parameters.AddWithValue("rule", notice.Key.RuleId);
            insertNotification.Parameters.AddWithValue("since", notice.Key.Since);
            insertNotification.Parameters.AddWithValue("kind", notice.KindValue);
            insertNotification.Parameters.AddWithValue("severity", notice.Severity);
            insertNotification.Parameters.AddWithValue("title", p.Title);
            insertNotification.Parameters.AddWithValue("body", p.Body);
            insertNotification.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = payload });
            insertNotification.Parameters.AddWithValue("msg", (object?)sourceMessageId ?? DBNull.Value);
            insertNotification.Parameters.AddWithValue("now", Utc(now));

            var created = await insertNotification.ExecuteScalarAsync(ct);
            if (created is null)
            {
                continue; // đã có thông báo cho (đợt cảnh báo, người nhận) này
            }

            await using var insertDelivery = new NpgsqlCommand(
                """
                INSERT INTO notification_deliveries
                  (id, notification_id, channel, recipient, recipient_name, subject, body_text, body_html,
                   alert_tag, status, attempts, detail, created_at)
                VALUES
                  (@id, @notification, 'email', @recipient, @name, @subject, @text, @html,
                   @tag, @status, 0, @detail, @now)
                """, conn, tx);
            insertDelivery.Parameters.AddWithValue("id", p.DeliveryId);
            insertDelivery.Parameters.AddWithValue("notification", p.NotificationId);
            insertDelivery.Parameters.AddWithValue("recipient", p.Subscription.Email);
            insertDelivery.Parameters.AddWithValue("name", p.Subscription.DisplayName);
            insertDelivery.Parameters.AddWithValue("subject", p.Email.Subject);
            insertDelivery.Parameters.AddWithValue("text", p.Email.TextBody);
            insertDelivery.Parameters.AddWithValue("html", p.Email.HtmlBody);
            insertDelivery.Parameters.AddWithValue("tag", notice.Tag);
            insertDelivery.Parameters.AddWithValue("status", p.DeliveryStatus);
            insertDelivery.Parameters.AddWithValue("detail", (object?)p.Detail ?? DBNull.Value);
            insertDelivery.Parameters.AddWithValue("now", Utc(now));
            await insertDelivery.ExecuteNonQueryAsync(ct);

            inserted++;
        }

        await tx.CommitAsync(ct);
        return inserted;
    }

    public async Task<IReadOnlyList<ClaimedDelivery>> ClaimForAlertAsync(AlertKey key, ClaimPolicy policy, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            $"""
            UPDATE notification_deliveries d
            SET status = 'sending', attempts = d.attempts + 1, claimed_at = @now, last_attempt_at = @now
            FROM notifications n
            WHERE n.id = d.notification_id
              AND n.rule_id = @rule AND n.region_id = @region AND n.alert_since = @since
              AND d.attempts < @max
              AND d.created_at > @age_cutoff
              AND (d.status IN ('pending','failed') OR (d.status = 'sending' AND d.claimed_at < @lease_cutoff))
            RETURNING {ClaimedColumns}
            """);
        cmd.Parameters.AddWithValue("rule", key.RuleId);
        cmd.Parameters.AddWithValue("region", key.RegionId);
        cmd.Parameters.AddWithValue("since", key.Since);
        AddPolicy(cmd, policy, now);

        return await ReadClaimedAsync(cmd, ct);
    }

    public async Task<IReadOnlyList<ClaimedDelivery>> ClaimDueForRetryAsync(
        ClaimPolicy policy, TimeSpan minIdle, int batchSize, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            $"""
            WITH due AS (
              SELECT id
              FROM notification_deliveries
              WHERE attempts < @max
                AND created_at > @age_cutoff
                AND ((status IN ('pending','failed') AND COALESCE(last_attempt_at, created_at) <= @idle_cutoff)
                     OR (status = 'sending' AND claimed_at < @lease_cutoff))
              ORDER BY created_at
              LIMIT @batch
              FOR UPDATE SKIP LOCKED
            )
            UPDATE notification_deliveries d
            SET status = 'sending', attempts = d.attempts + 1, claimed_at = @now, last_attempt_at = @now
            FROM due, notifications n
            WHERE d.id = due.id AND n.id = d.notification_id
            RETURNING {ClaimedColumns}
            """);
        AddPolicy(cmd, policy, now);
        cmd.Parameters.AddWithValue("idle_cutoff", Utc(now - minIdle));
        cmd.Parameters.AddWithValue("batch", batchSize);

        return await ReadClaimedAsync(cmd, ct);
    }

    public async Task MarkSentAsync(Guid deliveryId, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            """
            UPDATE notification_deliveries
            SET status = 'sent', sent_at = @now, claimed_at = NULL, detail = NULL
            WHERE id = @id AND status = 'sending'
            """);
        cmd.Parameters.AddWithValue("id", deliveryId);
        cmd.Parameters.AddWithValue("now", Utc(now));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<string> MarkFailedAsync(Guid deliveryId, string detail, int maxAttempts, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            """
            WITH upd AS (
              UPDATE notification_deliveries
              SET status = CASE WHEN attempts >= @max THEN 'abandoned' ELSE 'failed' END,
                  detail = @detail, claimed_at = NULL
              WHERE id = @id AND status = 'sending'
              RETURNING status
            )
            SELECT status FROM upd
            UNION ALL
            SELECT status FROM notification_deliveries WHERE id = @id AND NOT EXISTS (SELECT 1 FROM upd)
            """);
        cmd.Parameters.AddWithValue("id", deliveryId);
        cmd.Parameters.AddWithValue("detail", detail);
        cmd.Parameters.AddWithValue("max", maxAttempts);
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task MarkRejectedAsync(Guid deliveryId, string detail, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            """
            UPDATE notification_deliveries
            SET status = 'rejected', detail = @detail, claimed_at = NULL
            WHERE id = @id AND status = 'sending'
            """);
        cmd.Parameters.AddWithValue("id", deliveryId);
        cmd.Parameters.AddWithValue("detail", detail);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> AbandonExhaustedAsync(ClaimPolicy policy, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            """
            UPDATE notification_deliveries
            SET status = 'abandoned',
                claimed_at = NULL,
                detail = CASE WHEN attempts >= @max THEN 'abandoned: max attempts reached'
                              ELSE 'abandoned: alert older than MaxAge' END
                         || COALESCE('; last error: ' || NULLIF(detail, ''), '')
            WHERE (status IN ('pending','failed') OR (status = 'sending' AND claimed_at < @lease_cutoff))
              AND (attempts >= @max OR created_at <= @age_cutoff)
            """);
        AddPolicy(cmd, policy, now);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<DeliverySummary>> GetDeliveriesForAlertAsync(AlertKey key, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            """
            SELECT d.id, d.notification_id, n.subscription_id, d.status, d.attempts, d.detail
            FROM notification_deliveries d
            JOIN notifications n ON n.id = d.notification_id
            WHERE n.rule_id = @rule AND n.region_id = @region AND n.alert_since = @since
            ORDER BY d.created_at, d.id
            """);
        cmd.Parameters.AddWithValue("rule", key.RuleId);
        cmd.Parameters.AddWithValue("region", key.RegionId);
        cmd.Parameters.AddWithValue("since", key.Since);

        var result = new List<DeliverySummary>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new DeliverySummary(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetString(3), reader.GetInt32(4),
                reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        return result;
    }

    private static void AddPolicy(NpgsqlCommand cmd, ClaimPolicy policy, DateTimeOffset now)
    {
        cmd.Parameters.AddWithValue("now", Utc(now));
        cmd.Parameters.AddWithValue("max", policy.MaxAttempts);
        cmd.Parameters.AddWithValue("age_cutoff", Utc(now - policy.MaxAge));
        cmd.Parameters.AddWithValue("lease_cutoff", Utc(now - policy.Lease));
    }

    private static async Task<IReadOnlyList<ClaimedDelivery>> ReadClaimedAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var result = new List<ClaimedDelivery>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new ClaimedDelivery(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetGuid(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.GetString(8),
                reader.GetInt32(9)));
        }

        return result;
    }

    /// <summary>Npgsql chỉ nhận DateTimeOffset offset 0 cho timestamptz.</summary>
    private static DateTimeOffset Utc(DateTimeOffset value) => value.ToUniversalTime();
}
