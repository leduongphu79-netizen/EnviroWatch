using EnviroWatch.Alert.Worker.Domain;
using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.Alert.Worker.Tests;

/// <summary>
/// Tương ứng hai test <c>single-metric and composite rules</c> và
/// <c>composite rule needs ALL conditions; missing metric never triggers</c>
/// trong <c>prototype/tests/prototype.test.js</c>.
/// </summary>
public class AlertEvaluatorTests
{
    private readonly AlertEvaluator _evaluator = new();

    /// <summary>prototype: <c>evaluate({ aqi: 162, humidity: 92 })</c>.</summary>
    [Fact]
    public void Single_and_composite_rules_trigger_together()
    {
        var triggered = _evaluator.Evaluate(MetricSnapshot.Of(
            (EnviroMetrics.Aqi, 162),
            (EnviroMetrics.Humidity, 92)));

        Assert.Equal(
            ["aqi-unhealthy", "respiratory-risk"],
            triggered.Select(t => t.RuleCode).Order());

        Assert.True(triggered.Single(t => t.RuleCode == "respiratory-risk").IsComposite);
        Assert.False(triggered.Single(t => t.RuleCode == "aqi-unhealthy").IsComposite);
    }

    /// <summary>prototype: <c>evaluate({ aqi: 162, humidity: 60 })</c> không có respiratory-risk.</summary>
    [Fact]
    public void Composite_needs_all_conditions()
    {
        var triggered = _evaluator.Evaluate(MetricSnapshot.Of(
            (EnviroMetrics.Aqi, 162),
            (EnviroMetrics.Humidity, 60)));

        Assert.DoesNotContain("respiratory-risk", triggered.Select(t => t.RuleCode));
        Assert.Contains("aqi-unhealthy", triggered.Select(t => t.RuleCode));
    }

    /// <summary>prototype: <c>evaluate({ aqi: 162 })</c> — thiếu humidity thì không kích hoạt.</summary>
    [Fact]
    public void Missing_metric_never_triggers()
    {
        var triggered = _evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 162)));

        Assert.DoesNotContain("respiratory-risk", triggered.Select(t => t.RuleCode));
    }

    /// <summary>prototype: <c>evaluate({ wind: 40, rainfall: 3 })</c> có storm.</summary>
    [Fact]
    public void Storm_triggers_on_wind_and_rain()
    {
        var triggered = _evaluator.Evaluate(MetricSnapshot.Of(
            (EnviroMetrics.Wind, 40),
            (EnviroMetrics.Rainfall, 3)));

        var storm = triggered.Single(t => t.RuleCode == "storm");

        Assert.Equal(AlertSeverity.Critical, storm.Severity);
        Assert.True(storm.IsComposite);
        Assert.Equal(2, storm.Conditions.Count);
    }

    [Fact]
    public void Empty_snapshot_triggers_nothing()
    {
        Assert.Empty(_evaluator.Evaluate(MetricSnapshot.Empty));
    }

    [Fact]
    public void Aqi_250_raises_both_aqi_rules()
    {
        var codes = _evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Aqi, 250)))
            .Select(t => t.RuleCode)
            .ToList();

        Assert.Contains("aqi-unhealthy", codes);
        Assert.Contains("aqi-very-unhealthy", codes);
    }

    [Fact]
    public void Triggered_alert_carries_threshold_and_actual_value()
    {
        var triggered = _evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Noise, 93.5)));
        var alert = triggered.Single(t => t.RuleCode == "harmful-noise");
        var condition = Assert.Single(alert.Conditions);

        Assert.Equal(EnviroMetrics.Noise, condition.Metric);
        Assert.Equal(93.5, condition.Actual);
        Assert.Equal(85, condition.Threshold);
        Assert.Equal(Comparator.Gte, condition.Op);
    }

    [Theory]
    [InlineData("aqi-unhealthy", EnviroMetrics.Aqi, 151)]
    [InlineData("aqi-very-unhealthy", EnviroMetrics.Aqi, 201)]
    [InlineData("uv-very-high", EnviroMetrics.Uv, 8)]
    [InlineData("extreme-heat", EnviroMetrics.Temperature, 35)]
    [InlineData("harmful-noise", EnviroMetrics.Noise, 85)]
    [InlineData("strong-wind", EnviroMetrics.Wind, 62)]
    [InlineData("heavy-rain", EnviroMetrics.Rainfall, 7.6)]
    public void Single_rule_boundary_is_inclusive(string code, string metric, double threshold)
    {
        Assert.Contains(code, _evaluator.Evaluate(MetricSnapshot.Of((metric, threshold))).Select(t => t.RuleCode));
        Assert.DoesNotContain(code, _evaluator.Evaluate(MetricSnapshot.Of((metric, threshold - 0.1))).Select(t => t.RuleCode));
    }

    [Theory]
    [InlineData("respiratory-risk", EnviroMetrics.Aqi, 101, EnviroMetrics.Humidity, 85)]
    [InlineData("heat-stress", EnviroMetrics.Temperature, 33, EnviroMetrics.Humidity, 70)]
    [InlineData("sun-and-heat", EnviroMetrics.Uv, 8, EnviroMetrics.Temperature, 33)]
    [InlineData("storm", EnviroMetrics.Wind, 38, EnviroMetrics.Rainfall, 2.5)]
    public void Composite_rule_boundary_is_inclusive_and_needs_both(
        string code,
        string metricA,
        double thresholdA,
        string metricB,
        double thresholdB)
    {
        // Đúng tại ngưỡng cả hai => kích hoạt.
        Assert.Contains(code, Codes((metricA, thresholdA), (metricB, thresholdB)));

        // Thiếu một chút ở bất kỳ điều kiện nào => không kích hoạt.
        Assert.DoesNotContain(code, Codes((metricA, thresholdA - 0.1), (metricB, thresholdB)));
        Assert.DoesNotContain(code, Codes((metricA, thresholdA), (metricB, thresholdB - 0.1)));

        // Chỉ có một metric => không kích hoạt.
        Assert.DoesNotContain(code, Codes((metricA, thresholdA)));
        Assert.DoesNotContain(code, Codes((metricB, thresholdB)));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Non_finite_value_never_triggers(double value)
    {
        Assert.DoesNotContain("aqi-unhealthy", Codes((EnviroMetrics.Aqi, value)));
    }

    [Fact]
    public void Evaluator_accepts_a_custom_rule_set()
    {
        var rule = new AlertRule(
            AlertRuleCodes.Storm,
            "chỉ dùng cho test",
            AlertSeverity.Warning,
            "advice",
            [new AlertCondition(EnviroMetrics.Co, Comparator.Lt, 100)]);

        var evaluator = new AlertEvaluator([rule]);

        Assert.Single(evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Co, 99))));
        Assert.Empty(evaluator.Evaluate(MetricSnapshot.Of((EnviroMetrics.Co, 100))));
    }

    private IEnumerable<string> Codes(params (string Metric, double Value)[] values) =>
        _evaluator.Evaluate(MetricSnapshot.Of(values)).Select(t => t.RuleCode);
}
