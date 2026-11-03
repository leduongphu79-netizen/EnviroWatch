using EnviroWatch.Alert.Worker.Domain;
using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.Alert.Worker.Tests;

/// <summary>
/// Bảo vệ bộ luật và bảng ánh xạ Guid. Test <c>Every_rule_references_a_known_metric</c> tương ứng
/// test cùng tên trong <c>prototype/tests/prototype.test.js</c>.
/// </summary>
public class AlertRuleCatalogTests
{
    [Fact]
    public void Catalog_has_7_single_and_4_composite_rules()
    {
        Assert.Equal(11, AlertRuleCatalog.Default.Count);
        Assert.Equal(7, AlertRuleCatalog.Default.Count(r => !r.IsComposite));
        Assert.Equal(4, AlertRuleCatalog.Default.Count(r => r.IsComposite));
    }

    [Fact]
    public void Rule_codes_match_the_prototype()
    {
        string[] expected =
        [
            "aqi-unhealthy",
            "aqi-very-unhealthy",
            "uv-very-high",
            "extreme-heat",
            "harmful-noise",
            "strong-wind",
            "heavy-rain",
            "respiratory-risk",
            "heat-stress",
            "sun-and-heat",
            "storm"
        ];

        Assert.Equal(expected, AlertRuleCatalog.Default.Select(r => r.Code));
    }

    /// <summary>Tương ứng <c>every rule references a known metric</c> của prototype.</summary>
    [Fact]
    public void Every_rule_references_a_known_metric()
    {
        foreach (var rule in AlertRuleCatalog.Default)
        {
            foreach (var condition in rule.Conditions)
            {
                Assert.True(
                    EnviroMetrics.All.Contains(condition.Metric),
                    $"{rule.Code}: metric '{condition.Metric}' không có trong EnviroMetrics.All");
            }
        }
    }

    [Fact]
    public void Every_rule_has_a_valid_severity_and_advice()
    {
        foreach (var rule in AlertRuleCatalog.Default)
        {
            Assert.Contains(rule.Severity, AlertSeverity.All);
            Assert.False(string.IsNullOrWhiteSpace(rule.Advice), $"{rule.Code}: thiếu advice");
            Assert.False(string.IsNullOrWhiteSpace(rule.Name), $"{rule.Code}: thiếu name");
            Assert.NotEmpty(rule.Conditions);
        }
    }

    [Fact]
    public void Thresholds_match_the_prototype()
    {
        AssertSingle("aqi-unhealthy", EnviroMetrics.Aqi, 151, AlertSeverity.Warning);
        AssertSingle("aqi-very-unhealthy", EnviroMetrics.Aqi, 201, AlertSeverity.Critical);
        AssertSingle("uv-very-high", EnviroMetrics.Uv, 8, AlertSeverity.Warning);
        AssertSingle("extreme-heat", EnviroMetrics.Temperature, 35, AlertSeverity.Warning);
        AssertSingle("harmful-noise", EnviroMetrics.Noise, 85, AlertSeverity.Warning);
        AssertSingle("strong-wind", EnviroMetrics.Wind, 62, AlertSeverity.Warning);
        AssertSingle("heavy-rain", EnviroMetrics.Rainfall, 7.6, AlertSeverity.Warning);

        AssertComposite("respiratory-risk", AlertSeverity.Warning,
            (EnviroMetrics.Aqi, 101), (EnviroMetrics.Humidity, 85));
        AssertComposite("heat-stress", AlertSeverity.Warning,
            (EnviroMetrics.Temperature, 33), (EnviroMetrics.Humidity, 70));
        AssertComposite("sun-and-heat", AlertSeverity.Warning,
            (EnviroMetrics.Uv, 8), (EnviroMetrics.Temperature, 33));
        AssertComposite("storm", AlertSeverity.Critical,
            (EnviroMetrics.Wind, 38), (EnviroMetrics.Rainfall, 2.5));
    }

    // ---- bảng ánh xạ Code -> Guid (quyết định §9.2 của design doc) ----

    [Fact]
    public void Rule_ids_are_unique()
    {
        var ids = AlertRuleCatalog.Default.Select(r => r.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.DoesNotContain(Guid.Empty, ids);
        Assert.Equal(AlertRuleIds.All.Count, AlertRuleIds.All.Values.Distinct().Count());
    }

    /// <summary>
    /// Bảng Guid là ĐÔNG CỨNG: các service khác lưu RuleId làm khóa. Ai đổi giá trị trong
    /// <see cref="AlertRuleIds"/> thì test này đỏ ngay.
    /// </summary>
    [Fact]
    public void Rule_ids_match_the_frozen_mapping_table()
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
            ["storm"] = "a1000002-0000-4000-8000-000000000004"
        };

        Assert.Equal(expected.Count, AlertRuleIds.All.Count);

        foreach (var (code, guid) in expected)
        {
            Assert.Equal(Guid.Parse(guid), AlertRuleIds.For(code));
            Assert.Equal(code, AlertRuleIds.CodeOf(Guid.Parse(guid)));
        }
    }

    [Fact]
    public void Every_catalog_rule_takes_its_id_from_the_mapping_table()
    {
        foreach (var rule in AlertRuleCatalog.Default)
        {
            Assert.Equal(AlertRuleIds.For(rule.Code), rule.Id);
        }
    }

    [Fact]
    public void Unknown_rule_code_throws()
    {
        Assert.Throws<KeyNotFoundException>(() => AlertRuleIds.For("khong-ton-tai"));
        Assert.Null(AlertRuleCatalog.ByCode("khong-ton-tai"));
        Assert.Null(AlertRuleIds.CodeOf(Guid.NewGuid()));
    }

    private static void AssertSingle(string code, string metric, double threshold, string severity)
    {
        var rule = AlertRuleCatalog.ByCode(code);

        Assert.NotNull(rule);
        Assert.False(rule!.IsComposite);
        Assert.Equal(severity, rule.Severity);

        var condition = Assert.Single(rule.Conditions);
        Assert.Equal(metric, condition.Metric);
        Assert.Equal(Comparator.Gte, condition.Op);
        Assert.Equal(threshold, condition.Threshold);
    }

    private static void AssertComposite(
        string code,
        string severity,
        params (string Metric, double Threshold)[] expected)
    {
        var rule = AlertRuleCatalog.ByCode(code);

        Assert.NotNull(rule);
        Assert.True(rule!.IsComposite);
        Assert.Equal(severity, rule.Severity);
        Assert.Equal(expected.Length, rule.Conditions.Count);

        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].Metric, rule.Conditions[i].Metric);
            Assert.Equal(expected[i].Threshold, rule.Conditions[i].Threshold);
            Assert.Equal(Comparator.Gte, rule.Conditions[i].Op);
        }
    }
}
