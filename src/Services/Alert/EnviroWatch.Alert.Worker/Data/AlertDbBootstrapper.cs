using Microsoft.EntityFrameworkCore;

namespace EnviroWatch.Alert.Worker.Data;

/// <summary>
/// Tạo schema cho <c>alert_db</c> bằng SQL idempotent.
/// </summary>
/// <remarks>
/// Lý do không dùng <c>EnsureCreatedAsync()</c>: hàm đó không làm gì nếu database đã có bảng —
/// mà <c>alert_db</c> đã có bảng <c>SchemaMarkers</c> từ Phase 0, nên 3 bảng mới sẽ không bao
/// giờ được tạo. Lý do không dùng EF Core migrations: cần tool <c>dotnet-ef</c>, chưa được phép cài.
/// TODO Phase 2: thay toàn bộ class này bằng <c>db.Database.MigrateAsync()</c> — xem §9.2 của
/// docs/alert-service-design.md.
/// </remarks>
public static class AlertDbBootstrapper
{
    private const string Sql = """
        CREATE TABLE IF NOT EXISTS active_alerts (
          id            uuid        PRIMARY KEY,
          region_id     uuid        NOT NULL,
          rule_id       uuid        NOT NULL,
          rule_code     text        NOT NULL,
          rule_name     text        NOT NULL,
          severity      text        NOT NULL,
          is_composite  boolean     NOT NULL,
          advice        text        NOT NULL,
          conditions    jsonb       NOT NULL,
          since         timestamptz NOT NULL,
          last_seen     timestamptz NOT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS ux_active_alerts_region_rule
          ON active_alerts (region_id, rule_code);

        CREATE TABLE IF NOT EXISTS alert_events (
          id            bigserial   PRIMARY KEY,
          region_id     uuid        NOT NULL,
          rule_id       uuid        NOT NULL,
          rule_code     text        NOT NULL,
          type          text        NOT NULL,
          severity      text        NOT NULL,
          is_composite  boolean     NOT NULL,
          advice        text        NOT NULL,
          conditions    jsonb       NOT NULL,
          since         timestamptz NOT NULL,
          occurred_at   timestamptz NOT NULL
        );

        CREATE INDEX IF NOT EXISTS ix_alert_events_region_time
          ON alert_events (region_id, occurred_at DESC);

        CREATE TABLE IF NOT EXISTS region_readings (
          region_id     uuid             NOT NULL,
          metric        text             NOT NULL,
          value         double precision NOT NULL,
          recorded_at   timestamptz      NOT NULL,
          PRIMARY KEY (region_id, metric)
        );
        """;

    public static async Task EnsureSchemaAsync(AlertDbContext db, CancellationToken ct = default)
    {
        // Giữ lại bảng giữ chỗ của Phase 0 cho database mới.
        await db.Database.EnsureCreatedAsync(ct);

        // Tạo các bảng Phase 1; chạy được cả khi database đã tồn tại từ trước.
        await db.Database.ExecuteSqlRawAsync(Sql, ct);
    }
}
