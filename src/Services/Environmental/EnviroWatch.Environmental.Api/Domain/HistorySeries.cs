using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Environmental.Api.Domain;

public sealed record HistorySeries(
    Region Region,
    MetricDefinition Metric,
    int Hours,
    TimeSpan BucketWidth,
    DateTimeOffset From,
    DateTimeOffset To,
    IReadOnlyList<HistoryBucket> Points);
