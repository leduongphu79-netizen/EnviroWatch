namespace EnviroWatch.Contracts.Events;

public record CompositeAlertCondition(string Metric, double Value, double Threshold, string Comparator);

public record CompositeAlertTriggered(
    Guid RegionId,
    Guid RuleId,
    string Severity,
    IReadOnlyList<CompositeAlertCondition> Conditions,
    string Advice,
    DateTimeOffset Timestamp);
