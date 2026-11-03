namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Alert vừa hết điều kiện — tương ứng event <c>{ type: 'resolved', ... }</c> của prototype.
/// </summary>
/// <remarks>
/// KHÔNG có message tương ứng trên bus: contract <c>EnviroWatch.Contracts.Events</c> chưa có
/// <c>AlertResolved</c>. Hiện chỉ ghi DB + log. Xem §9.1 của docs/alert-service-design.md.
/// </remarks>
public sealed record ResolvedAlert(
    Guid RegionId,
    Guid RuleId,
    string RuleCode,
    string RuleName,
    string Severity,
    bool IsComposite,
    string Advice,
    IReadOnlyList<EvaluatedCondition> Conditions,
    DateTimeOffset Since,
    DateTimeOffset ResolvedAt)
{
    /// <summary>Alert đã kéo dài bao lâu trước khi hết.</summary>
    public TimeSpan Duration => ResolvedAt - Since;

    public static ResolvedAlert From(ActiveAlert alert, DateTimeOffset resolvedAt) => new(
        alert.RegionId,
        alert.RuleId,
        alert.RuleCode,
        alert.RuleName,
        alert.Severity,
        alert.IsComposite,
        alert.Advice,
        alert.Conditions,
        alert.Since,
        resolvedAt);
}
