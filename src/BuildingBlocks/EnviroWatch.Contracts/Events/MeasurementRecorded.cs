namespace EnviroWatch.Contracts.Events;

public record MeasurementRecorded(
    Guid RegionId,
    string Metric,
    double Value,
    string Unit,
    string Source,
    DateTimeOffset Timestamp);
