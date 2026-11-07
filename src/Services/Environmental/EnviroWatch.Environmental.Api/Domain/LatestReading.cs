namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Dòng mới nhất (theo <c>recorded_at</c>, không theo thứ tự đến) của một (vùng, metric).</summary>
public sealed record LatestReading(
    Guid RegionId,
    string Metric,
    double Value,
    string Unit,
    string Source,
    DateTimeOffset RecordedAt);
