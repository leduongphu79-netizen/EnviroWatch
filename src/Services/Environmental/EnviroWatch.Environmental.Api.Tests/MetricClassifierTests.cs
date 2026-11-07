using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Environmental.Api.Domain;

namespace EnviroWatch.Environmental.Api.Tests;

/// <summary>
/// Biên của TỪNG dải của cả 13 metric. Bảng kỳ vọng dưới đây được chép tay, độc lập, từ
/// <c>prototype/src/metrics.js</c> — KHÔNG sinh từ <see cref="MetricDefinitions"/>, để một lỗi gõ ở bảng C# không thể tự
/// làm test khớp theo.
/// </summary>
public class MetricClassifierTests
{
    private const double Inf = double.PositiveInfinity;

    /// <summary>(cận trên bao gồm, nhãn, level) — y nguyên metrics.js.</summary>
    public static readonly Dictionary<string, (double UpTo, string Label, int Level)[]> Expected = new()
    {
        ["aqi"] = [(50, "Good", 0), (100, "Moderate", 1), (150, "Unhealthy for sensitive groups", 2), (200, "Unhealthy", 3), (300, "Very unhealthy", 4), (Inf, "Hazardous", 5)],
        ["pm25"] = [(9.0, "Good", 0), (35.4, "Moderate", 1), (55.4, "Unhealthy for sensitive groups", 2), (125.4, "Unhealthy", 3), (225.4, "Very unhealthy", 4), (Inf, "Hazardous", 5)],
        ["pm10"] = [(54, "Good", 0), (154, "Moderate", 1), (254, "Unhealthy for sensitive groups", 2), (354, "Unhealthy", 3), (424, "Very unhealthy", 4), (Inf, "Hazardous", 5)],
        ["co"] = [(4000, "Good", 0), (10000, "Moderate", 1), (15000, "Poor", 2), (30000, "Very poor", 3), (Inf, "Extremely poor", 4)],
        ["no2"] = [(40, "Good", 0), (90, "Fair", 1), (120, "Moderate", 2), (230, "Poor", 3), (340, "Very poor", 4), (Inf, "Extremely poor", 5)],
        ["so2"] = [(100, "Good", 0), (200, "Fair", 1), (350, "Moderate", 2), (500, "Poor", 3), (750, "Very poor", 4), (Inf, "Extremely poor", 5)],
        ["o3"] = [(50, "Good", 0), (100, "Fair", 1), (130, "Moderate", 2), (240, "Poor", 3), (380, "Very poor", 4), (Inf, "Extremely poor", 5)],
        ["temperature"] = [(15, "Cool", 0), (28, "Comfortable", 0), (33, "Warm", 1), (38, "Hot", 3), (Inf, "Extreme heat", 5)],
        ["humidity"] = [(30, "Dry", 1), (60, "Comfortable", 0), (80, "Humid", 1), (Inf, "Very humid", 2)],
        ["uv"] = [(2.9, "Low", 0), (5.9, "Moderate", 1), (7.9, "High", 2), (10.9, "Very high", 3), (Inf, "Extreme", 5)],
        ["rainfall"] = [(0, "No rain", 0), (2.5, "Light", 1), (7.6, "Moderate", 2), (50, "Heavy", 3), (Inf, "Violent", 5)],
        ["wind"] = [(19.9, "Light", 0), (38.9, "Moderate", 1), (61.9, "Strong", 2), (88.9, "Gale", 4), (Inf, "Storm", 5)],
        ["noise"] = [(55, "Quiet", 0), (70, "Moderate", 1), (85, "Loud", 2), (100, "Very loud (harmful)", 4), (Inf, "Dangerous", 5)],
    };

    public static TheoryData<string> AllMetrics() => new(Expected.Keys);

    [Fact]
    public void Expected_table_covers_exactly_the_13_contract_metrics()
    {
        Assert.Equal(EnviroMetrics.All.OrderBy(x => x), Expected.Keys.OrderBy(x => x));
    }

    [Theory]
    [MemberData(nameof(AllMetrics))]
    public void Bands_in_the_service_match_the_prototype_table(string metric)
    {
        var actual = MetricDefinitions.Find(metric)!.Bands
            .Select(b => (b.UpTo ?? Inf, b.Label, b.Level))
            .ToArray();

        Assert.Equal(Expected[metric], actual);
    }

    [Theory]
    [MemberData(nameof(AllMetrics))]
    public void Upper_bound_is_inclusive_and_the_next_representable_value_falls_in_the_next_band(string metric)
    {
        var bands = Expected[metric];

        for (var i = 0; i < bands.Length - 1; i++)
        {
            var (upTo, label, level) = bands[i];
            var next = bands[i + 1];

            // Đúng tại cận trên → vẫn là dải này (cận trên BAO GỒM).
            AssertCategory(metric, upTo, label, level);

            // Số double ngay trên cận → dải kế tiếp, tức cận dưới (loại trừ) của dải kế là cận trên của dải này.
            AssertCategory(metric, Math.BitIncrement(upTo), next.Label, next.Level);

            // Một bước thực tế trên cận (0,001) cũng phải sang dải kế.
            AssertCategory(metric, upTo + 0.001, next.Label, next.Level);
        }
    }

    [Theory]
    [MemberData(nameof(AllMetrics))]
    public void Values_below_every_bound_fall_in_the_first_band_and_huge_values_in_the_last(string metric)
    {
        var first = Expected[metric][0];
        var last = Expected[metric][^1];

        AssertCategory(metric, first.UpTo - 1000, first.Label, first.Level);
        AssertCategory(metric, Math.BitDecrement(first.UpTo), first.Label, first.Level);
        AssertCategory(metric, 1e12, last.Label, last.Level);
        AssertCategory(metric, double.MaxValue, last.Label, last.Level);
    }

    [Theory]
    [InlineData("pm25", 9.05, "Moderate")] // prototype KHÔNG cắt về 0,1 như EPA (design §5.1)
    [InlineData("aqi", 162, "Unhealthy")]
    [InlineData("temperature", -10, "Cool")]
    [InlineData("rainfall", 0, "No rain")]
    [InlineData("rainfall", 0.1, "Light")]
    [InlineData("uv", 2.95, "Moderate")]
    public void Known_points(string metric, double value, string label)
    {
        Assert.Equal(label, MetricClassifier.Classify(metric, value)!.Label);
    }

    [Theory]
    [InlineData("pm2.5", 10)]
    [InlineData("AQI", 10)]
    [InlineData("aqi", double.NaN)]
    [InlineData("aqi", double.PositiveInfinity)]
    public void Unknown_metric_or_non_finite_value_has_no_category(string metric, double value)
    {
        Assert.Null(MetricClassifier.Classify(metric, value));
    }

    [Fact]
    public void Colour_follows_the_level_using_the_prototype_palette()
    {
        Assert.Equal("#2e7d32", MetricClassifier.Classify("aqi", 10)!.Color);
        Assert.Equal("#c62828", MetricClassifier.Classify("aqi", 162)!.Color);
        Assert.Equal("#4e342e", MetricClassifier.Classify("aqi", 400)!.Color);
        Assert.Equal(["#2e7d32", "#b78900", "#e65100", "#c62828", "#6a1b9a", "#4e342e"], CategoryPalette.Levels);
    }

    private static void AssertCategory(string metric, double value, string label, int level)
    {
        var c = MetricClassifier.Classify(metric, value);
        Assert.True(c is not null, $"{metric}={value:R}: không có category");
        Assert.True(c.Label == label && c.Level == level,
            $"{metric}={value:R}: mong đợi '{label}'/{level}, thực tế '{c.Label}'/{c.Level}");
        Assert.Equal(CategoryPalette.ForLevel(level), c.Color);
    }
}
