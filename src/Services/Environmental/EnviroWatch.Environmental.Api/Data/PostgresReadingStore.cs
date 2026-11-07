using EnviroWatch.Environmental.Api.Domain;
using Npgsql;
using NpgsqlTypes;

namespace EnviroWatch.Environmental.Api.Data;

/// <summary>
/// Bản Postgres của <see cref="IReadingStore"/>. Npgsql trực tiếp (design §9.3): mọi truy vấn đều là SQL đặc thù
/// Postgres (<c>ON CONFLICT ... RETURNING</c>, <c>LATERAL</c>, <c>date_bin</c>), qua EF cũng phải viết <c>FromSql</c>.
/// </summary>
public sealed class PostgresReadingStore : IReadingStore
{
    private const string InsertSql = """
        INSERT INTO readings (region_id, metric, recorded_at, value, unit, source, received_at)
        VALUES (@region, @metric, @at, @value, @unit, @source, @received)
        ON CONFLICT (region_id, metric, recorded_at) DO NOTHING
        RETURNING 1
        """;

    private const string ExistingSql = """
        SELECT value FROM readings WHERE region_id = @region AND metric = @metric AND recorded_at = @at
        """;

    /// <summary>
    /// Mỗi cặp (vùng, metric) là MỘT lần dò ngược index PK lấy đúng 1 dòng, nên chi phí không phụ thuộc độ dài lịch sử.
    /// KHÔNG dùng <c>DISTINCT ON (metric)</c>: Postgres 16 chưa có skip scan nên nó quét toàn bộ lịch sử vùng (design §3).
    /// Thứ tự hai mảng không quan trọng; kết quả được ghép theo khóa ở tầng trên.
    /// </summary>
    public const string LatestSql = """
        SELECT x.region_id, x.metric, x.value, x.unit, x.source, x.recorded_at
        FROM unnest(@regions) AS g(region_id)
        CROSS JOIN unnest(@metrics) AS m(metric)
        CROSS JOIN LATERAL (
          SELECT r.region_id, r.metric, r.value, r.unit, r.source, r.recorded_at
          FROM readings r
          WHERE r.region_id = g.region_id AND r.metric = m.metric
          ORDER BY r.recorded_at DESC
          LIMIT 1
        ) x
        """;

    /// <summary>Gốc của date_bin PHẢI trùng <see cref="BucketPlanner.Origin"/> để in-memory và Postgres cho cùng bucket.</summary>
    private const string BucketsSql = """
        SELECT date_bin(@width, recorded_at, TIMESTAMPTZ '2000-01-01 00:00:00+00') AS t,
               avg(value), min(value), max(value), count(*)
        FROM readings
        WHERE region_id = @region AND metric = @metric AND recorded_at >= @from AND recorded_at <= @to
        GROUP BY 1
        ORDER BY 1
        """;

    private readonly NpgsqlDataSource _db;

    public PostgresReadingStore(NpgsqlDataSource db)
    {
        _db = db;
    }

    public async Task<InsertResult> InsertAsync(Measurement measurement, CancellationToken ct = default)
    {
        var at = TimePrecision.ToStorage(measurement.RecordedAt);

        await using (var insert = _db.CreateCommand(InsertSql))
        {
            insert.Parameters.AddWithValue("region", measurement.RegionId);
            insert.Parameters.AddWithValue("metric", measurement.Metric);
            insert.Parameters.AddWithValue("at", at);
            insert.Parameters.AddWithValue("value", measurement.Value);
            insert.Parameters.AddWithValue("unit", measurement.Unit);
            insert.Parameters.AddWithValue("source", measurement.Source);
            insert.Parameters.AddWithValue("received", TimePrecision.ToStorage(measurement.ReceivedAt));

            if (await insert.ExecuteScalarAsync(ct) is not null)
            {
                return InsertResult.New;
            }
        }

        // Đường hiếm (chỉ khi trùng): đọc giá trị đã giữ để tầng trên log được "trùng khóa khác giá trị".
        await using var existing = _db.CreateCommand(ExistingSql);
        existing.Parameters.AddWithValue("region", measurement.RegionId);
        existing.Parameters.AddWithValue("metric", measurement.Metric);
        existing.Parameters.AddWithValue("at", at);
        var value = await existing.ExecuteScalarAsync(ct);

        return InsertResult.Duplicate(value is double d ? d : double.NaN);
    }

    public async Task<IReadOnlyList<LatestReading>> GetLatestAsync(
        IReadOnlyList<Guid> regionIds,
        IReadOnlyList<string> metrics,
        CancellationToken ct = default)
    {
        await using var cmd = _db.CreateCommand(LatestSql);
        cmd.Parameters.Add(new NpgsqlParameter("regions", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = regionIds.ToArray() });
        cmd.Parameters.Add(new NpgsqlParameter("metrics", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = metrics.ToArray() });

        var result = new List<LatestReading>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new LatestReading(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetDouble(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetFieldValue<DateTimeOffset>(5)));
        }

        return result;
    }

    public async Task<IReadOnlyList<HistoryBucket>> GetBucketsAsync(
        Guid regionId,
        string metric,
        DateTimeOffset from,
        DateTimeOffset to,
        TimeSpan width,
        CancellationToken ct = default)
    {
        await using var cmd = _db.CreateCommand(BucketsSql);
        cmd.Parameters.AddWithValue("width", width);
        cmd.Parameters.AddWithValue("region", regionId);
        cmd.Parameters.AddWithValue("metric", metric);
        cmd.Parameters.AddWithValue("from", TimePrecision.ToStorage(from));
        cmd.Parameters.AddWithValue("to", TimePrecision.ToStorage(to));

        var result = new List<HistoryBucket>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new HistoryBucket(
                reader.GetFieldValue<DateTimeOffset>(0),
                reader.GetDouble(1),
                reader.GetDouble(2),
                reader.GetDouble(3),
                (int)reader.GetInt64(4)));
        }

        return result;
    }
}
