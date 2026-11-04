using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Ingestion.Worker.Domain;

/// <summary>
/// Ghi đè giá trị cố định cho một region (cấu hình <c>Ingestion:Scenario</c>) — bản tối thiểu của
/// <c>prototype/src/scenarios.js</c>, KHÔNG jitter để kiểm chứng được tất định.
/// </summary>
public sealed class ScenarioOverride
{
    public ScenarioOverride(string regionSlug, IReadOnlyDictionary<string, double> values)
    {
        RegionSlug = regionSlug;
        Values = values;
    }

    public string RegionSlug { get; }

    public IReadOnlyDictionary<string, double> Values { get; }

    public bool AppliesTo(Region region) => string.Equals(region.Slug, RegionSlug, StringComparison.Ordinal);

    /// <summary>
    /// Thay (hoặc thêm) các metric của scenario, source <c>scenario</c>. Vẫn đúng một số đo mỗi metric.
    /// </summary>
    public IReadOnlyList<RawMeasurement> Apply(IReadOnlyList<RawMeasurement> selected) =>
        selected
            .Where(m => !Values.ContainsKey(m.Metric))
            .Concat(Values.Select(kv => new RawMeasurement(kv.Key, kv.Value, Sources.Scenario)))
            .OrderBy(m => MetricUnits.OrderOf(m.Metric))
            .ToList();
}
