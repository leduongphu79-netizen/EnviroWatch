namespace EnviroWatch.Contracts.Events;

public record AlertTriggered(
    Guid RegionId,
    Guid RuleId,
    string Severity,
    string Metric,
    double Value,
    double Threshold,
    DateTimeOffset Timestamp);
