using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Identity.Api.Domain.Subscriptions;

namespace EnviroWatch.Identity.Api.Domain.Rules;

public sealed record RuleCondition(string Metric, string Comparator, double Threshold);

public sealed record AlertRuleInfo(
    Guid Id, string Code, string Name, string Severity, bool IsComposite, IReadOnlyList<RuleCondition> Conditions);

/// <summary>
/// BẢNG ĐÔNG CỨNG — bản sao THỨ BA của 11 luật (sau Alert và Notification), vì Contracts không mang mã / tên luật (design §8.2,
/// quyết định câu 11). Chỉ những gì Identity cần: Guid (lưu trong <c>rule_ids</c>, đi trong event Phase 2), mã (API), tên, mức độ
/// (kiểm subscription có thể kích hoạt), điều kiện (để Vue hiển thị "AQI ≥ 151"). Không có advice: Identity không gửi mail.
/// </summary>
/// <remarks>
/// Hai lớp bảo vệ: <c>AlertRuleCatalogTests</c> (Guid đông cứng, không trùng) và <c>IdentityRuleTableCrossCheckTests</c> trong
/// <c>tests/EnviroWatch.IntegrationTests</c> — so từng trường với bảng của Alert, ĐỎ nếu một bên đổi mà bên kia không.
/// </remarks>
public static class AlertRuleCatalog
{
    private static readonly AlertRuleInfo[] Rules =
    [
        Single("a1000001-0000-4000-8000-000000000001", "aqi-unhealthy", "Unhealthy air quality", Severity.Warning, EnviroMetrics.Aqi, 151),
        Single("a1000001-0000-4000-8000-000000000002", "aqi-very-unhealthy", "Very unhealthy air quality", Severity.Critical, EnviroMetrics.Aqi, 201),
        Single("a1000001-0000-4000-8000-000000000003", "uv-very-high", "Very high UV index", Severity.Warning, EnviroMetrics.Uv, 8),
        Single("a1000001-0000-4000-8000-000000000004", "extreme-heat", "Extreme heat", Severity.Warning, EnviroMetrics.Temperature, 35),
        Single("a1000001-0000-4000-8000-000000000005", "harmful-noise", "Harmful noise level", Severity.Warning, EnviroMetrics.Noise, 85),
        Single("a1000001-0000-4000-8000-000000000006", "strong-wind", "Strong wind", Severity.Warning, EnviroMetrics.Wind, 62),
        Single("a1000001-0000-4000-8000-000000000007", "heavy-rain", "Heavy rain", Severity.Warning, EnviroMetrics.Rainfall, 7.6),

        Composite("a1000002-0000-4000-8000-000000000001", "respiratory-risk", "Respiratory risk (polluted + humid air)", Severity.Warning,
            new RuleCondition(EnviroMetrics.Aqi, ">=", 101), new RuleCondition(EnviroMetrics.Humidity, ">=", 85)),
        Composite("a1000002-0000-4000-8000-000000000002", "heat-stress", "Heat stress (hot + humid)", Severity.Warning,
            new RuleCondition(EnviroMetrics.Temperature, ">=", 33), new RuleCondition(EnviroMetrics.Humidity, ">=", 70)),
        Composite("a1000002-0000-4000-8000-000000000003", "sun-and-heat", "Outdoor exertion risk (strong sun + heat)", Severity.Warning,
            new RuleCondition(EnviroMetrics.Uv, ">=", 8), new RuleCondition(EnviroMetrics.Temperature, ">=", 33)),
        Composite("a1000002-0000-4000-8000-000000000004", "storm", "Storm conditions (wind + rain)", Severity.Critical,
            new RuleCondition(EnviroMetrics.Wind, ">=", 38), new RuleCondition(EnviroMetrics.Rainfall, ">=", 2.5)),
    ];

    private static readonly Dictionary<string, AlertRuleInfo> ByCode = Rules.ToDictionary(r => r.Code, StringComparer.Ordinal);

    private static readonly Dictionary<Guid, AlertRuleInfo> ById = Rules.ToDictionary(r => r.Id);

    private static readonly Dictionary<Guid, int> OrderById = Rules.Select((r, i) => (r.Id, i)).ToDictionary(x => x.Id, x => x.i);

    /// <summary>Đúng thứ tự của Alert (7 đơn rồi 4 composite).</summary>
    public static IReadOnlyList<AlertRuleInfo> All { get; } = Array.AsReadOnly(Rules);

    /// <summary>Phân biệt hoa thường, như mọi mã luật trong hệ thống.</summary>
    public static AlertRuleInfo? FindByCode(string code) => ByCode.GetValueOrDefault(code);

    public static AlertRuleInfo? Find(Guid id) => ById.GetValueOrDefault(id);

    /// <summary>Vị trí trong bảng, để <c>rule_ids</c> luôn được lưu theo một thứ tự xác định.</summary>
    public static int OrderOf(Guid id) => OrderById.GetValueOrDefault(id, int.MaxValue);

    private static AlertRuleInfo Single(string id, string code, string name, string severity, string metric, double threshold) =>
        new(Guid.Parse(id), code, name, severity, false, [new RuleCondition(metric, ">=", threshold)]);

    private static AlertRuleInfo Composite(string id, string code, string name, string severity, params RuleCondition[] conditions) =>
        new(Guid.Parse(id), code, name, severity, true, conditions);
}
