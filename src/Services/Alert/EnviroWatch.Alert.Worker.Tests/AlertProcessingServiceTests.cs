using EnviroWatch.Alert.Worker.Domain;
using EnviroWatch.Alert.Worker.Domain.InMemory;
using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.Alert.Worker.Tests;

/// <summary>
/// Test lõi xử lý theo đúng cách Alert Service nhận dữ liệu thật: mỗi lần một metric
/// (khác prototype, nơi cả 13 metric tới cùng lúc). Bao gồm cả TTL của snapshot.
/// </summary>
public class AlertProcessingServiceTests
{
    private static readonly Guid Region = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 5, 0, 0, TimeSpan.Zero);

    private readonly RecordingAlertSink _sink = new();
    private readonly InMemoryActiveAlertStore _alerts = new();
    private readonly AlertOptions _options = new();
    private AlertProcessingService Build() => new(
        new InMemoryRegionReadingStore(_options),
        new AlertEvaluator(),
        new AlertStateTracker(_alerts),
        _sink);

    [Fact]
    public async Task Single_metric_measurement_raises_the_single_rule()
    {
        var service = Build();

        await service.HandleAsync(Region, EnviroMetrics.Aqi, 162, T0);

        var raised = Assert.Single(_sink.Raised);
        Assert.Equal("aqi-unhealthy", raised.RuleCode);
        Assert.False(raised.IsComposite);
        Assert.Equal(T0, raised.Since);
    }

    /// <summary>
    /// Composite chỉ kích hoạt khi metric thứ hai về — điều prototype không phải xử lý
    /// vì nó luôn có snapshot đầy đủ.
    /// </summary>
    [Fact]
    public async Task Composite_rule_waits_for_the_second_metric()
    {
        var service = Build();

        await service.HandleAsync(Region, EnviroMetrics.Aqi, 162, T0);

        Assert.Equal(["aqi-unhealthy"], _sink.Raised.Select(r => r.RuleCode));

        await service.HandleAsync(Region, EnviroMetrics.Humidity, 92, T0.AddMinutes(1));

        Assert.Equal(["aqi-unhealthy", "respiratory-risk"], _sink.Raised.Select(r => r.RuleCode));
    }

    /// <summary>Chống báo trùng ở mức toàn luồng: cùng số đo gửi 5 lần chỉ ra MỘT alert.</summary>
    [Fact]
    public async Task Repeating_the_same_measurement_raises_only_once()
    {
        var service = Build();

        for (var i = 0; i < 5; i++)
        {
            await service.HandleAsync(Region, EnviroMetrics.Aqi, 162, T0.AddMinutes(i));
            await service.HandleAsync(Region, EnviroMetrics.Humidity, 92, T0.AddMinutes(i));
        }

        Assert.Equal(2, _sink.Raised.Count);
        Assert.Equal(["aqi-unhealthy", "respiratory-risk"], _sink.Raised.Select(r => r.RuleCode));
        Assert.Empty(_sink.Resolved);
    }

    [Fact]
    public async Task Resolves_when_values_return_to_normal()
    {
        var service = Build();

        await service.HandleAsync(Region, EnviroMetrics.Aqi, 162, T0);
        await service.HandleAsync(Region, EnviroMetrics.Humidity, 92, T0.AddMinutes(1));
        await service.HandleAsync(Region, EnviroMetrics.Aqi, 40, T0.AddMinutes(2));

        Assert.Equal(2, _sink.Raised.Count);
        Assert.Equal(
            ["aqi-unhealthy", "respiratory-risk"],
            _sink.Resolved.Select(r => r.RuleCode).Order());
        Assert.Empty(await _alerts.GetActiveAsync(Region));
    }

    // ---------------- TTL (quyết định §9.3 của design doc) ----------------

    /// <summary>
    /// Reading cũ hơn <see cref="AlertOptions.ReadingTtl"/> KHÔNG được ghép vào luật composite.
    /// </summary>
    [Fact]
    public async Task Stale_reading_is_not_used_by_composite_rule()
    {
        var service = Build();

        await service.HandleAsync(Region, EnviroMetrics.Humidity, 92, T0);

        // 31 phút sau (TTL mặc định 30 phút) humidity đã quá hạn.
        await service.HandleAsync(Region, EnviroMetrics.Aqi, 162, T0.AddMinutes(31));

        Assert.Equal(["aqi-unhealthy"], _sink.Raised.Select(r => r.RuleCode));
        Assert.DoesNotContain("respiratory-risk", _sink.Raised.Select(r => r.RuleCode));
    }

    [Fact]
    public async Task Reading_exactly_at_the_ttl_boundary_is_still_used()
    {
        var service = Build();

        await service.HandleAsync(Region, EnviroMetrics.Humidity, 92, T0);
        await service.HandleAsync(Region, EnviroMetrics.Aqi, 162, T0.Add(_options.ReadingTtl));

        Assert.Contains("respiratory-risk", _sink.Raised.Select(r => r.RuleCode));
    }

    [Fact]
    public async Task Ttl_is_configurable()
    {
        _options.ReadingTtl = TimeSpan.FromMinutes(5);

        var service = Build();

        await service.HandleAsync(Region, EnviroMetrics.Humidity, 92, T0);
        await service.HandleAsync(Region, EnviroMetrics.Aqi, 162, T0.AddMinutes(6));

        Assert.DoesNotContain("respiratory-risk", _sink.Raised.Select(r => r.RuleCode));
    }

    [Fact]
    public void Default_ttl_is_30_minutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(30), new AlertOptions().ReadingTtl);
    }

    // ---------------- dữ liệu rác ----------------

    [Theory]
    [InlineData("khong-phai-metric")]
    [InlineData("")]
    public async Task Unknown_metric_is_ignored(string metric)
    {
        var service = Build();

        var change = await service.HandleAsync(Region, metric, 9999, T0);

        Assert.True(change.IsEmpty);
        Assert.Empty(_sink.Raised);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public async Task Non_finite_value_is_ignored(double value)
    {
        var service = Build();

        var change = await service.HandleAsync(Region, EnviroMetrics.Aqi, value, T0);

        Assert.True(change.IsEmpty);
        Assert.Empty(_sink.Raised);
    }

    [Fact]
    public async Task Late_measurement_does_not_overwrite_a_newer_one()
    {
        var service = Build();

        await service.HandleAsync(Region, EnviroMetrics.Aqi, 162, T0.AddMinutes(5));

        // Message tới trễ với timestamp cũ hơn: không được xóa alert đang active.
        await service.HandleAsync(Region, EnviroMetrics.Aqi, 40, T0);

        Assert.Single(_sink.Raised);
        Assert.Empty(_sink.Resolved);
    }

    // ---------------- map sang event của contract ----------------

    [Fact]
    public async Task Single_rule_maps_to_AlertTriggered()
    {
        var service = Build();

        await service.HandleAsync(Region, EnviroMetrics.Aqi, 162, T0);

        var evt = AlertEventFactory.ToAlertTriggered(Assert.Single(_sink.Raised));

        Assert.Equal(Region, evt.RegionId);
        Assert.Equal(AlertRuleIds.For("aqi-unhealthy"), evt.RuleId);
        Assert.Equal(AlertSeverity.Warning, evt.Severity);
        Assert.Equal(EnviroMetrics.Aqi, evt.Metric);
        Assert.Equal(162, evt.Value);
        Assert.Equal(151, evt.Threshold);
        Assert.Equal(T0, evt.Timestamp);
    }

    [Fact]
    public async Task Composite_rule_maps_to_CompositeAlertTriggered()
    {
        var service = Build();

        await service.HandleAsync(Region, EnviroMetrics.Aqi, 162, T0);
        await service.HandleAsync(Region, EnviroMetrics.Humidity, 92, T0.AddMinutes(1));

        var raised = _sink.Raised.Single(r => r.RuleCode == "respiratory-risk");
        var evt = AlertEventFactory.ToCompositeAlertTriggered(raised);

        Assert.Equal(Region, evt.RegionId);
        Assert.Equal(AlertRuleIds.For("respiratory-risk"), evt.RuleId);
        Assert.Equal(AlertSeverity.Warning, evt.Severity);
        Assert.Equal(T0.AddMinutes(1), evt.Timestamp);
        Assert.StartsWith("Humid, polluted air", evt.Advice);

        Assert.Collection(
            evt.Conditions,
            c =>
            {
                Assert.Equal(EnviroMetrics.Aqi, c.Metric);
                Assert.Equal(162, c.Value);
                Assert.Equal(101, c.Threshold);
                Assert.Equal(">=", c.Comparator);
            },
            c =>
            {
                Assert.Equal(EnviroMetrics.Humidity, c.Metric);
                Assert.Equal(92, c.Value);
                Assert.Equal(85, c.Threshold);
                Assert.Equal(">=", c.Comparator);
            });
    }

    [Fact]
    public async Task Mapping_the_wrong_event_type_throws()
    {
        var service = Build();

        await service.HandleAsync(Region, EnviroMetrics.Wind, 40, T0);
        await service.HandleAsync(Region, EnviroMetrics.Rainfall, 3, T0);
        await service.HandleAsync(Region, EnviroMetrics.Noise, 90, T0);

        var storm = _sink.Raised.Single(r => r.RuleCode == "storm");
        var single = _sink.Raised.Single(r => r.RuleCode == "harmful-noise");

        Assert.Throws<InvalidOperationException>(() => AlertEventFactory.ToAlertTriggered(storm));
        Assert.Throws<InvalidOperationException>(() => AlertEventFactory.ToCompositeAlertTriggered(single));
    }
}
