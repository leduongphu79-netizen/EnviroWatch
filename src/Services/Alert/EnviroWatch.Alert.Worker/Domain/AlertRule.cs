namespace EnviroWatch.Alert.Worker.Domain;

public sealed record AlertRule(
    string Code,
    string Name,
    string Severity,
    string Advice,
    IReadOnlyList<AlertCondition> Conditions) : IAlertRule
{
    /// <summary>Guid tra từ bảng đông cứng <see cref="AlertRuleIds"/>.</summary>
    public Guid Id { get; } = AlertRuleIds.For(Code);

    public bool IsComposite => Conditions.Count > 1;
}
