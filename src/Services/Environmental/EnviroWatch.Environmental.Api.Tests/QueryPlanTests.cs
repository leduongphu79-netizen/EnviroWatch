using EnviroWatch.Contracts.Regions;
using EnviroWatch.Environmental.Api.Data;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Tests.Infrastructure;
using Npgsql;
using NpgsqlTypes;
using Xunit.Abstractions;

namespace EnviroWatch.Environmental.Api.Tests;

/// <summary>
/// Yêu cầu của chủ dự án (design §13): <c>EXPLAIN (ANALYZE, BUFFERS)</c> cho truy vấn current và /map trên DB test có
/// vài chục nghìn dòng. Plan được in ra output của test; test ĐỎ nếu có Seq Scan trên <c>readings</c> hoặc nếu số dòng
/// đọc từ index vượt số cặp (vùng, metric) — tức là đã quét lịch sử thay vì dò đúng 1 dòng mỗi cặp.
/// </summary>
[Collection("postgres")]
public sealed class QueryPlanTests : IAsyncLifetime
{
    private const int Cycles = 150; // 150 × 28 × 13 = 54.600 dòng

    private readonly PostgresTestDatabase _db;
    private readonly ITestOutputHelper _output;

    public QueryPlanTests(PostgresTestDatabase db, ITestOutputHelper output)
    {
        _db = db;
        _output = output;
    }

    public async Task InitializeAsync()
    {
        await _db.ResetAsync();

        // Mô phỏng 150 chu kỳ 15 phút của Ingestion (≈ 37 giờ) cho 28 vùng × 13 metric, rồi ANALYZE như autovacuum sẽ làm.
        await using var cmd = _db.DataSource.CreateCommand(
            """
            INSERT INTO readings (region_id, metric, recorded_at, value, unit, source, received_at)
            SELECT g.region_id, m.metric,
                   TIMESTAMPTZ '2026-11-05 00:00:00+00' + c * INTERVAL '15 minutes',
                   random() * 100, '', 'simulated',
                   TIMESTAMPTZ '2026-11-05 00:00:00+00' + c * INTERVAL '15 minutes'
            FROM unnest(@regions) AS g(region_id)
            CROSS JOIN unnest(@metrics) AS m(metric)
            CROSS JOIN generate_series(0, @cycles - 1) AS c;
            ANALYZE readings;
            """);
        cmd.Parameters.Add(new NpgsqlParameter("regions", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = RegionCatalog.All.Select(r => r.Id).ToArray() });
        cmd.Parameters.Add(new NpgsqlParameter("metrics", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = MetricDefinitions.OrderedNames.ToArray() });
        cmd.Parameters.AddWithValue("cycles", Cycles);
        await cmd.ExecuteNonQueryAsync();
    }

    public Task DisposeAsync() => _db.ResetAsync();

    [Fact]
    public async Task Current_query_does_one_index_probe_per_metric()
    {
        Assert.Equal(Cycles * 28L * 13, await _db.ScalarAsync("SELECT count(*) FROM readings"));

        var plan = await ExplainAsync([RegionCatalog.FindBySlug("hanoi")!.Id], MetricDefinitions.OrderedNames, "current (Hanoi × 13 metric)");

        AssertIndexOnly(plan, expectedRows: 13);
    }

    [Fact]
    public async Task Map_query_does_one_index_probe_per_region_metric()
    {
        var plan = await ExplainAsync(RegionCatalog.All.Select(r => r.Id).ToArray(), ReadingQueryService.MapMetrics, "map (28 vùng × 5 metric)");

        AssertIndexOnly(plan, expectedRows: 28 * 5);
    }

    private async Task<string> ExplainAsync(IReadOnlyList<Guid> regions, IReadOnlyList<string> metrics, string label)
    {
        await using var cmd = _db.DataSource.CreateCommand("EXPLAIN (ANALYZE, BUFFERS) " + PostgresReadingStore.LatestSql);
        cmd.Parameters.Add(new NpgsqlParameter("regions", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = regions.ToArray() });
        cmd.Parameters.Add(new NpgsqlParameter("metrics", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = metrics.ToArray() });

        var lines = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            lines.Add(reader.GetString(0));
        }

        var plan = string.Join(Environment.NewLine, lines);
        _output.WriteLine($"===== EXPLAIN (ANALYZE, BUFFERS) — {label}, bảng readings {Cycles * 28 * 13} dòng =====");
        _output.WriteLine(plan);
        return plan;
    }

    private static void AssertIndexOnly(string plan, int expectedRows)
    {
        Assert.DoesNotContain("Seq Scan on readings", plan);
        Assert.Contains("Index Scan Backward using pk_readings on readings", plan);

        // Mỗi lần dò LIMIT 1 đọc đúng 1 dòng: "actual ... rows=1 loops=N" với N = số cặp. Nếu quét lịch sử, rows sẽ
        // lớn hơn 1 ở node index scan.
        var indexLine = plan.Split('\n').First(l => l.Contains("Index Scan Backward using pk_readings"));
        Assert.Contains("rows=1 loops=" + expectedRows, indexLine);
    }
}
