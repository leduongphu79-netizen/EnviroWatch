using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Dạng chuẩn hóa chung của <c>AlertTriggered</c> và <c>CompositeAlertTriggered</c> sau khi
/// <see cref="AlertNoticeFactory"/> đã kiểm tra. Mọi chuỗi ở đây hoặc đến từ bảng tin cậy
/// (Region, Rule) hoặc đã qua whitelist / <see cref="TextSanitizer"/> (Advice).
/// </summary>
public sealed record AlertNotice(
    AlertKey Key,
    AlertKind Kind,
    Region Region,
    AlertRuleInfo? Rule,
    string Severity,
    IReadOnlyList<NoticeCondition> Conditions,
    string Advice)
{
    public string RuleName => Rule?.Name ?? AlertRuleDisplay.UnknownRuleName;

    public string RuleCode => Rule?.Code ?? AlertRuleDisplay.UnknownRuleCode;

    public string KindValue => Kind == AlertKind.Composite ? "composite" : "single";

    /// <summary>Giá trị header <c>X-EnviroWatch-Alert</c> — chỉ từ bảng tin cậy.</summary>
    public string Tag => $"{RuleCode}; region={Region.Slug}";
}
