namespace EnviroWatch.Environmental.Api.Domain.InMemory;

/// <summary>
/// <see cref="IReadingStore"/> trong bộ nhớ cho test — cùng ngữ nghĩa với <c>PostgresReadingStore</c>:
/// khóa (region, metric, recorded_at) giữ bản đầu (= <c>ON CONFLICT DO NOTHING</c>), "mới nhất" theo recorded_at
/// (không theo thứ tự ghi), bucket căn bằng <see cref="BucketPlanner.Floor"/> (= <c>date_bin</c>).
/// </summary>
public sealed class InMemoryReadingStore : IReadingStore
{
    private readonly object _gate = new();
    private readonly Dictionary<(Guid RegionId, string Metric, DateTimeOffset RecordedAt), Measurement> _rows = new();

    public IReadOnlyList<Measurement> Rows
    {
        get
        {
            lock (_gate)
            {
                return _rows.Values.ToArray();
            }
        }
    }

    public Task<InsertResult> InsertAsync(Measurement measurement, CancellationToken ct = default)
    {
        var key = (measurement.RegionId, measurement.Metric, TimePrecision.ToStorage(measurement.RecordedAt));
        lock (_gate)
        {
            if (_rows.TryGetValue(key, out var existing))
            {
                return Task.FromResult(InsertResult.Duplicate(existing.Value));
            }

            _rows[key] = measurement with { RecordedAt = key.Item3 };
            return Task.FromResult(InsertResult.New);
        }
    }

    public Task<IReadOnlyList<LatestReading>> GetLatestAsync(
        IReadOnlyList<Guid> regionIds,
        IReadOnlyList<string> metrics,
        CancellationToken ct = default)
    {
        var regions = regionIds.ToHashSet();
        var wanted = metrics.ToHashSet(StringComparer.Ordinal);

        lock (_gate)
        {
            IReadOnlyList<LatestReading> result = _rows.Values
                .Where(m => regions.Contains(m.RegionId) && wanted.Contains(m.Metric))
                .GroupBy(m => (m.RegionId, m.Metric))
                .Select(g => g.MaxBy(m => m.RecordedAt)!)
                .Select(m => new LatestReading(m.RegionId, m.Metric, m.Value, m.Unit, m.Source, m.RecordedAt))
                .ToArray();

            return Task.FromResult(result);
        }
    }

    public Task<IReadOnlyList<HistoryBucket>> GetBucketsAsync(
        Guid regionId,
        string metric,
        DateTimeOffset from,
        DateTimeOffset to,
        TimeSpan width,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<HistoryBucket> result = _rows.Values
                .Where(m => m.RegionId == regionId && m.Metric == metric && m.RecordedAt >= from && m.RecordedAt <= to)
                .GroupBy(m => BucketPlanner.Floor(m.RecordedAt, width))
                .OrderBy(g => g.Key)
                .Select(g => new HistoryBucket(g.Key, g.Average(m => m.Value), g.Min(m => m.Value), g.Max(m => m.Value), g.Count()))
                .ToArray();

            return Task.FromResult(result);
        }
    }
}
