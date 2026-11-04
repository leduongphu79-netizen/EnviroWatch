using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Adapters;
using EnviroWatch.Ingestion.Worker.Domain;

namespace EnviroWatch.Ingestion.Worker.Tests;

public class ScenarioAndOptionsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 5, 0, 0, TimeSpan.Zero);

    private static ScenarioOverride HanoiAqi162Humidity92() =>
        new("hanoi", new Dictionary<string, double> { ["aqi"] = 162, ["humidity"] = 92 });

    [Fact]
    public async Task Scenario_overrides_values_for_its_region_only_and_keeps_one_value_per_metric()
    {
        var poller = new RegionPoller([new SimulatedAdapter()], fallbackEnabled: false, HanoiAqi162Humidity92());

        var hanoi = await poller.PollAsync(RegionCatalog.FindBySlug("hanoi")!, Now, CancellationToken.None);
        var hcmc = await poller.PollAsync(RegionCatalog.FindBySlug("hcmc")!, Now, CancellationToken.None);

        var by = hanoi.Selected.ToDictionary(m => m.Metric);
        Assert.Equal(13, hanoi.Selected.Count);
        Assert.Equal(MetricUnits.Ordered, hanoi.Selected.Select(m => m.Metric));
        Assert.Equal((162.0, Sources.Scenario), (by["aqi"].Value, by["aqi"].Source));
        Assert.Equal((92.0, Sources.Scenario), (by["humidity"].Value, by["humidity"].Source));
        Assert.Equal(Sources.Simulated, by["pm25"].Source);
        Assert.Contains(hanoi.Statuses, s => s.Adapter == RegionPoller.ScenarioStatusName);

        Assert.All(hcmc.Selected, m => Assert.Equal(Sources.Simulated, m.Source));
    }

    [Fact]
    public void Defaults_are_valid_and_match_the_design()
    {
        var o = new IngestionOptions();

        Assert.Empty(IngestionOptionsValidator.Check(o));
        Assert.Equal(IngestionMode.Simulated, o.Mode);
        Assert.Equal(TimeSpan.FromMinutes(15), o.PollInterval);
        Assert.Equal(TimeSpan.FromHours(3), o.Waqi.MaxStationAge);
        Assert.Null(o.BuildScenario());
    }

    [Fact]
    public void Validator_rejects_bad_scenario_and_bad_numbers()
    {
        var o = new IngestionOptions
        {
            PollInterval = TimeSpan.FromSeconds(10),
            MaxConcurrency = 0,
            Scenario = new ScenarioOptions
            {
                Region = "atlantis",
                Values = new Dictionary<string, double> { ["radiation"] = 5, ["aqi"] = double.NaN },
            },
        };

        var errors = IngestionOptionsValidator.Check(o);

        Assert.Contains(errors, e => e.Contains("PollInterval"));
        Assert.Contains(errors, e => e.Contains("MaxConcurrency"));
        Assert.Contains(errors, e => e.Contains("atlantis"));
        Assert.Contains(errors, e => e.Contains("radiation"));
        Assert.Contains(errors, e => e.Contains("'aqi'"));
    }

    [Fact]
    public void Validator_accepts_the_step_3c_scenario()
    {
        var o = new IngestionOptions
        {
            Scenario = new ScenarioOptions
            {
                Region = "hanoi",
                Values = new Dictionary<string, double> { ["aqi"] = 162, ["humidity"] = 92 },
            },
        };

        Assert.Empty(IngestionOptionsValidator.Check(o));
        Assert.Equal("hanoi", o.BuildScenario()!.RegionSlug);
    }

    [Fact]
    public void MetricUnits_cover_every_metric_with_aqi_and_uv_as_empty_string()
    {
        Assert.Equal(EnviroMetrics.All.OrderBy(x => x), MetricUnits.Ordered.OrderBy(x => x));
        Assert.All(MetricUnits.Ordered, m => Assert.NotNull(MetricUnits.Of(m)));
        Assert.Equal("", MetricUnits.Of(EnviroMetrics.Aqi));
        Assert.Equal("", MetricUnits.Of(EnviroMetrics.Uv));
        Assert.Equal("km/h", MetricUnits.Of(EnviroMetrics.Wind));
        Assert.Equal("µg/m³", MetricUnits.Of(EnviroMetrics.Pm25));
        Assert.Equal(
            ["aqi", "pm25", "pm10", "co", "no2", "so2", "o3", "temperature", "humidity", "uv", "rainfall", "wind", "noise"],
            MetricUnits.Ordered);
    }
}
