namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Alert vừa được raise lần đầu — tương ứng event <c>{ type: 'raised', ... }</c> của prototype.
/// Đây là thứ duy nhất dẫn tới một message trên RabbitMQ.
/// </summary>
public sealed record RaisedAlert(
    Guid RegionId,
    Guid RuleId,
    string RuleCode,
    string RuleName,
    string Severity,
    bool IsComposite,
    string Advice,
    IReadOnlyList<EvaluatedCondition> Conditions,
    DateTimeOffset Since)
{
    public static RaisedAlert From(ActiveAlert alert) => new(
        alert.RegionId,
        alert.RuleId,
        alert.RuleCode,
        alert.RuleName,
        alert.Severity,
        alert.IsComposite,
        alert.Advice,
        alert.Conditions,
        alert.Since);
}
