using EnviroWatch.Contracts.Events;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

public class AlertNoticeFactoryTests
{
    [Fact]
    public void Single_alert_takes_name_comparator_and_advice_from_the_rule_table()
    {
        var notice = TestData.Notice(TestData.AqiEvent());

        Assert.Equal(AlertKind.Single, notice.Kind);
        Assert.Equal("Unhealthy air quality", notice.RuleName);
        Assert.Equal("Hanoi", notice.Region.Name);
        Assert.Equal(new NoticeCondition("aqi", 162, 151, ">="), Assert.Single(notice.Conditions));
        Assert.StartsWith("Limit prolonged outdoor activity", notice.Advice);
        Assert.Equal("aqi-unhealthy; region=hanoi", notice.Tag);
    }

    [Fact]
    public void Composite_alert_keeps_all_conditions_and_the_event_advice()
    {
        var notice = TestData.Notice(TestData.RespiratoryEvent());

        Assert.Equal(AlertKind.Composite, notice.Kind);
        Assert.Equal(2, notice.Conditions.Count);
        Assert.Equal(TestData.RespiratoryAdvice, notice.Advice);
    }

    [Fact]
    public void Composite_with_empty_advice_falls_back_to_the_rule_table()
    {
        var notice = TestData.Notice(TestData.RespiratoryEvent(advice: " \r\n "));

        Assert.Equal(TestData.RespiratoryAdvice, notice.Advice);
    }

    [Fact]
    public void Unknown_rule_is_still_notified_with_a_generic_name()
    {
        var evt = TestData.AqiEvent() with { RuleId = Guid.NewGuid() };

        var result = AlertNoticeFactory.From(evt, TestData.Now);

        Assert.True(result.IsValid);
        Assert.Equal(AlertRuleDisplay.UnknownRuleName, result.Notice!.RuleName);
        Assert.Equal(">=", result.Notice.Conditions[0].Comparator);
        Assert.Equal(string.Empty, result.Notice.Advice);
    }

    public static TheoryData<AlertTriggered, string> InvalidSingles() => new()
    {
        { TestData.AqiEvent() with { RegionId = Guid.NewGuid() }, "unknown region" },
        { TestData.AqiEvent() with { Severity = "WARNING" }, "unknown severity" },
        { TestData.AqiEvent() with { Severity = "warning\r\nBcc: evil@attacker.test" }, "unknown severity" },
        { TestData.AqiEvent() with { Metric = "aqi\r\nX-Injected: 1" }, "unknown metric" },
        { TestData.AqiEvent() with { Metric = "<b>aqi</b>" }, "unknown metric" },
        { TestData.AqiEvent() with { Value = double.NaN }, "non-finite" },
        { TestData.AqiEvent() with { Threshold = double.PositiveInfinity }, "non-finite" },
        { TestData.AqiEvent() with { Timestamp = default }, "missing timestamp" },
        { TestData.AqiEvent(TestData.Now.AddHours(1)), "in the future" },
    };

    [Theory]
    [MemberData(nameof(InvalidSingles))]
    public void Invalid_single_alerts_are_rejected(AlertTriggered evt, string reason)
    {
        var result = AlertNoticeFactory.From(evt, TestData.Now);

        Assert.False(result.IsValid);
        Assert.Contains(reason, result.RejectReason);
        Assert.DoesNotContain('\r', result.RejectReason!);
        Assert.DoesNotContain('\n', result.RejectReason!);
    }

    [Fact]
    public void Invalid_composite_conditions_are_rejected()
    {
        var baseline = TestData.RespiratoryEvent();

        Assert.Contains("comparator", Reject(baseline with { Conditions = new[] { new CompositeAlertCondition("aqi", 162, 101, ">=\r\nBcc: x") } }));
        Assert.Contains("metric", Reject(baseline with { Conditions = new[] { new CompositeAlertCondition("<script>", 1, 1, ">=") } }));
        Assert.Contains("no conditions", Reject(baseline with { Conditions = Array.Empty<CompositeAlertCondition>() }));
        Assert.Contains("max", Reject(baseline with { Conditions = Enumerable.Repeat(new CompositeAlertCondition("aqi", 1, 1, ">="), 9).ToList() }));

        static string Reject(CompositeAlertTriggered e) => AlertNoticeFactory.From(e, TestData.Now).RejectReason!;
    }

    [Fact]
    public void Composite_advice_is_sanitized_and_truncated()
    {
        var notice = TestData.Notice(TestData.RespiratoryEvent(advice: "Stay\r\nBcc: evil@attacker.test\u202Eindoors " + new string('x', 1000)));

        Assert.DoesNotContain('\r', notice.Advice);
        Assert.DoesNotContain('\n', notice.Advice);
        Assert.DoesNotContain('\u202E', notice.Advice);
        Assert.StartsWith("Stay Bcc: evil@attacker.test", notice.Advice);
        Assert.True(notice.Advice.Length <= AlertNoticeFactory.MaxAdviceLength + 1);
    }
}
