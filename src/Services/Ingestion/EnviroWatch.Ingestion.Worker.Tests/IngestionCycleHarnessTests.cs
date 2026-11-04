using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Adapters;
using EnviroWatch.Ingestion.Worker.Domain;
using EnviroWatch.Ingestion.Worker.Hosting;
using EnviroWatch.Ingestion.Worker.Messaging;
using EnviroWatch.Ingestion.Worker.Tests.Fakes;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace EnviroWatch.Ingestion.Worker.Tests;

/// <summary>
/// Publish qua MassTransit TEST HARNESS (in-memory) — không chạm RabbitMQ / queue của container (QUY TẮC 4).
/// </summary>
public class IngestionCycleHarnessTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 5, 0, 0, TimeSpan.Zero);

    private static async Task<(ServiceProvider Provider, ITestHarness Harness)> StartHarnessAsync()
    {
        var provider = new ServiceCollection()
            .AddMassTransitTestHarness()
            .BuildServiceProvider(validateScopes: true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        return (provider, harness);
    }

    private static IngestionCycle Cycle(RegionPoller poller, IMeasurementSink sink) =>
        new(poller, sink, RegionCatalog.All, maxConcurrency: 4, new FixedTimeProvider(Now), NullLogger<IngestionCycle>.Instance);

    [Fact]
    public async Task One_cycle_publishes_one_event_per_metric_per_region()
    {
        var (provider, harness) = await StartHarnessAsync();
        await using var _ = provider;
        var sink = new MassTransitMeasurementSink(provider.GetRequiredService<IBus>());
        var poller = new RegionPoller([new SimulatedAdapter()], fallbackEnabled: false, scenario: null);

        var summary = await Cycle(poller, sink).RunOnceAsync(CancellationToken.None);

        var events = harness.Published.Select<MeasurementRecorded>().Select(p => p.Context.Message).ToList();
        Assert.Equal(28 * 13, summary.Published);
        Assert.Equal(364, events.Count);
        Assert.Equal(0, summary.FailedRegions);

        // mỗi (region, metric) đúng MỘT event
        Assert.Equal(364, events.Select(e => (e.RegionId, e.Metric)).Distinct().Count());
        Assert.Equal(RegionCatalog.All.Select(r => r.Id).OrderBy(x => x), events.Select(e => e.RegionId).Distinct().OrderBy(x => x));
        Assert.All(events, e =>
        {
            Assert.True(EnviroMetrics.All.Contains(e.Metric));
            Assert.Equal(MetricUnits.Of(e.Metric), e.Unit);
            Assert.Equal(Sources.Simulated, e.Source);
            Assert.Equal(Now, e.Timestamp); // thời điểm POLL
            Assert.Equal(TimeSpan.Zero, e.Timestamp.Offset);
        });
        Assert.All(events.Where(e => e.Metric is EnviroMetrics.Aqi or EnviroMetrics.Uv), e => Assert.Equal("", e.Unit));
    }

    [Fact]
    public async Task A_failing_region_does_not_stop_the_other_27()
    {
        var (provider, harness) = await StartHarnessAsync();
        await using var _ = provider;
        var sink = new FailForRegionSink(new MassTransitMeasurementSink(provider.GetRequiredService<IBus>()), "hanoi");
        var poller = new RegionPoller([new SimulatedAdapter()], fallbackEnabled: false, scenario: null);

        var summary = await Cycle(poller, sink).RunOnceAsync(CancellationToken.None);

        var events = harness.Published.Select<MeasurementRecorded>().Select(p => p.Context.Message).ToList();
        Assert.Equal(1, summary.FailedRegions);
        Assert.Equal(27 * 13, summary.Published);
        Assert.Equal(27 * 13, events.Count);
        Assert.DoesNotContain(events, e => e.RegionId == RegionCatalog.FindBySlug("hanoi")!.Id);
    }

    [Fact]
    public async Task Scenario_values_are_published_with_source_scenario()
    {
        var (provider, harness) = await StartHarnessAsync();
        await using var _ = provider;
        var sink = new MassTransitMeasurementSink(provider.GetRequiredService<IBus>());
        var scenario = new ScenarioOverride("hanoi", new Dictionary<string, double> { ["aqi"] = 162, ["humidity"] = 92 });
        var poller = new RegionPoller([new SimulatedAdapter()], fallbackEnabled: false, scenario);

        await Cycle(poller, sink).RunOnceAsync(CancellationToken.None);

        var hanoiId = RegionCatalog.FindBySlug("hanoi")!.Id;
        var hanoi = harness.Published.Select<MeasurementRecorded>().Select(p => p.Context.Message)
            .Where(e => e.RegionId == hanoiId).ToDictionary(e => e.Metric);
        Assert.Equal(13, hanoi.Count);
        Assert.Equal((162.0, Sources.Scenario), (hanoi["aqi"].Value, hanoi["aqi"].Source));
        Assert.Equal((92.0, Sources.Scenario), (hanoi["humidity"].Value, hanoi["humidity"].Source));
    }

    private sealed class FailForRegionSink : IMeasurementSink
    {
        private readonly IMeasurementSink _inner;
        private readonly string _failSlug;

        public FailForRegionSink(IMeasurementSink inner, string failSlug)
        {
            _inner = inner;
            _failSlug = failSlug;
        }

        public Task PublishAsync(Region region, IReadOnlyList<RawMeasurement> measurements, DateTimeOffset at, CancellationToken ct) =>
            region.Slug == _failSlug
                ? throw new InvalidOperationException("broker unreachable (simulated)")
                : _inner.PublishAsync(region, measurements, at, ct);
    }
}
