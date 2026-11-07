using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Environmental.Api.Domain;

namespace EnviroWatch.Environmental.Api.Tests;

public class MetricDefinitionsTests
{
    [Fact]
    public void Covers_exactly_EnviroMetrics_All_in_prototype_display_order()
    {
        Assert.Equal(EnviroMetrics.All.OrderBy(x => x), MetricDefinitions.OrderedNames.OrderBy(x => x));
        Assert.Equal(
            ["aqi", "pm25", "pm10", "co", "no2", "so2", "o3", "temperature", "humidity", "uv", "rainfall", "wind", "noise"],
            MetricDefinitions.OrderedNames);
    }

    [Fact]
    public void Every_band_list_ends_at_infinity_and_bounds_increase()
    {
        foreach (var d in MetricDefinitions.Ordered)
        {
            Assert.Null(d.Bands[^1].UpTo);
            var bounds = d.Bands.Take(d.Bands.Count - 1).Select(b => b.UpTo!.Value).ToArray();
            Assert.Equal(bounds.OrderBy(x => x), bounds);
            Assert.Equal(bounds.Length, bounds.Distinct().Count());
        }
    }

    [Theory]
    [InlineData("aqi", MetricStandards.UsEpa)]
    [InlineData("pm25", MetricStandards.UsEpa2024)]
    [InlineData("pm10", MetricStandards.UsEpa)]
    [InlineData("no2", MetricStandards.EeaHourly)]
    [InlineData("so2", MetricStandards.EeaHourly)]
    [InlineData("o3", MetricStandards.EeaHourly)]
    [InlineData("uv", MetricStandards.WhoUv)]
    [InlineData("co", MetricStandards.Illustrative)]
    [InlineData("temperature", MetricStandards.Illustrative)]
    [InlineData("humidity", MetricStandards.Illustrative)]
    [InlineData("rainfall", MetricStandards.Illustrative)]
    [InlineData("wind", MetricStandards.Illustrative)]
    [InlineData("noise", MetricStandards.Illustrative)]
    public void Standard_label_matches_design_table(string metric, string standard)
    {
        var d = MetricDefinitions.Find(metric)!;
        Assert.Equal(standard, d.Standard);
        Assert.Equal(standard == MetricStandards.Illustrative, d.Illustrative);
    }

    [Fact]
    public void Rainfall_carries_the_average_not_total_note_and_others_have_none()
    {
        Assert.Equal("Approximately the average mm per hour; not total rainfall.", MetricDefinitions.Find("rainfall")!.Note);
        Assert.All(MetricDefinitions.Ordered.Where(d => d.Metric != "rainfall"), d => Assert.Null(d.Note));
    }

    [Fact]
    public void Lookup_is_case_sensitive_whitelist()
    {
        Assert.NotNull(MetricDefinitions.Find("pm25"));
        Assert.Null(MetricDefinitions.Find("PM25"));
        Assert.Null(MetricDefinitions.Find(" pm25"));
        Assert.Null(MetricDefinitions.Find(null));
    }
}
