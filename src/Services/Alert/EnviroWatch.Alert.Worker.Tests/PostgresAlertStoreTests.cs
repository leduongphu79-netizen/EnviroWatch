using EnviroWatch.Alert.Worker.Data;
using EnviroWatch.Alert.Worker.Domain;
using EnviroWatch.Alert.Worker.Tests.Infrastructure;
using EnviroWatch.Contracts.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Alert.Worker.Tests;

/// <summary>
/// Test lớp EF Core trên Postgres THẬT (container <c>envirowatch-postgres</c> của docker-compose.yml),
/// trên một database RIÊNG <c>alert_test_&lt;guid&gt;</c> do <see cref="PostgresTestDatabase"/> tạo mới mỗi
/// lần chạy và DROP khi xong — KHÔNG đụng <c>alert_db</c> của alert-worker (QUY TẮC 4). Mỗi test vẫn dùng
/// RegionId random và dọn dòng của mình để các test trong cùng lần chạy độc lập với nhau.
/// </summary>
[Collection("postgres")]
public class PostgresAlertStoreTests : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 5, 0, 0, TimeSpan.Zero);

    private readonly string _connectionString;
    private readonly Guid _region = Guid.NewGuid();
    private readonly AlertOptions _options = new();

    public PostgresAlertStoreTests(PostgresTestDatabase database)
    {
        _connectionString = database.ConnectionString;
    }

    private AlertDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AlertDbContext>().UseNpgsql(_connectionString).Options);

    public async Task InitializeAsync()
    {
        await using var db = NewContext();
        await AlertDbBootstrapper.EnsureSchemaAsync(db);
    }

    public async Task DisposeAsync()
    {
        await using var db = NewContext();

        await db.ActiveAlerts.Where(a => a.RegionId == _region).ExecuteDeleteAsync();
        await db.AlertEvents.Where(a => a.RegionId == _region).ExecuteDeleteAsync();
        await db.RegionReadings.Where(r => r.RegionId == _region).ExecuteDeleteAsync();
    }

    /// <summary>
    /// Bootstrapper phải tạo được 3 bảng Phase 1 DÙ database đã có bảng SchemaMarkers của
    /// Phase 0 — đúng trường hợp mà EnsureCreatedAsync() bỏ qua. Chạy hai lần không được lỗi.
    /// </summary>
    [Fact]
    public async Task Bootstrapper_creates_phase1_tables_and_is_idempotent()
    {
        await using var db = NewContext();

        await AlertDbBootstrapper.EnsureSchemaAsync(db);
        await AlertDbBootstrapper.EnsureSchemaAsync(db);

        // Query được tức là bảng tồn tại và cột khớp với model.
        Assert.Equal(0, await db.ActiveAlerts.CountAsync(a => a.RegionId == _region));
        Assert.Equal(0, await db.AlertEvents.CountAsync(a => a.RegionId == _region));
        Assert.Equal(0, await db.RegionReadings.CountAsync(r => r.RegionId == _region));
    }

    [Fact]
    public async Task Active_alert_round_trips_through_postgres()
    {
        await using var db = NewContext();
        var store = new EfActiveAlertStore(db, NullLogger<EfActiveAlertStore>.Instance);

        var triggered = new AlertEvaluator()
            .Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 162), (EnviroMetrics.Humidity, 92)))
            .Single(t => t.RuleCode == "respiratory-risk");

        Assert.True(await store.TryAddAsync(new ActiveAlert(_region, triggered, T0)));

        var loaded = Assert.Single(await store.GetActiveAsync(_region));

        Assert.Equal("respiratory-risk", loaded.RuleCode);
        Assert.Equal(AlertRuleIds.For("respiratory-risk"), loaded.RuleId);
        Assert.Equal(AlertSeverity.Warning, loaded.Severity);
        Assert.True(loaded.IsComposite);
        Assert.Equal(T0, loaded.Since);

        // Cột jsonb giữ nguyên điều kiện kèm giá trị thực tế.
        Assert.Collection(
            loaded.Conditions,
            c =>
            {
                Assert.Equal(EnviroMetrics.Aqi, c.Metric);
                Assert.Equal(Comparator.Gte, c.Op);
                Assert.Equal(101, c.Threshold);
                Assert.Equal(162, c.Actual);
            },
            c =>
            {
                Assert.Equal(EnviroMetrics.Humidity, c.Metric);
                Assert.Equal(85, c.Threshold);
                Assert.Equal(92, c.Actual);
            });
    }

    /// <summary>UNIQUE(region_id, rule_code) là lớp chống báo trùng ở mức database.</summary>
    [Fact]
    public async Task Unique_constraint_blocks_a_duplicate_alert()
    {
        await using var db = NewContext();
        var store = new EfActiveAlertStore(db, NullLogger<EfActiveAlertStore>.Instance);

        var triggered = new AlertEvaluator()
            .Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 170)))
            .Single();

        Assert.True(await store.TryAddAsync(new ActiveAlert(_region, triggered, T0)));

        // Lần hai phải bị từ chối, không ném ra ngoài.
        Assert.False(await store.TryAddAsync(new ActiveAlert(_region, triggered, T0.AddMinutes(1))));

        var loaded = Assert.Single(await store.GetActiveAsync(_region));
        Assert.Equal(T0, loaded.Since);
    }

    [Fact]
    public async Task Refresh_updates_values_then_remove_clears_the_row()
    {
        await using var db = NewContext();
        var store = new EfActiveAlertStore(db, NullLogger<EfActiveAlertStore>.Instance);
        var evaluator = new AlertEvaluator();

        var first = evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 170))).Single();
        var alert = new ActiveAlert(_region, first, T0);
        await store.TryAddAsync(alert);

        var later = evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 190))).Single();
        alert.Refresh(later, T0.AddMinutes(5));
        await store.RefreshAsync(alert);

        var reloaded = Assert.Single(await store.GetActiveAsync(_region));
        Assert.Equal(190, reloaded.Conditions.Single().Actual);
        Assert.Equal(T0.AddMinutes(5), reloaded.LastSeen);
        Assert.Equal(T0, reloaded.Since);

        await store.RemoveAsync(_region, "aqi-unhealthy");
        Assert.Empty(await store.GetActiveAsync(_region));
    }

    [Fact]
    public async Task Reading_store_upserts_and_applies_ttl()
    {
        await using var db = NewContext();
        var store = new EfRegionReadingStore(db, Options.Create(_options));

        var afterHumidity = await store.ApplyAsync(_region, EnviroMetrics.Humidity, 92, T0);
        Assert.Equal(1, afterHumidity.Count);

        // Trong hạn TTL (30 phút) => snapshot có cả hai metric.
        var within = await store.ApplyAsync(_region, EnviroMetrics.Aqi, 162, T0.AddMinutes(10));
        Assert.Equal(2, within.Count);

        // Quá hạn TTL => humidity bị loại, chỉ còn aqi vừa ghi.
        var stale = await store.ApplyAsync(_region, EnviroMetrics.Aqi, 165, T0.AddMinutes(45));
        Assert.Equal([EnviroMetrics.Aqi], stale.Values.Keys);
        Assert.Equal(165, stale.Values[EnviroMetrics.Aqi]);
    }

    [Fact]
    public async Task Reading_store_ignores_a_late_measurement()
    {
        await using var db = NewContext();
        var store = new EfRegionReadingStore(db, Options.Create(_options));

        await store.ApplyAsync(_region, EnviroMetrics.Aqi, 162, T0.AddMinutes(5));

        var snapshot = await store.ApplyAsync(_region, EnviroMetrics.Aqi, 40, T0);

        Assert.Equal(162, snapshot.Values[EnviroMetrics.Aqi]);
    }

    [Fact]
    public async Task History_store_records_raised_and_resolved()
    {
        await using var db = NewContext();
        var history = new EfAlertHistoryStore(db);

        var triggered = new AlertEvaluator()
            .Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 170)))
            .Single();

        var active = new ActiveAlert(_region, triggered, T0);

        await history.AppendRaisedAsync(RaisedAlert.From(active));
        await history.AppendResolvedAsync(ResolvedAlert.From(active, T0.AddMinutes(30)));

        var rows = await db.AlertEvents
            .Where(e => e.RegionId == _region)
            .OrderBy(e => e.Id)
            .AsNoTracking()
            .ToListAsync();

        Assert.Equal(2, rows.Count);
        Assert.Equal(AlertEventEntity.TypeRaised, rows[0].Type);
        Assert.Equal(AlertEventEntity.TypeResolved, rows[1].Type);
        Assert.Equal(T0, rows[0].OccurredAt);
        Assert.Equal(T0.AddMinutes(30), rows[1].OccurredAt);
        Assert.Equal("aqi-unhealthy", rows[1].RuleCode);
    }

    /// <summary>Toàn luồng với store Postgres thật: raise một lần, refresh, rồi resolve.</summary>
    [Fact]
    public async Task Full_flow_on_postgres_raises_once_then_resolves()
    {
        await using var db = NewContext();

        var sink = new RecordingAlertSink();
        var service = new AlertProcessingService(
            new EfRegionReadingStore(db, Options.Create(_options)),
            new AlertEvaluator(),
            new AlertStateTracker(new EfActiveAlertStore(db, NullLogger<EfActiveAlertStore>.Instance)),
            sink);

        for (var i = 0; i < 4; i++)
        {
            await service.HandleAsync(_region, EnviroMetrics.Aqi, 162, T0.AddMinutes(i));
            await service.HandleAsync(_region, EnviroMetrics.Humidity, 92, T0.AddMinutes(i));
        }

        Assert.Equal(
            ["aqi-unhealthy", "respiratory-risk"],
            sink.Raised.Select(r => r.RuleCode));

        await service.HandleAsync(_region, EnviroMetrics.Aqi, 40, T0.AddMinutes(10));

        Assert.Equal(
            ["aqi-unhealthy", "respiratory-risk"],
            sink.Resolved.Select(r => r.RuleCode).Order());

        await using var verify = NewContext();
        Assert.Empty(await verify.ActiveAlerts.Where(a => a.RegionId == _region).ToListAsync());
    }
}
