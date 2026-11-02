using EnviroWatch.Contracts.Events;

namespace EnviroWatch.Alert.Worker.Tests;

public class SmokeTests
{
    [Fact]
    public void AlertTriggered_contract_is_shaped_correctly()
    {
        var evt = new AlertTriggered(
            RegionId: Guid.NewGuid(),
            RuleId: Guid.NewGuid(),
            Severity: "high",
            Metric: "pm25",
            Value: 180,
            Threshold: 150,
            Timestamp: DateTimeOffset.UtcNow);

        Assert.Equal("high", evt.Severity);
    }
}
