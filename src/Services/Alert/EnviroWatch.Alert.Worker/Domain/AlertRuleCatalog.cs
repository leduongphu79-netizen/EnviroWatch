using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// 11 luật cảnh báo, chép nguyên ngưỡng / severity / advice từ <c>RULES</c> của
/// <c>prototype/src/alerts.js</c>. Guid lấy từ <see cref="AlertRuleIds"/>, không viết trực tiếp ở đây.
/// </summary>
public static class AlertRuleCatalog
{
    public static readonly IReadOnlyList<IAlertRule> Default = new IAlertRule[]
    {
        // ---------------- luật đơn (7) ----------------
        new AlertRule(
            AlertRuleCodes.AqiUnhealthy,
            "Unhealthy air quality",
            AlertSeverity.Warning,
            "Limit prolonged outdoor activity; sensitive groups should stay indoors.",
            new[] { new AlertCondition(EnviroMetrics.Aqi, Comparator.Gte, 151) }),

        new AlertRule(
            AlertRuleCodes.AqiVeryUnhealthy,
            "Very unhealthy air quality",
            AlertSeverity.Critical,
            "Avoid outdoor activity and wear a certified mask if you must go out.",
            new[] { new AlertCondition(EnviroMetrics.Aqi, Comparator.Gte, 201) }),

        new AlertRule(
            AlertRuleCodes.UvVeryHigh,
            "Very high UV index",
            AlertSeverity.Warning,
            "Use sunscreen, a hat and sunglasses; avoid midday sun.",
            new[] { new AlertCondition(EnviroMetrics.Uv, Comparator.Gte, 8) }),

        new AlertRule(
            AlertRuleCodes.ExtremeHeat,
            "Extreme heat",
            AlertSeverity.Warning,
            "Stay hydrated and avoid strenuous outdoor work.",
            new[] { new AlertCondition(EnviroMetrics.Temperature, Comparator.Gte, 35) }),

        new AlertRule(
            AlertRuleCodes.HarmfulNoise,
            "Harmful noise level",
            AlertSeverity.Warning,
            "Prolonged exposure can damage hearing; use ear protection.",
            new[] { new AlertCondition(EnviroMetrics.Noise, Comparator.Gte, 85) }),

        new AlertRule(
            AlertRuleCodes.StrongWind,
            "Strong wind",
            AlertSeverity.Warning,
            "Secure loose objects and avoid exposed areas.",
            new[] { new AlertCondition(EnviroMetrics.Wind, Comparator.Gte, 62) }),

        new AlertRule(
            AlertRuleCodes.HeavyRain,
            "Heavy rain",
            AlertSeverity.Warning,
            "Expect flooding on low-lying roads; allow extra travel time.",
            new[] { new AlertCondition(EnviroMetrics.Rainfall, Comparator.Gte, 7.6) }),

        // ------------- luật composite (4) -------------
        new AlertRule(
            AlertRuleCodes.RespiratoryRisk,
            "Respiratory risk (polluted + humid air)",
            AlertSeverity.Warning,
            "Humid, polluted air is harder on the lungs; people with asthma or COPD should stay indoors.",
            new[]
            {
                new AlertCondition(EnviroMetrics.Aqi, Comparator.Gte, 101),
                new AlertCondition(EnviroMetrics.Humidity, Comparator.Gte, 85)
            }),

        new AlertRule(
            AlertRuleCodes.HeatStress,
            "Heat stress (hot + humid)",
            AlertSeverity.Warning,
            "Sweat evaporates poorly in humid heat; rest in shade and drink water often.",
            new[]
            {
                new AlertCondition(EnviroMetrics.Temperature, Comparator.Gte, 33),
                new AlertCondition(EnviroMetrics.Humidity, Comparator.Gte, 70)
            }),

        new AlertRule(
            AlertRuleCodes.SunAndHeat,
            "Outdoor exertion risk (strong sun + heat)",
            AlertSeverity.Warning,
            "Postpone outdoor exercise until the evening.",
            new[]
            {
                new AlertCondition(EnviroMetrics.Uv, Comparator.Gte, 8),
                new AlertCondition(EnviroMetrics.Temperature, Comparator.Gte, 33)
            }),

        new AlertRule(
            AlertRuleCodes.Storm,
            "Storm conditions (wind + rain)",
            AlertSeverity.Critical,
            "Avoid travelling if possible; stay away from trees and signs.",
            new[]
            {
                new AlertCondition(EnviroMetrics.Wind, Comparator.Gte, 38),
                new AlertCondition(EnviroMetrics.Rainfall, Comparator.Gte, 2.5)
            })
    };

    public static IAlertRule? ByCode(string code)
    {
        foreach (var rule in Default)
        {
            if (string.Equals(rule.Code, code, StringComparison.Ordinal))
            {
                return rule;
            }
        }

        return null;
    }
}
