using EnviroWatch.Contracts.Regions;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Domain.InMemory;
using EnviroWatch.Environmental.Api.Domain.Simulation;
using EnviroWatch.Environmental.Api.Tests.Infrastructure;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Environmental.Api.Tests;

public class ReadingQueryServiceTests
{
    private readonly InMemoryReadingStore _store = new();
    private readonly ManualTimeProvider _time = new(TestData.Now);
    private readonly ReadingQueryService _queries;

    public ReadingQueryServiceTests()
    {
        _queries = new ReadingQueryService(_store, _time, Options.Create(new EnvironmentalOptions()));
    }

    [Fact]
    public async Task Current_always_has_13_entries_in_order_with_null_for_missing_metrics()
    {
        await _store.InsertAsync(TestData.Row("aqi", 162, TestData.Now));
        await _store.InsertAsync(TestData.Row("humidity", 92, TestData.Now));

        var current = await _queries.GetCurrentAsync(TestData.Hanoi);

        Assert.Equal(MetricDefinitions.OrderedNames, current.Metrics.Select(m => m.Definition.Metric));
        Assert.Equal(162, current.Metrics[0].Reading!.Value);
        Assert.Equal("Unhealthy", current.Metrics[0].Category!.Label);

        var missing = current.Metrics.Single(m => m.Definition.Metric == "noise");
        Assert.Null(missing.Reading);
        Assert.Null(missing.Category);
        Assert.Null(missing.Stale);
        Assert.Equal(11, current.Metrics.Count(m => m.Reading is null));
    }

    [Fact]
    public async Task Region_without_data_still_returns_13_empty_entries()
    {
        var current = await _queries.GetCurrentAsync(TestData.Delhi);

        Assert.Equal(13, current.Metrics.Count);
        Assert.All(current.Metrics, m => Assert.Null(m.Reading));
        Assert.Null(current.UpdatedAt);
    }

    [Fact]
    public async Task Late_older_message_does_not_move_current_backwards()
    {
        var t2 = TestData.Now;
        var t1 = t2.AddMinutes(-15);

        await _store.InsertAsync(TestData.Row("aqi", 40, t2));
        await _store.InsertAsync(TestData.Row("aqi", 162, t1)); // tới SAU nhưng cũ HƠN

        var aqi = (await _queries.GetCurrentAsync(TestData.Hanoi)).Metrics[0];
        Assert.Equal(40, aqi.Reading!.Value);
        Assert.Equal(TimePrecision.ToStorage(t2), aqi.Reading.RecordedAt);

        var history = await _queries.GetHistoryAsync(TestData.Hanoi, new HistoryRequest(MetricDefinitions.Find("aqi")!, 24));
        Assert.Equal(2, history.Points.Sum(p => p.Count));
    }

    [Fact]
    public async Task Stale_flag_flips_strictly_after_StaleAfter()
    {
        var at = TestData.Now.AddMinutes(-30);
        await _store.InsertAsync(TestData.Row("aqi", 50, at));

        _time.Set(TimePrecision.ToStorage(at) + TimeSpan.FromMinutes(30));
        Assert.False((await _queries.GetCurrentAsync(TestData.Hanoi)).Metrics[0].Stale);

        _time.Advance(TimeSpan.FromTicks(10));
        Assert.True((await _queries.GetCurrentAsync(TestData.Hanoi)).Metrics[0].Stale);
    }

    [Fact]
    public async Task UpdatedAt_is_the_newest_recorded_at_across_metrics()
    {
        await _store.InsertAsync(TestData.Row("aqi", 50, TestData.Now.AddMinutes(-20)));
        await _store.InsertAsync(TestData.Row("uv", 3, TestData.Now.AddMinutes(-5)));

        var current = await _queries.GetCurrentAsync(TestData.Hanoi);
        Assert.Equal(TimePrecision.ToStorage(TestData.Now.AddMinutes(-5)), current.UpdatedAt);
    }

    [Fact]
    public async Task History_buckets_have_the_right_count_and_average()
    {
        // Bucket 15 phút [03:00, 03:15): 10, 20, 30, 40 → avg 25; bucket [03:15, 03:30): 5, 7 → avg 6.
        var b0 = new DateTimeOffset(2026, 11, 7, 3, 0, 0, TimeSpan.Zero);
        double[] first = [10, 20, 30, 40];
        for (var i = 0; i < first.Length; i++)
        {
            await _store.InsertAsync(TestData.Row("pm25", first[i], b0.AddMinutes(i * 3)));
        }

        await _store.InsertAsync(TestData.Row("pm25", 5, b0.AddMinutes(15)));
        await _store.InsertAsync(TestData.Row("pm25", 7, b0.AddMinutes(29).AddSeconds(59)));
        await _store.InsertAsync(TestData.Row("aqi", 999, b0.AddMinutes(1))); // metric khác — không được lẫn vào
        await _store.InsertAsync(TestData.Row("pm25", 999, b0.AddMinutes(1), TestData.Delhi)); // vùng khác

        _time.Set(b0.AddMinutes(40));
        var series = await _queries.GetHistoryAsync(TestData.Hanoi, new HistoryRequest(MetricDefinitions.Find("pm25")!, 24));

        Assert.Equal(TimeSpan.FromMinutes(15), series.BucketWidth);
        Assert.Collection(series.Points,
            p => Assert.Equal(new HistoryBucket(b0, 25, 10, 40, 4), p),
            p => Assert.Equal(new HistoryBucket(b0.AddMinutes(15), 6, 5, 7, 2), p));
    }

    [Fact]
    public async Task History_window_excludes_points_older_than_hours()
    {
        await _store.InsertAsync(TestData.Row("pm25", 1, TestData.Now.AddHours(-2)));
        await _store.InsertAsync(TestData.Row("pm25", 2, TestData.Now.AddMinutes(-30)));

        var series = await _queries.GetHistoryAsync(TestData.Hanoi, new HistoryRequest(MetricDefinitions.Find("pm25")!, 1));
        Assert.Equal(2, Assert.Single(series.Points).Avg);
        Assert.Equal(series.To - TimeSpan.FromHours(1), series.From);
    }

    [Fact]
    public async Task Map_has_28_regions_in_catalog_order_with_null_alerts_and_simulated_wind()
    {
        await _store.InsertAsync(TestData.Row("aqi", 162, TestData.Now));
        await _store.InsertAsync(TestData.Row("pm25", 70.3, TestData.Now));
        await _store.InsertAsync(TestData.Row("aqi", 250, TestData.Now, TestData.Delhi));

        var map = await _queries.GetMapAsync();

        Assert.Equal(RegionCatalog.All.Select(r => r.Slug), map.Select(e => e.Region.Slug));
        Assert.All(map, e => Assert.Null(e.ActiveAlerts));

        var hanoi = map.Single(e => e.Region.Slug == "hanoi");
        Assert.Equal(162, hanoi.Aqi!.Value);
        Assert.Equal("Unhealthy", hanoi.Category.Label);
        Assert.Equal(70.3, hanoi.Pm25);
        Assert.Null(hanoi.Temperature);
        Assert.Equal(WindDirectionSimulator.For("hanoi", TestData.Now), hanoi.WindDirectionDegrees);

        Assert.Equal("Very unhealthy", map.Single(e => e.Region.Slug == "delhi").Category.Label);

        var empty = map.Single(e => e.Region.Slug == "tokyo");
        Assert.Null(empty.Aqi);
        Assert.Same(Category.NoData, empty.Category);
    }
}
