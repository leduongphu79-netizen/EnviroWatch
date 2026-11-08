using Microsoft.EntityFrameworkCore;

namespace EnviroWatch.Notification.Worker.Data;

/// <summary>
/// Tạo schema cho <c>notification_db</c> bằng SQL idempotent (docs/notification-service-design.md §4.3).
/// </summary>
/// <remarks>
/// Không dùng riêng <c>EnsureCreatedAsync()</c>: hàm đó không làm gì nếu database đã có bảng — mà
/// <c>notification_db</c> đã có <c>SchemaMarkers</c> từ Phase 0 (đúng lỗi Alert từng gặp). Không dùng EF
/// migrations: cần tool <c>dotnet-ef</c>, chưa được phép cài. TODO Phase 2: chuyển sang migrations cùng Alert.
/// </remarks>
public static class NotificationDbBootstrapper
{
    public const string Sql = """
        CREATE TABLE IF NOT EXISTS subscriptions (
          id            uuid        PRIMARY KEY,
          user_id       uuid        NOT NULL,
          email         text        NOT NULL,
          display_name  text        NOT NULL DEFAULT '',
          region_id     uuid        NOT NULL,
          min_severity  text        NOT NULL DEFAULT 'warning'
                        CHECK (min_severity IN ('warning','critical')),
          rule_ids      uuid[]      NULL,
          enabled       boolean     NOT NULL DEFAULT true,
          origin        text        NOT NULL DEFAULT 'seed'
                        CHECK (origin IN ('seed','identity')),
          created_at    timestamptz NOT NULL DEFAULT now(),
          updated_at    timestamptz NOT NULL DEFAULT now(),
          CONSTRAINT ux_subscriptions_user_region UNIQUE (user_id, region_id)
        );

        CREATE INDEX IF NOT EXISTS ix_subscriptions_region
          ON subscriptions (region_id) WHERE enabled;

        -- Version đã áp của mỗi người dùng. Không để trên subscriptions: danh sách rỗng thì không còn dòng nào giữ version.
        CREATE TABLE IF NOT EXISTS subscription_sync_state (
          user_id    uuid        PRIMARY KEY,
          version    bigint      NOT NULL,
          updated_at timestamptz NOT NULL
        );

        CREATE TABLE IF NOT EXISTS notifications (
          id                uuid        PRIMARY KEY,
          user_id           uuid        NOT NULL,
          subscription_id   uuid        NOT NULL REFERENCES subscriptions(id),
          region_id         uuid        NOT NULL,
          rule_id           uuid        NOT NULL,
          alert_since       timestamptz NOT NULL,
          kind              text        NOT NULL CHECK (kind IN ('single','composite')),
          severity          text        NOT NULL CHECK (severity IN ('warning','critical')),
          title             text        NOT NULL,
          body              text        NOT NULL,
          payload           jsonb       NOT NULL,
          source_message_id uuid        NULL,
          created_at        timestamptz NOT NULL,
          read_at           timestamptz NULL,
          CONSTRAINT ux_notifications_alert_user UNIQUE (rule_id, region_id, alert_since, user_id)
        );

        -- API đọc thông báo: keyset theo (created_at, id). Hai cột cùng hướng DESC để so sánh dòng đi thẳng vào index.
        CREATE INDEX IF NOT EXISTS ix_notifications_user_created
          ON notifications (user_id, created_at DESC, id DESC);

        CREATE INDEX IF NOT EXISTS ix_notifications_user_unread_keyset
          ON notifications (user_id, created_at DESC, id DESC) WHERE read_at IS NULL;

        -- Bị ix_notifications_user_unread_keyset thay thế (cùng cột chính, thiếu tie-break id).
        DROP INDEX IF EXISTS ix_notifications_user_unread;

        CREATE INDEX IF NOT EXISTS ix_notifications_subscription_rule
          ON notifications (subscription_id, rule_id, region_id);

        CREATE TABLE IF NOT EXISTS notification_deliveries (
          id               uuid        PRIMARY KEY,
          notification_id  uuid        NOT NULL REFERENCES notifications(id) ON DELETE CASCADE,
          channel          text        NOT NULL DEFAULT 'email' CHECK (channel IN ('email')),
          recipient        text        NOT NULL,
          recipient_name   text        NOT NULL DEFAULT '',
          subject          text        NOT NULL,
          body_text        text        NOT NULL,
          body_html        text        NOT NULL,
          alert_tag        text        NOT NULL,
          status           text        NOT NULL
                           CHECK (status IN ('pending','sending','sent','failed','rejected','suppressed','abandoned')),
          attempts         integer     NOT NULL DEFAULT 0,
          detail           text        NULL,
          created_at       timestamptz NOT NULL,
          last_attempt_at  timestamptz NULL,
          claimed_at       timestamptz NULL,
          sent_at          timestamptz NULL,
          CONSTRAINT ux_deliveries_notification_channel UNIQUE (notification_id, channel)
        );

        CREATE INDEX IF NOT EXISTS ix_deliveries_open
          ON notification_deliveries (created_at) WHERE status IN ('pending','failed','sending');

        CREATE INDEX IF NOT EXISTS ix_deliveries_sent
          ON notification_deliveries (sent_at) WHERE status = 'sent';
        """;

    public static async Task EnsureSchemaAsync(NotificationDbContext db, CancellationToken ct = default)
    {
        // Giữ bảng giữ chỗ Phase 0 cho database mới.
        await db.Database.EnsureCreatedAsync(ct);

        // Bảng Phase 1; chạy được cả khi database đã có bảng từ trước.
        await db.Database.ExecuteSqlRawAsync(Sql, ct);
    }
}
