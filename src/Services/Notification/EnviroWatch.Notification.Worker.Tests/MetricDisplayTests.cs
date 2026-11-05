using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Notification.Worker.Domain;

namespace EnviroWatch.Notification.Worker.Tests;

public class MetricDisplayTests
{
    [Fact]
    public void Covers_exactly_the_13_metrics_of_contracts()
    {
        Assert.Equal(EnviroMetrics.All.OrderBy(m => m), MetricDisplay.Metrics.OrderBy(m => m));
    }

    [Theory]
    [InlineData("aqi", 162.0, "162")]
    [InlineData("aqi", 161.6, "162")]
    [InlineData("humidity", 92.0, "92 %")]
    [InlineData("temperature", 35.0, "35 °C")]
    [InlineData("temperature", 35.25, "35.3 °C")]
    [InlineData("rainfall", 7.6, "7.6 mm")]
    [InlineData("pm25", 55.55, "55.6 µg/m³")]
    [InlineData("uv", 8.0, "8")]
    public void Formats_values_with_invariant_culture_and_unit(string metric, double value, string expected)
    {
        Assert.Equal(expected, MetricDisplay.FormatValue(metric, value));
    }

    [Fact]
    public void Formats_condition_line()
    {
        Assert.Equal("Humidity 92 % (threshold >= 85 %)", MetricDisplay.FormatCondition("humidity", 92, ">=", 85));
    }
}
