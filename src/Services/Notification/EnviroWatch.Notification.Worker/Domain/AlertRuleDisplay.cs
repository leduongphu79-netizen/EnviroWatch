using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// BẢNG ĐÔNG CỨNG — bản sao của <c>AlertRuleIds</c> + <c>AlertRuleCatalog</c> trong
/// <c>EnviroWatch.Alert.Worker</c>. Contract <c>AlertTriggered</c> / <c>CompositeAlertTriggered</c>
/// không có tên luật, advice của luật đơn hay comparator của luật đơn, nên Notification phải tự giữ
/// (quyết định câu hỏi 1 của docs/notification-service-design.md — không đổi Contracts).
/// </summary>
/// <remarks>
/// Hai lớp bảo vệ:
/// <list type="bullet">
///   <item><c>AlertRuleDisplayTests</c> — 11 Guid đông cứng, không trùng.</item>
///   <item><c>AlertRuleTableCrossCheckTests</c> trong <c>tests/EnviroWatch.IntegrationTests</c> — so từng
///   trường với bảng của Alert; ĐỎ nếu ai đổi luật bên Alert mà không đổi ở đây.</item>
/// </list>
/// Thứ tự và giá trị chép nguyên từ <c>prototype/src/alerts.js</c> (qua Alert Service).
/// </remarks>
public static class AlertRuleDisplay
{
    public const string UnknownRuleName = "Environmental alert";
    public const string UnknownRuleCode = "unknown-rule";

    private static readonly AlertRuleInfo[] Rules =
    [
        // ---------------- luật đơn (a1000001-...) ----------------
        Single("a1000001-0000-4000-8000-000000000001", "aqi-unhealthy", "Unhealthy air quality", AlertSeverity.Warning,
            "Limit prolonged outdoor activity; sensitive groups should stay indoors.",
            EnviroMetrics.Aqi, 151),
        Single("a1000001-0000-4000-8000-000000000002", "aqi-very-unhealthy", "Very unhealthy air quality", AlertSeverity.Critical,
            "Avoid outdoor activity and wear a certified mask if you must go out.",
            EnviroMetrics.Aqi, 201),
        Single("a1000001-0000-4000-8000-000000000003", "uv-very-high", "Very high UV index", AlertSeverity.Warning,
            "Use sunscreen, a hat and sunglasses; avoid midday sun.",
            EnviroMetrics.Uv, 8),
        Single("a1000001-0000-4000-8000-000000000004", "extreme-heat", "Extreme heat", AlertSeverity.Warning,
            "Stay hydrated and avoid strenuous outdoor work.",
            EnviroMetrics.Temperature, 35),
        Single("a1000001-0000-4000-8000-000000000005", "harmful-noise", "Harmful noise level", AlertSeverity.Warning,
            "Prolonged exposure can damage hearing; use ear protection.",
            EnviroMetrics.Noise, 85),
        Single("a1000001-0000-4000-8000-000000000006", "strong-wind", "Strong wind", AlertSeverity.Warning,
            "Secure loose objects and avoid exposed areas.",
            EnviroMetrics.Wind, 62),
        Single("a1000001-0000-4000-8000-000000000007", "heavy-rain", "Heavy rain", AlertSeverity.Warning,
            "Expect flooding on low-lying roads; allow extra travel time.",
            EnviroMetrics.Rainfall, 7.6),

        // ------------- luật composite (a1000002-...) -------------
        Composite("a1000002-0000-4000-8000-000000000001", "respiratory-risk", "Respiratory risk (polluted + humid air)", AlertSeverity.Warning,
            "Humid, polluted air is harder on the lungs; people with asthma or COPD should stay indoors.",
            new RuleCondition(EnviroMetrics.Aqi, ">=", 101), new RuleCondition(EnviroMetrics.Humidity, ">=", 85)),
        Composite("a1000002-0000-4000-8000-000000000002", "heat-stress", "Heat stress (hot + humid)", AlertSeverity.Warning,
            "Sweat evaporates poorly in humid heat; rest in shade and drink water often.",
            new RuleCondition(EnviroMetrics.Temperature, ">=", 33), new RuleCondition(EnviroMetrics.Humidity, ">=", 70)),
        Composite("a1000002-0000-4000-8000-000000000003", "sun-and-heat", "Outdoor exertion risk (strong sun + heat)", AlertSeverity.Warning,
            "Postpone outdoor exercise until the evening.",
            new RuleCondition(EnviroMetrics.Uv, ">=", 8), new RuleCondition(EnviroMetrics.Temperature, ">=", 33)),
        Composite("a1000002-0000-4000-8000-000000000004", "storm", "Storm conditions (wind + rain)", AlertSeverity.Critical,
            "Avoid travelling if possible; stay away from trees and signs.",
            new RuleCondition(EnviroMetrics.Wind, ">=", 38), new RuleCondition(EnviroMetrics.Rainfall, ">=", 2.5)),
    ];

    private static readonly Dictionary<Guid, AlertRuleInfo> ById = Rules.ToDictionary(r => r.Id);

    private static readonly Dictionary<string, AlertRuleInfo> ByCode =
        Rules.ToDictionary(r => r.Code, StringComparer.Ordinal);

    public static IReadOnlyList<AlertRuleInfo> All { get; } = Array.AsReadOnly(Rules);

    public static AlertRuleInfo? Find(Guid ruleId) => ById.GetValueOrDefault(ruleId);

    public static AlertRuleInfo? FindByCode(string code) => ByCode.GetValueOrDefault(code);

    private static AlertRuleInfo Single(string id, string code, string name, string severity, string advice, string metric, double threshold) =>
        new(Guid.Parse(id), code, name, severity, advice, new[] { new RuleCondition(metric, ">=", threshold) });

    private static AlertRuleInfo Composite(string id, string code, string name, string severity, string advice, params RuleCondition[] conditions) =>
        new(Guid.Parse(id), code, name, severity, advice, conditions);
}
