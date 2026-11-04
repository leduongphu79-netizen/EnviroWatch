using System.Diagnostics;
using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Domain.Simulation;

namespace EnviroWatch.Ingestion.Worker.Domain;

/// <summary>
/// Lõi thuần của Ingestion — port <c>Ingestor.pollRegion</c> của prototype (bỏ phần store/evaluate):
/// gọi mọi adapter, cô lập lỗi từng adapter, chọn một nguồn mỗi metric, lấp chỗ thiếu bằng simulator,
/// rồi áp scenario. Không biết gì về HTTP hay RabbitMQ.
/// </summary>
public sealed class RegionPoller
{
    public const string FallbackStatusName = "fallback";
    public const string ScenarioStatusName = "scenario";

    private readonly IReadOnlyList<IDataSourceAdapter> _adapters;
    private readonly bool _fallbackEnabled;
    private readonly ScenarioOverride? _scenario;

    public RegionPoller(IReadOnlyList<IDataSourceAdapter> adapters, bool fallbackEnabled, ScenarioOverride? scenario)
    {
        _adapters = adapters;
        _fallbackEnabled = fallbackEnabled;
        _scenario = scenario;
    }

    public IReadOnlyList<IDataSourceAdapter> Adapters => _adapters;

    public bool FallbackEnabled => _fallbackEnabled;

    public ScenarioOverride? Scenario => _scenario;

    public async Task<PollResult> PollAsync(Region region, DateTimeOffset now, CancellationToken ct)
    {
        var statuses = new List<AdapterStatus>();
        var collected = new List<RawMeasurement>();
        var rejected = new List<RawMeasurement>();

        foreach (var adapter in _adapters)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var ms = await adapter.FetchAsync(region, now, ct).ConfigureAwait(false);
                var known = ms.Where(m => EnviroMetrics.All.Contains(m.Metric)).ToList();

                // Khoảng hợp lệ áp cho MỌI nguồn, TRƯỚC khi chọn nguồn ưu tiên: số phi lý bị bỏ như thể
                // nguồn không có metric đó, để nguồn kế tiếp / fallback thay thế.
                var valid = known.Where(m => MetricRanges.IsValid(m.Metric, m.Value)).ToList();
                rejected.AddRange(known.Where(m => !MetricRanges.IsValid(m.Metric, m.Value)));

                collected.AddRange(valid);
                statuses.Add(new AdapterStatus(adapter.Name, true, sw.Elapsed, valid.Count));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // host đang dừng — không nuốt
            }
            catch (Exception ex)
            {
                // Một nguồn hỏng KHÔNG được chặn các nguồn khác (yêu cầu resilience).
                statuses.Add(new AdapterStatus(adapter.Name, false, sw.Elapsed, 0, ex.Message));
            }
        }

        var selected = SourcePriority.PickOnePerMetric(collected);

        if (_fallbackEnabled)
        {
            var have = selected.Select(m => m.Metric).ToHashSet(StringComparer.Ordinal);
            var missing = MetricUnits.Ordered.Where(m => !have.Contains(m)).ToList();
            if (missing.Count > 0)
            {
                var fb = EnvironmentSimulator.Generate(region, now, Sources.SimulatedFallback)
                    .Where(m => missing.Contains(m.Metric));
                selected = SourcePriority.PickOnePerMetric(selected.Concat(fb));
                statuses.Add(new AdapterStatus(FallbackStatusName, true, TimeSpan.Zero, missing.Count, Metrics: missing));
            }
        }

        if (_scenario is not null && _scenario.AppliesTo(region))
        {
            selected = _scenario.Apply(selected);
            statuses.Add(new AdapterStatus(ScenarioStatusName, true, TimeSpan.Zero, _scenario.Values.Count,
                Metrics: _scenario.Values.Keys.ToList()));
        }

        return new PollResult(selected, statuses, rejected);
    }
}
