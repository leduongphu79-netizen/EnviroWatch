using System.Globalization;
using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Adapters;
using EnviroWatch.Ingestion.Worker.Domain;
using EnviroWatch.Ingestion.Worker.Domain.Simulation;

namespace EnviroWatch.Ingestion.Worker.Tests;

/// <summary>Simulator, pm25ToAqi, làm tròn kiểu JS — port từ prototype.test.js + parity với prototype.</summary>
public class SimulatorTests
{
    private static readonly Region Hanoi = RegionCatalog.FindBySlug("hanoi")!;
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-01T05:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public void Pm25ToAqi_follows_EPA_breakpoints()
    {
        Assert.Equal(0, AqiCalculator.Pm25ToAqi(0));
        Assert.Equal(50, AqiCalculator.Pm25ToAqi(9.0));
        Assert.Equal(100, AqiCalculator.Pm25ToAqi(35.4));
        Assert.Equal(151, AqiCalculator.Pm25ToAqi(55.5));
        Assert.Equal(181, AqiCalculator.Pm25ToAqi(98));
        Assert.Equal(500, AqiCalculator.Pm25ToAqi(999));
        Assert.Equal(0, AqiCalculator.Pm25ToAqi(-5));
    }

    [Theory]
    [InlineData(2.5, 3)]
    [InlineData(-2.5, -2)]
    [InlineData(0.5, 1)]
    [InlineData(1.4999, 1)]
    [InlineData(-0.6, -1)]
    public void JsMath_round_matches_javascript_half_up(double x, double expected)
    {
        Assert.Equal(expected, JsMath.Round(x));
    }

    [Fact]
    public void Simulator_is_deterministic_covers_every_metric_and_keeps_aqi_consistent_with_pm25()
    {
        var a = EnvironmentSimulator.Generate(Hanoi, Now, Sources.Simulated);
        var b = EnvironmentSimulator.Generate(Hanoi, Now, Sources.Simulated);

        Assert.Equal(a, b);
        Assert.Equal(MetricUnits.Ordered, a.Select(m => m.Metric));
        Assert.Equal(13, a.Count);
        var by = a.ToDictionary(m => m.Metric, m => m.Value);
        Assert.True(Math.Abs(by["aqi"] - AqiCalculator.Pm25ToAqi(by["pm25"])) <= 1);
    }

    [Fact]
    public void Simulator_changes_with_minute_and_region_but_not_within_the_same_minute()
    {
        var at = EnvironmentSimulator.Generate(Hanoi, Now, Sources.Simulated);
        var sameMinute = EnvironmentSimulator.Generate(Hanoi, Now.AddSeconds(59), Sources.Simulated);
        var nextMinute = EnvironmentSimulator.Generate(Hanoi, Now.AddMinutes(1), Sources.Simulated);
        var otherRegion = EnvironmentSimulator.Generate(RegionCatalog.FindBySlug("delhi")!, Now, Sources.Simulated);

        Assert.Equal(at, sameMinute);
        Assert.NotEqual(at, nextMinute);
        Assert.NotEqual(at, otherRegion);
    }

    [Fact]
    public async Task Noise_only_adapter_returns_just_noise()
    {
        var adapter = new SimulatedAdapter(Sources.SimulatedNoise, new HashSet<string> { EnviroMetrics.Noise });

        var outList = await adapter.FetchAsync(Hanoi, Now, CancellationToken.None);

        var m = Assert.Single(outList);
        Assert.Equal(EnviroMetrics.Noise, m.Metric);
        Assert.Equal(Sources.SimulatedNoise, m.Source);
    }

    /// <summary>
    /// Giá trị vàng sinh bằng chính prototype JS (<c>SimulatedAdapter.fetch</c>, Node 24) — script tạm ở .tmp/,
    /// đã xóa. Thứ tự: aqi, pm25, pm10, co, no2, so2, o3, temperature, humidity, uv, rainfall, wind, noise.
    /// Bao gồm cả giờ đêm (UV = 0, nhánh không gọi rnd()).
    /// </summary>
    public static TheoryData<string, string, double[]> PrototypeGolden => new()
    {
        { "hanoi", "2026-11-01T05:00:00Z", [89, 29.6, 43.66, 526, 24.09, 5.47, 72.47, 31.45, 55.1, 10.9, 0, 10.09, 63.3] },
        { "hanoi", "2026-11-01T01:00:00Z", [141, 51.9, 74.22, 688.3, 35.61, 7.9, 44.41, 27.28, 66.6, 5.1, 0, 14.39, 60.8] },
        { "hanoi", "2026-11-01T13:37:00Z", [94, 32.3, 46.37, 566.5, 25.1, 6.01, 13.97, 28.05, 64.3, 0, 0, 6.8, 52.4] },
        { "hanoi", "2026-06-15T23:59:30Z", [130, 47.4, 70.62, 647.1, 33.79, 7.85, 29.11, 25.63, 72.5, 2.69, 0, 12.82, 56.8] },
        { "hanoi", "2027-02-28T10:15:45Z", [132, 47.9, 72.23, 696.2, 32.75, 7.96, 24.36, 32.1, 53, 2.07, 0, 6.01, 66.3] },
        { "delhi", "2026-11-01T05:00:00Z", [169, 80.5, 122.79, 985.6, 52.99, 12.21, 74.28, 30.99, 56, 10.72, 0, 9.62, 61.8] },
        { "delhi", "2026-11-01T01:00:00Z", [200, 124.9, 191.94, 1425.7, 77.78, 17.83, 45.7, 26.45, 70.3, 5.28, 0, 13.58, 59.7] },
        { "delhi", "2026-11-01T13:37:00Z", [172, 85, 121.36, 1064.3, 56.23, 12.29, 13.52, 28.03, 65.2, 0, 0, 7.13, 52.7] },
        { "delhi", "2026-06-15T23:59:30Z", [192, 113.3, 172.25, 1218.9, 68.05, 15.32, 27.49, 26.03, 70.6, 2.68, 0, 14.06, 56.5] },
        { "delhi", "2027-02-28T10:15:45Z", [194, 116.3, 174.36, 1317.4, 68.7, 15.61, 24.63, 31.37, 54.2, 1.96, 0, 5.42, 64.6] },
        { "tokyo", "2026-11-01T05:00:00Z", [44, 8, 12.47, 328, 11.94, 2.86, 75.02, 30.92, 57.3, 10.95, 0, 9.55, 61.7] },
        { "tokyo", "2026-11-01T01:00:00Z", [59, 13.6, 20.97, 367.8, 14.86, 3.6, 45, 26.41, 70.9, 5.11, 0, 11.64, 62.8] },
        { "tokyo", "2026-11-01T13:37:00Z", [51, 9.3, 13.31, 328.8, 12.85, 2.99, 13.83, 28.56, 63, 0, 0, 6.48, 53.5] },
        { "tokyo", "2026-06-15T23:59:30Z", [57, 12.5, 18.4, 361.7, 14.76, 3.49, 29.63, 26.16, 69.6, 2.54, 0, 14.21, 56.8] },
        { "tokyo", "2027-02-28T10:15:45Z", [56, 11.6, 16.87, 341.7, 14.6, 3.37, 26.45, 32.01, 51.6, 2.14, 0, 6.86, 65.6] },
        { "jakarta", "2026-11-01T05:00:00Z", [85, 27.2, 40.45, 517.5, 22.17, 5.18, 75.75, 31.09, 54.6, 10.9, 0, 10.64, 64.4] },
        { "jakarta", "2026-11-01T01:00:00Z", [112, 40, 62.37, 619.1, 29.26, 7.01, 42.99, 26.99, 69.7, 5.44, 0, 14.18, 62] },
        { "jakarta", "2026-11-01T13:37:00Z", [89, 29.4, 44.28, 520.3, 23.93, 5.28, 12.29, 28.5, 64, 0, 0, 6.68, 51.5] },
        { "jakarta", "2026-06-15T23:59:30Z", [109, 38.7, 56.51, 597.1, 28.11, 6.33, 30.72, 26.22, 69.7, 2.56, 0, 13.88, 58.6] },
        { "jakarta", "2027-02-28T10:15:45Z", [112, 40, 60.98, 630.1, 28.81, 7.05, 24.62, 31.55, 55.2, 1.93, 0, 4.35, 63.2] },
        { "dalat", "2026-11-01T05:00:00Z", [32, 5.7, 8.6, 308.7, 11.69, 2.68, 72.68, 31.41, 54.9, 10.53, 0, 10.11, 64.8] },
        { "dalat", "2026-11-01T01:00:00Z", [52, 9.6, 14.46, 350.8, 13.5, 3.26, 44.68, 26.34, 71.8, 5.15, 0, 12.79, 62.6] },
        { "dalat", "2026-11-01T13:37:00Z", [35, 6.3, 9.56, 298, 11.71, 2.69, 13.21, 28.61, 63, 0, 0, 5.33, 51.7] },
        { "dalat", "2026-06-15T23:59:30Z", [48, 8.6, 13.25, 314.8, 12.84, 2.9, 27.62, 25.95, 72.9, 2.77, 0, 12.32, 57.6] },
        { "dalat", "2027-02-28T10:15:45Z", [46, 8.3, 13.02, 332.9, 12.23, 3.11, 24.91, 31.35, 53.9, 1.97, 0, 5.49, 63.9] },
    };

    [Theory]
    [MemberData(nameof(PrototypeGolden))]
    public void Simulator_matches_prototype_javascript_output(string slug, string iso, double[] expected)
    {
        var now = DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture);

        var actual = EnvironmentSimulator.Generate(RegionCatalog.FindBySlug(slug)!, now, Sources.Simulated)
            .Select(m => m.Value).ToArray();

        Assert.Equal(expected, actual);
    }
}
