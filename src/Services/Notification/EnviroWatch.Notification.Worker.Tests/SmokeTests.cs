using EnviroWatch.Contracts.Events;

namespace EnviroWatch.Notification.Worker.Tests;

public class SmokeTests
{
    [Fact]
    public void CompositeAlertTriggered_contract_is_shaped_correctly()
    {
        var evt = new CompositeAlertTriggered(
            RegionId: Guid.NewGuid(),
            RuleId: Guid.NewGuid(),
            Severity: "critical",
            Conditions: new List<CompositeAlertCondition>
            {
                new("pm25", 180, 150, ">"),
                new("aqi", 220, 200, ">")
            },
            Advice: "Avoid outdoor activity.",
            Timestamp: DateTimeOffset.UtcNow);

        Assert.Equal(2, evt.Conditions.Count);
    }
}
