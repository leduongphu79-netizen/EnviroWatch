using System.Text.Json;

namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// JSON có cấu trúc lưu vào <c>notifications.payload</c> để Vue dashboard tự render (Phase 2).
/// Chỉ chứa dữ liệu đã kiểm tra; Vue vẫn phải escape khi hiển thị.
/// </summary>
public static class NoticePayload
{
    public static string ToJson(AlertNotice notice) => JsonSerializer.Serialize(new
    {
        kind = notice.KindValue,
        ruleId = notice.Key.RuleId,
        ruleCode = notice.RuleCode,
        ruleName = notice.RuleName,
        severity = notice.Severity,
        since = notice.Key.Since,
        region = new
        {
            id = notice.Region.Id,
            slug = notice.Region.Slug,
            name = notice.Region.Name,
            country = notice.Region.Country,
        },
        conditions = notice.Conditions.Select(c => new
        {
            metric = c.Metric,
            name = MetricDisplay.NameOf(c.Metric),
            unit = MetricDisplay.UnitOf(c.Metric),
            value = c.Value,
            threshold = c.Threshold,
            comparator = c.Comparator,
        }),
        advice = notice.Advice,
    });
}
