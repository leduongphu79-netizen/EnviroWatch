using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Notification.Worker.Domain;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Bảo vệ bảng luật đông cứng (bản sao từ Alert). Đối chiếu chéo với Alert: tests/EnviroWatch.IntegrationTests.</summary>
public class AlertRuleDisplayTests
{
    [Fact]
    public void Rule_ids_match_the_frozen_table_copied_from_alert()
    {
        var expected = new Dictionary<string, string>
        {
            ["aqi-unhealthy"] = "a1000001-0000-4000-8000-000000000001",
            ["aqi-very-unhealthy"] = "a1000001-0000-4000-8000-000000000002",
            ["uv-very-high"] = "a1000001-0000-4000-8000-000000000003",
            ["extreme-heat"] = "a1000001-0000-4000-8000-000000000004",
            ["harmful-noise"] = "a1000001-0000-4000-8000-000000000005",
            ["strong-wind"] = "a1000001-0000-4000-8000-000000000006",
            ["heavy-rain"] = "a1000001-0000-4000-8000-000000000007",
            ["respiratory-risk"] = "a1000002-0000-4000-8000-000000000001",
            ["heat-stress"] = "a1000002-0000-4000-8000-000000000002",
            ["sun-and-heat"] = "a1000002-0000-4000-8000-000000000003",
            ["storm"] = "a1000002-0000-4000-8000-000000000004",
        };

        Assert.Equal(expected.Count, AlertRuleDisplay.All.Count);
        foreach (var (code, id) in expected)
        {
            Assert.Equal(Guid.Parse(id), AlertRuleDisplay.FindByCode(code)!.Id);
        }
    }

    [Fact]
    public void Ids_and_codes_are_unique_and_lookups_agree()
    {
        Assert.Equal(AlertRuleDisplay.All.Count, AlertRuleDisplay.All.Select(r => r.Id).Distinct().Count());
        Assert.Equal(AlertRuleDisplay.All.Count, AlertRuleDisplay.All.Select(r => r.Code).Distinct().Count());
        foreach (var rule in AlertRuleDisplay.All)
        {
            Assert.Same(rule, AlertRuleDisplay.Find(rule.Id));
        }

        Assert.Null(AlertRuleDisplay.Find(Guid.NewGuid()));
    }

    [Fact]
    public void Every_rule_has_name_advice_known_metrics_and_7_single_4_composite()
    {
        foreach (var rule in AlertRuleDisplay.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(rule.Name));
            Assert.False(string.IsNullOrWhiteSpace(rule.Advice));
            Assert.True(AlertSeverity.IsKnown(rule.Severity));
            Assert.All(rule.Conditions, c => Assert.Contains(c.Metric, EnviroMetrics.All));
        }

        Assert.Equal(7, AlertRuleDisplay.All.Count(r => !r.IsComposite));
        Assert.Equal(4, AlertRuleDisplay.All.Count(r => r.IsComposite));
    }
}
