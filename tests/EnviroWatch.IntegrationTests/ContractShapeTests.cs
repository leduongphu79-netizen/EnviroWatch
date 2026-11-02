using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.IntegrationTests;

public class ContractShapeTests
{
    [Fact]
    public void All_13_metrics_are_defined()
    {
        Assert.Equal(13, EnviroMetrics.All.Count);
        Assert.Contains("aqi", EnviroMetrics.All);
        Assert.Contains("noise", EnviroMetrics.All);
    }

    [Fact]
    public void MeasurementRecorded_round_trips_json()
    {
        var original = new MeasurementRecorded(
            Guid.NewGuid(), "pm25", 55.2, "ug/m3", "open-meteo", DateTimeOffset.UtcNow);
        var json = System.Text.Json.JsonSerializer.Serialize(original);
        var decoded = System.Text.Json.JsonSerializer.Deserialize<MeasurementRecorded>(json);
        Assert.NotNull(decoded);
        Assert.Equal(original.Metric, decoded!.Metric);
    }
}
