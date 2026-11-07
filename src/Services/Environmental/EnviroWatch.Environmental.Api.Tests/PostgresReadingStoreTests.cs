using EnviroWatch.Contracts.Regions;
using EnviroWatch.Environmental.Api.Data;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Domain.InMemory;
using EnviroWatch.Environmental.Api.Tests.Infrastructure;

namespace EnviroWatch.Environmental.Api.Tests;

/// <summary>
/// <see cref="PostgresReadingStore"/> trên database test riêng (<c>environmental_test_&lt;guid&gt;</c>).
/// Cần <c>docker compose up -d postgres</c>; không chạm <c>environmental_db</c>, RabbitMQ hay service đang chạy.
/// </summary>
[Collection("postgres")]
public sealed class PostgresReadingStoreTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _db;
    private readonly PostgresReadingStore _store;

    public PostgresReadingStoreTests(PostgresTestDatabase db)
    {
        _db = db;
        _store = new PostgresReadingStore(db.DataSource);
    }

    public Task InitializeAsync() => _db.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Bootstrapper_creates_readings_on_a_phase0_database_and_is_idempotent()
    {
        // Fixture đã tạo "SchemaMarkers" TRƯỚC rồi mới bootstrap (đúng tình huống Phase 0). Chạy thêm hai lần nữa.
        await _db.BootstrapAsync();
        await _db.BootstrapAsync();

        Assert.Equal(1, await _db.ScalarAsync("SELECT count(*) FROM \"SchemaMarkers\""));
        Assert.Equal(1, await _db.ScalarAsync("SELECT count(*) FROM information_schema.tables WHERE table_name = 'readings'"));
        Assert.Equal(1, await _db.ScalarAsync(
            "SELECT count(*) FROM pg_indexes WHERE tablename = 'readings' AND indexname = 'pk_readings'"));
        Assert.Equal(1, await _db.ScalarAsync("SELECT count(*) FROM pg_indexes WHERE tablename = 'readings'"));
    }

    [Fact]
    public async Task On_conflict_turns_three_identical_inserts_into_one_row()
    {
        var row = TestData.Row("aqi", 162, TestData.Now);

        Assert.True((await _store.InsertAsync(row)).Inserted);
        Assert.False((await _store.InsertAsync(row)).Inserted);
        Assert.False((await _store.InsertAsync(row with { Source = "waqi" })).Inserted);

        Assert.Equal(1, await _db.ScalarAsync("SELECT count(*) FROM readings"));
    }

    [Fact]
    public async Task Concurrent_duplicates_still_produce_one_row()
    {
        var row = TestData.Row("pm25", 41.2, TestData.Now);
        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => _store.InsertAsync(row)));

        Assert.Single(results, r => r.Inserted);
        Assert.Equal(1, await _db.ScalarAsync("SELECT count(*) FROM readings"));
    }

    [Fact]
    public async Task Conflicting_duplicate_keeps_the_first_value_and_reports_it()
    {
        await _store.InsertAsync(TestData.Row("aqi", 162, TestData.Now));
        var second = await _store.InsertAsync(TestData.Row("aqi", 40, TestData.Now));

        Assert.False(second.Inserted);
        Assert.Equal(162, second.ExistingValue);
        Assert.Equal(162, await _db.ScalarAsync("SELECT value::bigint FROM readings"));
    }

    [Fact]
    public async Task Sub_microsecond_difference_is_the_same_key_after_round_trip()
    {
        // Căn về đầu micro giây trước, để +1 và +9 tick chắc chắn nằm trong CÙNG micro giây đó.
        var micro = TimePrecision.ToStorage(TestData.Now);
        await _store.InsertAsync(TestData.Row("aqi", 1, micro.AddTicks(1)) with { RecordedAt = micro.AddTicks(1) });
        var again = await _store.InsertAsync(TestData.Row("aqi", 1, micro) with { RecordedAt = micro.AddTicks(9) });
        var nextMicro = await _store.InsertAsync(TestData.Row("aqi", 1, micro) with { RecordedAt = micro.AddTicks(10) });

        Assert.False(again.Inserted);
        Assert.True(nextMicro.Inserted);
        var latest = Assert.Single(await _store.GetLatestAsync([TestData.Hanoi.Id], ["aqi"]));
        Assert.Equal(micro.AddTicks(10), latest.RecordedAt);
    }

    [Fact]
    public async Task Latest_follows_recorded_at_not_arrival_order()
    {
        await _store.InsertAsync(TestData.Row("aqi", 40, TestData.Now));
        await _store.InsertAsync(TestData.Row("aqi", 162, TestData.Now.AddMinutes(-15))); // tới sau, cũ hơn
        await _store.InsertAsync(TestData.Row("humidity", 92, TestData.Now.AddMinutes(-15)));
        await _store.InsertAsync(TestData.Row("aqi", 300, TestData.Now, TestData.Delhi));

        var latest = await _store.GetLatestAsync([TestData.Hanoi.Id], ["aqi", "humidity", "noise"]);

        Assert.Equal(2, latest.Count); // noise chưa có dữ liệu → không có dòng
        Assert.Equal(40, latest.Single(r => r.Metric == "aqi").Value);
        Assert.Equal(92, latest.Single(r => r.Metric == "humidity").Value);
    }

    [Fact]
    public async Task Buckets_match_the_in_memory_store_for_every_width()
    {
        // Dữ liệu cố ý rơi ĐÚNG ranh giới bucket, sát ranh giới (±1 µs) và rải ngẫu nhiên (seed cố định).
        var memory = new InMemoryReadingStore();
        var b0 = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        var rng = new Random(20261107);
        var times = new List<DateTimeOffset>();
        for (var h = 0; h < 72; h++)
        {
            times.Add(b0.AddHours(h));
            times.Add(b0.AddHours(h).AddMinutes(15).AddTicks(-10));
            times.Add(b0.AddHours(h).AddMinutes(30).AddTicks(10));
            times.Add(b0.AddHours(h).AddSeconds(rng.Next(0, 3600)).AddTicks(rng.Next(0, 10_000_000)));
        }

        foreach (var t in times.Distinct())
        {
            var row = TestData.Row("pm25", Math.Round(rng.NextDouble() * 200, 3), t);
            await _store.InsertAsync(row);
            await memory.InsertAsync(row);
        }

        var from = b0.AddHours(1).AddMinutes(7);
        var to = b0.AddHours(70).AddMinutes(41);
        foreach (var width in BucketPlanner.Ladder)
        {
            var pg = await _store.GetBucketsAsync(TestData.Hanoi.Id, "pm25", from, to, width);
            var mem = await memory.GetBucketsAsync(TestData.Hanoi.Id, "pm25", from, to, width);

            Assert.True(pg.Count > 0);
            Assert.Equal(mem.Count, pg.Count);
            for (var i = 0; i < pg.Count; i++)
            {
                Assert.Equal(mem[i].Start, pg[i].Start);
                Assert.Equal(mem[i].Count, pg[i].Count);
                Assert.Equal(mem[i].Min, pg[i].Min);
                Assert.Equal(mem[i].Max, pg[i].Max);
                // avg của Postgres dùng thuật toán tích lũy khác LINQ — chỉ có thể lệch ở chữ số cuối.
                Assert.Equal(mem[i].Avg, pg[i].Avg, 1e-9);
            }
        }
    }

    [Fact]
    public async Task Buckets_give_exact_average_and_skip_empty_buckets()
    {
        var b0 = new DateTimeOffset(2026, 11, 7, 3, 0, 0, TimeSpan.Zero);
        foreach (var (v, m) in new[] { (10.0, 0), (20.0, 4), (30.0, 9), (40.0, 14) })
        {
            await _store.InsertAsync(TestData.Row("pm25", v, b0.AddMinutes(m)));
        }

        await _store.InsertAsync(TestData.Row("pm25", 5, b0.AddMinutes(45))); // bucket 03:15 và 03:30 rỗng

        var buckets = await _store.GetBucketsAsync(TestData.Hanoi.Id, "pm25", b0, b0.AddHours(1), TimeSpan.FromMinutes(15));

        Assert.Collection(buckets,
            b => Assert.Equal(new HistoryBucket(b0, 25, 10, 40, 4), b),
            b => Assert.Equal(new HistoryBucket(b0.AddMinutes(45), 5, 5, 5, 1), b));
    }

    [Fact]
    public async Task Window_bounds_are_inclusive()
    {
        var from = new DateTimeOffset(2026, 11, 7, 3, 0, 0, TimeSpan.Zero);
        var to = from.AddHours(1);
        await _store.InsertAsync(TestData.Row("pm25", 1, from));
        await _store.InsertAsync(TestData.Row("pm25", 2, to));
        await _store.InsertAsync(TestData.Row("pm25", 3, from.AddTicks(-10)));
        await _store.InsertAsync(TestData.Row("pm25", 4, to.AddTicks(10)));

        var buckets = await _store.GetBucketsAsync(TestData.Hanoi.Id, "pm25", from, to, TimeSpan.FromHours(1));
        Assert.Equal(2, buckets.Sum(b => b.Count));
    }

    [Fact]
    public async Task Map_query_returns_one_row_per_region_metric_with_data()
    {
        foreach (var region in RegionCatalog.All.Take(10))
        {
            await _store.InsertAsync(TestData.Row("aqi", 50, TestData.Now, region));
            await _store.InsertAsync(TestData.Row("aqi", 60, TestData.Now.AddMinutes(-15), region));
        }

        var latest = await _store.GetLatestAsync(RegionCatalog.All.Select(r => r.Id).ToArray(), ReadingQueryService.MapMetrics);
        Assert.Equal(10, latest.Count);
        Assert.All(latest, r => Assert.Equal(50, r.Value));
    }
}
