using System.Collections.Concurrent;

namespace EnviroWatch.Alert.Worker.Domain.InMemory;

/// <summary>
/// Bản in-memory của <see cref="IRegionReadingStore"/>, có áp dụng
/// <see cref="AlertOptions.ReadingTtl"/>. Production dùng bản EF Core trên bảng
/// <c>region_readings</c>.
/// </summary>
public sealed class InMemoryRegionReadingStore : IRegionReadingStore
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, Reading>> _byRegion = new();
    private readonly AlertOptions _options;

    public InMemoryRegionReadingStore() : this(new AlertOptions())
    {
    }

    public InMemoryRegionReadingStore(AlertOptions options) => _options = options;

    public Task<MetricSnapshot> ApplyAsync(
        Guid regionId,
        string metric,
        double value,
        DateTimeOffset recordedAt,
        CancellationToken ct = default)
    {
        var readings = _byRegion.GetOrAdd(regionId, _ => new ConcurrentDictionary<string, Reading>(StringComparer.Ordinal));

        readings.AddOrUpdate(
            metric,
            _ => new Reading(value, recordedAt),
            // Message tới trễ (timestamp cũ hơn cái đang có) không được ghi đè giá trị mới hơn.
            (_, current) => recordedAt >= current.RecordedAt ? new Reading(value, recordedAt) : current);

        var snapshot = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var (key, reading) in readings)
        {
            if (recordedAt - reading.RecordedAt <= _options.ReadingTtl)
            {
                snapshot[key] = reading.Value;
            }
        }

        return Task.FromResult(new MetricSnapshot(snapshot));
    }

    private readonly record struct Reading(double Value, DateTimeOffset RecordedAt);
}
