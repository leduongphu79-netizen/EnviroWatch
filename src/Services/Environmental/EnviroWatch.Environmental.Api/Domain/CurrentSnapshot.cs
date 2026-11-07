using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Environmental.Api.Domain;

/// <param name="Metrics">Luôn đủ 13 phần tử, theo <see cref="MetricDefinitions.Ordered"/> (design §4.4).</param>
/// <param name="UpdatedAt">recorded_at lớn nhất; null nếu vùng chưa có số đo nào.</param>
public sealed record CurrentSnapshot(Region Region, DateTimeOffset? UpdatedAt, IReadOnlyList<CurrentMetric> Metrics);
