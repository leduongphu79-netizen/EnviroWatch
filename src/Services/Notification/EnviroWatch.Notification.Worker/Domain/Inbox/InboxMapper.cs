using System.Text.Json;
using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Notification.Worker.Domain.Inbox;

/// <summary>
/// Chiếu một dòng DB thành <see cref="InboxItem"/> (design §2). Tên vùng / luật / metric lấy từ bảng tin cậy; từ <c>payload</c> chỉ lấy giá trị đo, ngưỡng, so sánh,
/// lời khuyên, và chiếu lại từng trường (không bao giờ chuyển nguyên jsonb). Dữ liệu hỏng không làm mất thông báo: trả dòng với phần cấu trúc rỗng.
/// </summary>
public static class InboxMapper
{
    private const int MaxConditions = 8;
    private const int MaxAdviceLength = 500;

    private static readonly HashSet<string> Comparators = new(StringComparer.Ordinal) { ">=", ">", "<=", "<" };

    public static (InboxItem Item, bool RegionKnown, bool PayloadValid) Map(InboxEntry e)
    {
        var region = RegionCatalog.FindById(e.RegionId);
        var rule = AlertRuleDisplay.Find(e.RuleId);
        var payloadValid = TryReadPayload(e.PayloadJson, out var conditions, out var advice);

        var item = new InboxItem(
            e.Id,
            e.Kind,
            e.Severity,
            e.Title,
            e.Body,
            region is null ? new InboxRegion("unknown", "Unknown region", string.Empty) : new InboxRegion(region.Slug, region.Name, region.Country),
            new InboxRule(e.RuleId, rule?.Code ?? AlertRuleDisplay.UnknownRuleCode, rule?.Name ?? AlertRuleDisplay.UnknownRuleName),
            conditions,
            advice,
            e.AlertSince,
            e.CreatedAt,
            e.ReadAt);

        return (item, region is not null, payloadValid);
    }

    private static bool TryReadPayload(string json, out IReadOnlyList<InboxCondition> conditions, out string advice)
    {
        conditions = [];
        advice = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("conditions", out var items)
                || items.ValueKind != JsonValueKind.Array
                || items.GetArrayLength() is 0 or > MaxConditions)
            {
                return false;
            }

            var parsed = new List<InboxCondition>(items.GetArrayLength());
            foreach (var c in items.EnumerateArray())
            {
                if (!TryReadCondition(c, out var condition))
                {
                    return false;
                }

                parsed.Add(condition);
            }

            if (!doc.RootElement.TryGetProperty("advice", out var adviceElement) || adviceElement.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            conditions = parsed;
            advice = TextSanitizer.Clean(adviceElement.GetString(), MaxAdviceLength);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryReadCondition(JsonElement c, out InboxCondition condition)
    {
        condition = null!;
        if (c.ValueKind != JsonValueKind.Object
            || !c.TryGetProperty("metric", out var metricElement) || metricElement.ValueKind != JsonValueKind.String
            || !c.TryGetProperty("comparator", out var comparatorElement) || comparatorElement.ValueKind != JsonValueKind.String
            || !c.TryGetProperty("value", out var valueElement) || valueElement.ValueKind != JsonValueKind.Number
            || !c.TryGetProperty("threshold", out var thresholdElement) || thresholdElement.ValueKind != JsonValueKind.Number
            || !valueElement.TryGetDouble(out var value) || !double.IsFinite(value)
            || !thresholdElement.TryGetDouble(out var threshold) || !double.IsFinite(threshold))
        {
            return false;
        }

        var metric = metricElement.GetString()!;
        var comparator = comparatorElement.GetString()!;
        if (!MetricDisplay.Metrics.Contains(metric) || !Comparators.Contains(comparator))
        {
            return false;
        }

        condition = new InboxCondition(metric, MetricDisplay.NameOf(metric), MetricDisplay.UnitOf(metric), value, threshold, comparator);
        return true;
    }
}
