using EnviroWatch.Alert.Worker.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Alert.Worker.Data;

/// <summary>
/// Bản Postgres của <see cref="IRegionReadingStore"/>: upsert số đo rồi dựng snapshot các metric
/// còn trong hạn <see cref="AlertOptions.ReadingTtl"/>.
/// </summary>
public sealed class EfRegionReadingStore : IRegionReadingStore
{
    private readonly AlertDbContext _db;
    private readonly AlertOptions _options;

    public EfRegionReadingStore(AlertDbContext db, IOptions<AlertOptions> options)
    {
        _db = db;
        _options = options.Value;
    }

    public async Task<MetricSnapshot> ApplyAsync(
        Guid regionId,
        string metric,
        double value,
        DateTimeOffset recordedAt,
        CancellationToken ct = default)
    {
        var existing = await _db.RegionReadings
            .FirstOrDefaultAsync(r => r.RegionId == regionId && r.Metric == metric, ct);

        if (existing is null)
        {
            _db.RegionReadings.Add(new RegionReadingEntity
            {
                RegionId = regionId,
                Metric = metric,
                Value = value,
                RecordedAt = recordedAt
            });
        }
        else if (recordedAt >= existing.RecordedAt)
        {
            // Message tới trễ (timestamp cũ hơn) không được ghi đè giá trị mới hơn.
            existing.Value = value;
            existing.RecordedAt = recordedAt;
        }

        await _db.SaveChangesAsync(ct);

        var cutoff = recordedAt - _options.ReadingTtl;

        var fresh = await _db.RegionReadings
            .Where(r => r.RegionId == regionId && r.RecordedAt >= cutoff)
            .AsNoTracking()
            .ToListAsync(ct);

        var snapshot = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var reading in fresh)
        {
            snapshot[reading.Metric] = reading.Value;
        }

        return new MetricSnapshot(snapshot);
    }
}
