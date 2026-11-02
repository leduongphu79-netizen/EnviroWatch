using EnviroWatch.Contracts.Events;

namespace EnviroWatch.Ingestion.Worker.Tests;

public class SmokeTests
{
    [Fact]
    public void MeasurementRecorded_contract_is_shaped_correctly()
    {
        var evt = new MeasurementRecorded(
            RegionId: Guid.NewGuid(),
            Metric: "aqi",
            Value: 42,
            Unit: "aqi",
            Source: "simulated",
            Timestamp: DateTimeOffset.UtcNow);

        Assert.Equal("aqi", evt.Metric);
        Assert.Equal(42, evt.Value);
    }
}
