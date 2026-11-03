namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// NGUỒN DUY NHẤT ánh xạ mã luật (chuỗi của prototype) sang <see cref="Guid"/> mà contract
/// <c>AlertTriggered.RuleId</c> / <c>CompositeAlertTriggered.RuleId</c> yêu cầu.
/// </summary>
/// <remarks>
/// Bảng này ĐÔNG CỨNG: các service khác (Notification, Environmental) sẽ lưu RuleId làm khóa,
/// nên đổi giá trị ở đây là phá dữ liệu đã có. Hai test bảo vệ bảng:
/// <c>Rule_ids_are_unique</c> và <c>Rule_ids_match_the_frozen_mapping_table</c>.
/// Quy ước: <c>a1000001-...</c> cho luật đơn, <c>a1000002-...</c> cho luật composite.
/// </remarks>
public static class AlertRuleIds
{
    private static readonly Dictionary<string, Guid> Map = new(StringComparer.Ordinal)
    {
        // ---- luật đơn ----
        [AlertRuleCodes.AqiUnhealthy] = Guid.Parse("a1000001-0000-4000-8000-000000000001"),
        [AlertRuleCodes.AqiVeryUnhealthy] = Guid.Parse("a1000001-0000-4000-8000-000000000002"),
        [AlertRuleCodes.UvVeryHigh] = Guid.Parse("a1000001-0000-4000-8000-000000000003"),
        [AlertRuleCodes.ExtremeHeat] = Guid.Parse("a1000001-0000-4000-8000-000000000004"),
        [AlertRuleCodes.HarmfulNoise] = Guid.Parse("a1000001-0000-4000-8000-000000000005"),
        [AlertRuleCodes.StrongWind] = Guid.Parse("a1000001-0000-4000-8000-000000000006"),
        [AlertRuleCodes.HeavyRain] = Guid.Parse("a1000001-0000-4000-8000-000000000007"),

        // ---- luật composite ----
        [AlertRuleCodes.RespiratoryRisk] = Guid.Parse("a1000002-0000-4000-8000-000000000001"),
        [AlertRuleCodes.HeatStress] = Guid.Parse("a1000002-0000-4000-8000-000000000002"),
        [AlertRuleCodes.SunAndHeat] = Guid.Parse("a1000002-0000-4000-8000-000000000003"),
        [AlertRuleCodes.Storm] = Guid.Parse("a1000002-0000-4000-8000-000000000004")
    };

    public static IReadOnlyDictionary<string, Guid> All => Map;

    /// <summary>Guid của mã luật. Ném nếu mã chưa được khai báo trong bảng.</summary>
    public static Guid For(string code) =>
        Map.TryGetValue(code, out var id)
            ? id
            : throw new KeyNotFoundException($"Mã luật '{code}' chưa có trong AlertRuleIds.");

    /// <summary>Tra ngược Guid về mã luật (dùng khi đọc dữ liệu cũ / debug).</summary>
    public static string? CodeOf(Guid id)
    {
        foreach (var (code, value) in Map)
        {
            if (value == id)
            {
                return code;
            }
        }

        return null;
    }
}
