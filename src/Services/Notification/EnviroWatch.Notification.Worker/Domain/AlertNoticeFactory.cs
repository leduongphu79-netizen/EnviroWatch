using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Kiểm tra và chuẩn hóa hai event của contract. Nguyên tắc: <b>whitelist trước, escape sau</b>
/// (docs/notification-service-design.md §5.3). Dữ liệu rác bị từ chối (consumer log rồi bỏ, không retry —
/// retry không sửa được nội dung message), trừ RuleId lạ: vẫn gửi với tên chung để không nuốt cảnh báo.
/// </summary>
public static class AlertNoticeFactory
{
    public const int MaxConditions = 8;
    public const int MaxAdviceLength = 500;
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    private static readonly HashSet<string> Comparators = new(StringComparer.Ordinal) { ">=", ">", "<=", "<" };

    public static NoticeResult From(AlertTriggered evt, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(evt);

        var common = ValidateCommon(evt.RegionId, evt.Severity, evt.Timestamp, now, out var region);
        if (common is not null)
        {
            return NoticeResult.Reject(common);
        }

        var rule = AlertRuleDisplay.Find(evt.RuleId);

        // Luật đơn: contract không mang comparator, lấy từ bảng; luật lạ → ">=" (cả 7 luật đơn đều ">=").
        var comparator = rule is { IsComposite: false } ? rule.Conditions[0].Comparator : ">=";

        var condition = ValidateCondition(evt.Metric, evt.Value, evt.Threshold, comparator);
        if (condition.Error is not null)
        {
            return NoticeResult.Reject(condition.Error);
        }

        var advice = rule is { IsComposite: false } ? rule.Advice : string.Empty;

        return new NoticeResult(
            new AlertNotice(
                AlertKey.Create(evt.RuleId, evt.RegionId, evt.Timestamp),
                AlertKind.Single,
                region!,
                rule,
                evt.Severity,
                new[] { condition.Value! },
                advice),
            null);
    }

    public static NoticeResult From(CompositeAlertTriggered evt, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(evt);

        var common = ValidateCommon(evt.RegionId, evt.Severity, evt.Timestamp, now, out var region);
        if (common is not null)
        {
            return NoticeResult.Reject(common);
        }

        if (evt.Conditions is null || evt.Conditions.Count == 0)
        {
            return NoticeResult.Reject("composite alert has no conditions");
        }

        if (evt.Conditions.Count > MaxConditions)
        {
            return NoticeResult.Reject($"composite alert has {evt.Conditions.Count} conditions (max {MaxConditions})");
        }

        var conditions = new List<NoticeCondition>(evt.Conditions.Count);
        foreach (var c in evt.Conditions)
        {
            if (c is null)
            {
                return NoticeResult.Reject("composite alert has a null condition");
            }

            var checkedCondition = ValidateCondition(c.Metric, c.Value, c.Threshold, c.Comparator);
            if (checkedCondition.Error is not null)
            {
                return NoticeResult.Reject(checkedCondition.Error);
            }

            conditions.Add(checkedCondition.Value!);
        }

        var rule = AlertRuleDisplay.Find(evt.RuleId);
        var advice = TextSanitizer.Clean(evt.Advice, MaxAdviceLength);
        if (advice.Length == 0 && rule is not null)
        {
            advice = rule.Advice;
        }

        return new NoticeResult(
            new AlertNotice(
                AlertKey.Create(evt.RuleId, evt.RegionId, evt.Timestamp),
                AlertKind.Composite,
                region!,
                rule,
                evt.Severity,
                conditions,
                advice),
            null);
    }

    private static string? ValidateCommon(Guid regionId, string? severity, DateTimeOffset timestamp, DateTimeOffset now, out Region? region)
    {
        region = RegionCatalog.FindById(regionId);
        if (region is null)
        {
            return $"unknown region {regionId}";
        }

        if (!AlertSeverity.IsKnown(severity))
        {
            return $"unknown severity '{TextSanitizer.ForLog(severity)}'";
        }

        if (timestamp == default)
        {
            return "missing timestamp";
        }

        if (timestamp > now + FutureTolerance)
        {
            return $"timestamp {timestamp:O} is in the future";
        }

        return null;
    }

    private static (NoticeCondition? Value, string? Error) ValidateCondition(string? metric, double value, double threshold, string? comparator)
    {
        if (metric is null || !EnviroMetrics.All.Contains(metric))
        {
            return (null, $"unknown metric '{TextSanitizer.ForLog(metric)}'");
        }

        if (comparator is null || !Comparators.Contains(comparator))
        {
            return (null, $"unknown comparator '{TextSanitizer.ForLog(comparator)}'");
        }

        if (!double.IsFinite(value) || !double.IsFinite(threshold))
        {
            return (null, $"non-finite value/threshold for metric '{metric}'");
        }

        return (new NoticeCondition(metric, value, threshold, comparator), null);
    }
}
