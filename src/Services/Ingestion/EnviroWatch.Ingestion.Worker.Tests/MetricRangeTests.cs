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
        // WAQI báo nhiệt độ 85 °C (phi lý) và độ ẩm 140 %: bị bỏ → aqi vẫn từ WAQI, temp/humidity lấy Open-Meteo.
        var poller = new RegionPoller(
        [
            new FixedAdapter(Sources.Waqi, ("aqi", 59), ("temperature", 85), ("humidity", 140)),
            new FixedAdapter(Sources.OpenMeteo, ("aqi", 70), ("temperature", 27.7), ("humidity", 81)),
        ], fallbackEnabled: false, scenario: null);

        var result = await poller.PollAsync(Bangkok, Now, CancellationToken.None);
        var by = result.Selected.ToDictionary(m => m.Metric);

        Assert.Equal((59.0, Sources.Waqi), (by["aqi"].Value, by["aqi"].Source));
        Assert.Equal((27.7, Sources.OpenMeteo), (by["temperature"].Value, by["temperature"].Source));
        Assert.Equal((81.0, Sources.OpenMeteo), (by["humidity"].Value, by["humidity"].Source));
        Assert.Equal(
            [("temperature", 85.0, Sources.Waqi), ("humidity", 140.0, Sources.Waqi)],
            result.Rejected.Select(r => (r.Metric, r.Value, r.Source)));
        Assert.Equal(1, result.Statuses[0].Count); // WAQI chỉ còn 1 metric hợp lệ
    }

    [Fact]
    public async Task When_open_meteo_fails_an_out_of_range_waqi_value_is_replaced_by_the_fallback_not_published()
    {
        var poller = new RegionPoller(
        [
            new BrokenAdapter(Sources.OpenMeteo),
            new FixedAdapter(Sources.Waqi, ("aqi", 59), ("temperature", 85)),
        ], fallbackEnabled: true, scenario: null);

        var result = await poller.PollAsync(Bangkok, Now, CancellationToken.None);
        var temp = result.Selected.Single(m => m.Metric == EnviroMetrics.Temperature);

        Assert.Equal(Sources.SimulatedFallback, temp.Source); // đúng nhãn fallback, không phải "waqi"
        Assert.NotEqual(85, temp.Value);
        Assert.Contains(result.Rejected, r => r.Metric == EnviroMetrics.Temperature && r.Value == 85);
        Assert.Equal((59.0, Sources.Waqi), (result.Selected.Single(m => m.Metric == "aqi").Value, result.Selected.Single(m => m.Metric == "aqi").Source));
    }

    /// <summary>Ca Bangkok khi Open-Meteo SỐNG: 0 °C của WAQI không được publish nhờ ưu tiên nguồn.</summary>
    [Fact]
    public async Task Bangkok_waqi_zero_celsius_is_not_published_while_open_meteo_is_up()
    {
        var poller = new RegionPoller(
        [
            new FixedAdapter(Sources.OpenMeteo, ("temperature", 27.7), ("humidity", 81)),
            new FixedAdapter(Sources.Waqi, ("aqi", 59), ("temperature", 0), ("humidity", 83)),
        ], fallbackEnabled: true, scenario: null);

        var result = await poller.PollAsync(Bangkok, Now, CancellationToken.None);
        var temp = result.Selected.Single(m => m.Metric == EnviroMetrics.Temperature);

        Assert.Equal((27.7, Sources.OpenMeteo), (temp.Value, temp.Source));
        Assert.Empty(result.Rejected); // 0 °C nằm TRONG khoảng hợp lệ — không phải range check chặn
    }

    /// <summary>
    /// GIỚI HẠN ĐÃ BIẾT (design doc §5.6): khi Open-Meteo LỖI, 0 °C của WAQI nằm trong khoảng hợp lệ và
    /// WAQI xếp trên simulated-fallback, nên NÓ ĐƯỢC PUBLISH. Test này ghi lại hành vi hiện tại; nếu chủ dự
    /// án duyệt cách chặn (đề xuất trong doc), đảo assert này.
    /// </summary>
    [Fact]
    public async Task Known_limitation_bangkok_waqi_zero_celsius_is_published_when_open_meteo_is_down()
    {
        var poller = new RegionPoller(
        [
            new BrokenAdapter(Sources.OpenMeteo),
            new FixedAdapter(Sources.Waqi, ("aqi", 59), ("temperature", 0), ("humidity", 83)),
        ], fallbackEnabled: true, scenario: null);

        var result = await poller.PollAsync(Bangkok, Now, CancellationToken.None);
        var temp = result.Selected.Single(m => m.Metric == EnviroMetrics.Temperature);

        Assert.Equal((0.0, Sources.Waqi), (temp.Value, temp.Source));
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
