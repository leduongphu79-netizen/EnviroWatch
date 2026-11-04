using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Domain;
using EnviroWatch.Ingestion.Worker.Domain.Simulation;
using EnviroWatch.Ingestion.Worker.Tests.Fakes;

namespace EnviroWatch.Ingestion.Worker.Tests;

/// <summary>
/// Khoảng hợp lệ từng metric — áp cho mọi nguồn, trước khi chọn nguồn ưu tiên.
/// Bao gồm ca thật từ smoke 3a: WAQI Bangkok báo 0 °C (Open-Meteo 27,7 °C).
/// </summary>
public class MetricRangeTests
{
    private static readonly Region Bangkok = RegionCatalog.FindBySlug("bangkok")!;
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Every_metric_has_a_range_and_simulator_output_is_always_inside_it()
    {
        Assert.Equal(EnviroMetrics.All.OrderBy(x => x), MetricRanges.All.Keys.OrderBy(x => x));

        // 28 region × 48 thời điểm (mỗi 30 phút trong ngày): simulator không bao giờ bị loại oan.
        foreach (var region in RegionCatalog.All)
        {
            for (var i = 0; i < 48; i++)
            {
                foreach (var m in EnvironmentSimulator.Generate(region, Now.AddMinutes(30 * i), Sources.Simulated))
                {
                    Assert.True(MetricRanges.IsValid(m.Metric, m.Value), $"{region.Slug} {m.Metric}={m.Value}");
                }
            }
        }
    }

    [Theory]
    [InlineData("temperature", -60, true)]
    [InlineData("temperature", 60, true)]
    [InlineData("temperature", 60.1, false)]
    [InlineData("temperature", -61, false)]
    [InlineData("humidity", 100, true)]
    [InlineData("humidity", 101, false)]
    [InlineData("humidity", -1, false)]
    [InlineData("aqi", 999, true)]
    [InlineData("aqi", 1000, false)]
    [InlineData("pm25", -0.1, false)]
    [InlineData("uv", 20, true)]
    [InlineData("uv", 21, false)]
    [InlineData("rainfall", -1, false)]
    [InlineData("wind", 400, true)]
    [InlineData("wind", 401, false)]
    [InlineData("noise", 140, true)]
    [InlineData("noise", 141, false)]
    [InlineData("radiation", 1, false)]
    public void Bounds_are_inclusive(string metric, double value, bool valid)
    {
        Assert.Equal(valid, MetricRanges.IsValid(metric, value));
    }

    [Fact]
    public async Task Out_of_range_values_are_dropped_before_priority_so_the_next_source_wins()
    {
        // Open-Meteo báo nhiệt độ 85 °C (phi lý) và độ ẩm 140 %: bị bỏ → nguồn xếp kế tiếp (simulated) thắng.
        var poller = new RegionPoller(
        [
            new FixedAdapter(Sources.OpenMeteo, ("aqi", 70), ("temperature", 85), ("humidity", 140)),
            new FixedAdapter(Sources.Simulated, ("temperature", 27.7), ("humidity", 81)),
        ], fallbackEnabled: false, scenario: null);

        var result = await poller.PollAsync(Bangkok, Now, CancellationToken.None);
        var by = result.Selected.ToDictionary(m => m.Metric);

        Assert.Equal((70.0, Sources.OpenMeteo), (by["aqi"].Value, by["aqi"].Source));
        Assert.Equal((27.7, Sources.Simulated), (by["temperature"].Value, by["temperature"].Source));
        Assert.Equal((81.0, Sources.Simulated), (by["humidity"].Value, by["humidity"].Source));
        Assert.Equal(
            [("temperature", 85.0, Sources.OpenMeteo), ("humidity", 140.0, Sources.OpenMeteo)],
            result.Rejected.Select(r => (r.Metric, r.Value, r.Source)));
        Assert.Equal(1, result.Statuses[0].Count); // Open-Meteo chỉ còn 1 metric hợp lệ
    }

    [Fact]
    public async Task When_open_meteo_fails_an_out_of_range_waqi_aqi_is_replaced_by_the_fallback_not_published()
    {
        var poller = new RegionPoller(
        [
            new BrokenAdapter(Sources.OpenMeteo),
            new FixedAdapter(Sources.Waqi, ("aqi", 1200)),
        ], fallbackEnabled: true, scenario: null);

        var result = await poller.PollAsync(Bangkok, Now, CancellationToken.None);
        var aqi = result.Selected.Single(m => m.Metric == EnviroMetrics.Aqi);

        Assert.Equal(Sources.SimulatedFallback, aqi.Source); // đúng nhãn fallback, không phải "waqi"
        Assert.NotEqual(1200, aqi.Value);
        Assert.Contains(result.Rejected, r => r.Metric == EnviroMetrics.Aqi && r.Value == 1200);
    }

    /// <summary>Response WAQI thật của Bangkok trong smoke 3a (rút gọn): aqi 59, trạm báo t = 0 °C.</summary>
    private const string BangkokWaqiBody =
        """{ "status": "ok", "data": { "aqi": 59, "idx": 5773, "city": { "name": "Bangkok", "geo": [13.7563, 100.5018] }, "iaqi": { "t": { "v": 0 }, "h": { "v": 83 }, "w": { "v": 3.3 } } } }""";

    private static Adapters.WaqiAdapter BangkokWaqi() =>
        new(new StubHttpClientFactory(new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(BangkokWaqiBody))),
            new WaqiOptions { Token = "fake-test-token" });

    /// <summary>Ca Bangkok khi Open-Meteo SỐNG: nhiệt độ từ Open-Meteo; WAQI chỉ góp aqi.</summary>
    [Fact]
    public async Task Bangkok_waqi_zero_celsius_is_not_published_while_open_meteo_is_up()
    {
        var poller = new RegionPoller(
        [
            new FixedAdapter(Sources.OpenMeteo, ("aqi", 70), ("temperature", 27.7), ("humidity", 81)),
            BangkokWaqi(),
        ], fallbackEnabled: true, scenario: null);

        var result = await poller.PollAsync(Bangkok, Now, CancellationToken.None);
        var by = result.Selected.ToDictionary(m => m.Metric);

        Assert.Equal((27.7, Sources.OpenMeteo), (by["temperature"].Value, by["temperature"].Source));
        Assert.Equal((59.0, Sources.Waqi), (by["aqi"].Value, by["aqi"].Source));
        Assert.DoesNotContain(result.Selected, m => m.Value == 0 && m.Metric == EnviroMetrics.Temperature);
    }

    /// <summary>
    /// Quyết định P1 (WAQI chỉ cung cấp aqi): khi Open-Meteo LỖI, 0 °C của trạm WAQI Bangkok KHÔNG được
    /// publish — nhiệt độ (và độ ẩm, gió) lấy từ nguồn dự phòng với nhãn simulated-fallback; aqi vẫn từ WAQI.
    /// </summary>
    [Fact]
    public async Task Bangkok_waqi_zero_celsius_is_never_published_temperature_comes_from_fallback_when_open_meteo_is_down()
    {
        var poller = new RegionPoller([new BrokenAdapter(Sources.OpenMeteo), BangkokWaqi()],
            fallbackEnabled: true, scenario: null);

        var result = await poller.PollAsync(Bangkok, Now, CancellationToken.None);
        var by = result.Selected.ToDictionary(m => m.Metric);

        Assert.Equal(Sources.SimulatedFallback, by["temperature"].Source);
        Assert.NotEqual(0, by["temperature"].Value);
        Assert.Equal(Sources.SimulatedFallback, by["humidity"].Source);
        Assert.Equal(Sources.SimulatedFallback, by["wind"].Source);
        Assert.Equal((59.0, Sources.Waqi), (by["aqi"].Value, by["aqi"].Source));
        Assert.DoesNotContain(result.Selected, m => m.Source == Sources.Waqi && m.Metric != EnviroMetrics.Aqi);
    }

    [Fact]
    public void Scenario_value_outside_range_is_rejected_at_startup()
    {
        var o = new IngestionOptions
        {
            Scenario = new ScenarioOptions { Region = "hanoi", Values = new Dictionary<string, double> { ["humidity"] = 150 } },
        };

        Assert.Contains(IngestionOptionsValidator.Check(o), e => e.Contains("'humidity'=150"));
    }

    [Fact]
    public void Max_station_distance_must_be_positive()
    {
        var o = new IngestionOptions { Waqi = new WaqiOptions { MaxStationDistanceKm = 0 } };

        Assert.Contains(IngestionOptionsValidator.Check(o), e => e.Contains("MaxStationDistanceKm"));
        Assert.Equal(50, new IngestionOptions().Waqi.MaxStationDistanceKm);
    }
}
