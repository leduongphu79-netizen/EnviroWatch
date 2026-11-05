namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Một luật cảnh báo như Alert Service định nghĩa, dùng để hiển thị trong email.</summary>
public sealed record AlertRuleInfo(
    Guid Id,
    string Code,
    string Name,
    string Severity,
    string Advice,
    IReadOnlyList<RuleCondition> Conditions)
{
    public bool IsComposite => Conditions.Count > 1;
}
