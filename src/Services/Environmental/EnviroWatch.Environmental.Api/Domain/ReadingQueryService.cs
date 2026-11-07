using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Environmental.Api.Domain.Simulation;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Các truy vấn đọc của API. Nhận <see cref="IReadingStore"/> + <see cref="TimeProvider"/>, không biết HTTP.</summary>
public sealed class ReadingQueryService
{
    /// <summary>Metric mà <c>/map</c> cần; mỗi vùng 5 lần dò index thay vì 13.</summary>
    public static readonly IReadOnlyList<string> MapMetrics =
        [EnviroMetrics.Aqi, EnviroMetrics.Pm25, EnviroMetrics.Temperature, EnviroMetrics.Humidity, EnviroMetrics.Wind];

    private static readonly IReadOnlyList<Guid> AllRegionIds = RegionCatalog.All.Select(r => r.Id).ToArray();

    private readonly IReadingStore _store;
    private readonly TimeProvider _time;
    private readonly EnvironmentalOptions _options;

    public ReadingQueryService(IReadingStore store, TimeProvider time, IOptions<EnvironmentalOptions> options)
    {
        _store = store;
        _time = time;
        _options = options.Value;
    }

    public async Task<CurrentSnapshot> GetCurrentAsync(Region region, CancellationToken ct = default)
    {
        var latest = await _store.GetLatestAsync([region.Id], MetricDefinitions.OrderedNames, ct);
        var byMetric = latest.ToDictionary(r => r.Metric, StringComparer.Ordinal);
        var staleBefore = _time.GetUtcNow() - _options.StaleAfter;

        var metrics = MetricDefinitions.Ordered
            .Select(def => byMetric.TryGetValue(def.Metric, out var r)
                ? new CurrentMetric(def, r, r.RecordedAt < staleBefore, MetricClassifier.Classify(def.Metric, r.Value))
                : new CurrentMetric(def, null, null, null))
            .ToArray();

        DateTimeOffset? updatedAt = latest.Count == 0 ? null : latest.Max(r => r.RecordedAt);
        return new CurrentSnapshot(region, updatedAt, metrics);
    }

    public async Task<HistorySeries> GetHistoryAsync(Region region, HistoryRequest request, CancellationToken ct = default)
    {
        var to = TimePrecision.ToStorage(_time.GetUtcNow());
        var from = to - TimeSpan.FromHours(request.Hours);
        var width = BucketPlanner.ChooseWidth(request.Hours);

        var points = await _store.GetBucketsAsync(region.Id, request.Metric.Metric, from, to, width, ct);
        return new HistorySeries(region, request.Metric, request.Hours, width, from, to, points);
    }

    public async Task<IReadOnlyList<MapEntry>> GetMapAsync(CancellationToken ct = default)
    {
        var now = _time.GetUtcNow();
        var latest = await _store.GetLatestAsync(AllRegionIds, MapMetrics, ct);
        var byKey = latest.ToDictionary(r => (r.RegionId, r.Metric));

        double? ValueOf(Guid region, string metric) =>
            byKey.TryGetValue((region, metric), out var r) ? r.Value : null;

        return RegionCatalog.All
            .Select(region =>
            {
                byKey.TryGetValue((region.Id, EnviroMetrics.Aqi), out var aqi);
                var category = aqi is null ? Category.NoData : MetricClassifier.Classify(EnviroMetrics.Aqi, aqi.Value)!;

                return new MapEntry(
                    region,
                    aqi,
                    category,
                    ValueOf(region.Id, EnviroMetrics.Pm25),
                    ValueOf(region.Id, EnviroMetrics.Temperature),
                    ValueOf(region.Id, EnviroMetrics.Humidity),
                    ValueOf(region.Id, EnviroMetrics.Wind),
                    WindDirectionSimulator.For(region.Slug, now),
                    ActiveAlerts: null);
            })
            .ToArray();
    }
}
