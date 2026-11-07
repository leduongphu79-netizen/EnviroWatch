namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Một ô của <c>current</c>. <see cref="Reading"/> null = metric chưa có dữ liệu ở vùng này.</summary>
public sealed record CurrentMetric(MetricDefinition Definition, LatestReading? Reading, bool? Stale, Category? Category);
