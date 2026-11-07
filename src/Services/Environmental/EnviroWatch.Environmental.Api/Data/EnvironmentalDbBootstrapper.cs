using Microsoft.EntityFrameworkCore;

namespace EnviroWatch.Environmental.Api.Data;

/// <summary>
/// Tạo schema cho <c>environmental_db</c> bằng SQL idempotent (docs/environmental-api-design.md §9.1).
/// </summary>
/// <remarks>
/// Không dùng riêng <c>EnsureCreatedAsync()</c>: hàm đó không làm gì khi database đã có bảng — mà
/// <c>environmental_db</c> đã có <c>SchemaMarkers</c> từ Phase 0, nên <c>readings</c> sẽ không bao giờ được tạo
/// (đúng cái bẫy Alert đã gặp với <c>alert_db</c>). Không dùng EF migrations: cần tool <c>dotnet-ef</c>, chưa được
/// phép cài. TODO Phase 2: chuyển sang migrations cùng Alert/Notification.
/// </remarks>
public static class EnvironmentalDbBootstrapper
{
    // Một PRIMARY KEY phục vụ cả ba việc: chống trùng (ON CONFLICT), quét khoảng cho history, và dò ngược
    // "ORDER BY recorded_at DESC LIMIT 1" cho current/map (B-tree quét ngược được) — nên không thêm index nào khác.
    public const string Sql = """
        CREATE TABLE IF NOT EXISTS readings (
          region_id    uuid             NOT NULL,
          metric       text             NOT NULL,
          recorded_at  timestamptz      NOT NULL,
          value        double precision NOT NULL,
          unit         text             NOT NULL,
          source       text             NOT NULL,
          received_at  timestamptz      NOT NULL,
          CONSTRAINT pk_readings PRIMARY KEY (region_id, metric, recorded_at)
        );
        """;

    public static async Task EnsureSchemaAsync(EnvironmentalDbContext db, CancellationToken ct = default)
    {
        // Giữ bảng giữ chỗ Phase 0 cho database trống (không ảnh hưởng DB đã có bảng).
        await db.Database.EnsureCreatedAsync(ct);

        await db.Database.ExecuteSqlRawAsync(Sql, ct);
    }
}
