using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Adapters;
using EnviroWatch.Ingestion.Worker.Domain;
using EnviroWatch.Ingestion.Worker.Tests.Fakes;

namespace EnviroWatch.Ingestion.Worker.Tests;

/// <summary>Port "ingestor isolates a failing adapter…" + "store prefers WAQI for AQI…" của prototype.</summary>
public class RegionPollerTests
{
    private static readonly Region Hanoi = RegionCatalog.FindBySlug("hanoi")!;
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Isolates_a_failing_adapter_and_fills_every_metric_from_the_fallback()
    {
        var poller = new RegionPoller([new BrokenAdapter()], fallbackEnabled: true, scenario: null);

        var result = await poller.PollAsync(Hanoi, Now, CancellationToken.None);

        Assert.False(result.Statuses[0].Ok);
        Assert.Equal(Sources.OpenMeteo, result.Statuses[0].Adapter);
        Assert.Contains("network down", result.Statuses[0].Error);
        Assert.Equal(MetricUnits.Ordered, result.Selected.Select(m => m.Metric));
        Assert.All(result.Selected, m => Assert.Equal(Sources.SimulatedFallback, m.Source));
        Assert.Equal(13, result.FallbackFilled);
        Assert.Equal(1, result.AdapterFailures);
    }

    [Fact]
    public async Task One_broken_adapter_does_not_stop_the_others_and_fallback_only_fills_gaps()
    {
        var poller = new RegionPoller(
        [
            new BrokenAdapter(Sources.Waqi),
            new FixedAdapter(Sources.OpenMeteo, ("aqi", 90), ("temperature", 30)),
            new SimulatedAdapter(Sources.SimulatedNoise, new HashSet<string> { EnviroMetrics.Noise }),
        ], fallbackEnabled: true, scenario: null);

        var result = await poller.PollAsync(Hanoi, Now, CancellationToken.None);
        var by = result.Selected.ToDictionary(m => m.Metric);

        Assert.Equal(13, result.Selected.Count);
        Assert.Equal((90.0, Sources.OpenMeteo), (by["aqi"].Value, by["aqi"].Source)); // WAQI lỗi → rơi xuống Open-Meteo
        Assert.Equal(Sources.OpenMeteo, by["temperature"].Source);
        Assert.Equal(Sources.SimulatedNoise, by["noise"].Source);
        Assert.Equal(10, result.FallbackFilled); // 13 − aqi − temperature − noise
        Assert.Equal([false, true, true, true], result.Statuses.Select(s => s.Ok));
    }

    [Fact]
    public async Task Prefers_waqi_for_aqi_and_open_meteo_for_the_rest_with_true_source()
    {
        var poller = new RegionPoller(
        [
            new FixedAdapter(Sources.OpenMeteo, ("aqi", 90), ("temperature", 30)),
            new FixedAdapter(Sources.Waqi, ("aqi", 110), ("temperature", 31)),
        ], fallbackEnabled: false, scenario: null);

        var result = await poller.PollAsync(Hanoi, Now, CancellationToken.None);
        var by = result.Selected.ToDictionary(m => m.Metric);

        Assert.Equal(2, result.Selected.Count); // đúng MỘT số đo mỗi metric
        Assert.Equal((110.0, Sources.Waqi), (by["aqi"].Value, by["aqi"].Source));
        Assert.Equal((30.0, Sources.OpenMeteo), (by["temperature"].Value, by["temperature"].Source));
    }

    [Fact]
    public async Task Without_fallback_a_broken_source_simply_yields_nothing()
    {
        var poller = new RegionPoller([new BrokenAdapter()], fallbackEnabled: false, scenario: null);

        var result = await poller.PollAsync(Hanoi, Now, CancellationToken.None);

        Assert.Empty(result.Selected);
        Assert.Equal(0, result.FallbackFilled);
    }

    [Fact]
    public async Task Drops_unknown_metrics_and_non_finite_values()
    {
        var poller = new RegionPoller(
            [new FixedAdapter(Sources.OpenMeteo, ("aqi", double.NaN), ("radiation", 5), ("pm25", double.PositiveInfinity), ("pm10", 40))],
            fallbackEnabled: false, scenario: null);

        var result = await poller.PollAsync(Hanoi, Now, CancellationToken.None);

        Assert.Equal(["pm10"], result.Selected.Select(m => m.Metric));
        Assert.Equal(1, result.Statuses[0].Count);
    }

    [Fact]
    public async Task Cancellation_from_the_host_is_not_swallowed()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var poller = new RegionPoller([new CancellingAdapter()], fallbackEnabled: true, scenario: null);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => poller.PollAsync(Hanoi, Now, cts.Token));
    }

    private sealed class CancellingAdapter : IDataSourceAdapter
    {
        public string Name => "cancelling";

        public Task<IReadOnlyList<RawMeasurement>> FetchAsync(Region region, DateTimeOffset now, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<RawMeasurement>>([]);
        }
    }
}
