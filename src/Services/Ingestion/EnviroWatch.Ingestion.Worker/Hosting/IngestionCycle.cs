using System.Diagnostics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Domain;
using EnviroWatch.Ingestion.Worker.Messaging;
using Microsoft.Extensions.Logging;

namespace EnviroWatch.Ingestion.Worker.Hosting;

public sealed record CycleSummary(
    int Regions,
    int Published,
    int AdapterFailures,
    int FallbackFilled,
    int FailedRegions,
    TimeSpan Elapsed);

/// <summary>
/// Một chu kỳ poll: mọi region, song song có giới hạn. Lỗi của một region (poll hoặc publish) được
/// log và KHÔNG chặn các region khác.
/// </summary>
public sealed class IngestionCycle
{
    private readonly RegionPoller _poller;
    private readonly IMeasurementSink _sink;
    private readonly IReadOnlyList<Region> _regions;
    private readonly int _maxConcurrency;
    private readonly TimeProvider _time;
    private readonly ILogger<IngestionCycle> _logger;

    public IngestionCycle(
        RegionPoller poller,
        IMeasurementSink sink,
        IReadOnlyList<Region> regions,
        int maxConcurrency,
        TimeProvider time,
        ILogger<IngestionCycle> logger)
    {
        _poller = poller;
        _sink = sink;
        _regions = regions;
        _maxConcurrency = maxConcurrency;
        _time = time;
        _logger = logger;
    }

    public async Task<CycleSummary> RunOnceAsync(CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        int published = 0, adapterFailures = 0, fallbackFilled = 0, failedRegions = 0;

        if (_poller.Scenario is { } scenario)
        {
            _logger.LogWarning("SCENARIO OVERRIDE ACTIVE for region {Region}: {Values}", scenario.RegionSlug,
                string.Join(", ", scenario.Values.Select(kv => $"{kv.Key}={kv.Value}")));
        }

        var options = new ParallelOptions { MaxDegreeOfParallelism = _maxConcurrency, CancellationToken = ct };
        await Parallel.ForEachAsync(_regions, options, async (region, token) =>
        {
            try
            {
                var now = _time.GetUtcNow();
                var result = await _poller.PollAsync(region, now, token).ConfigureAwait(false);

                foreach (var s in result.Statuses.Where(s => !s.Ok))
                {
                    _logger.LogWarning("Adapter {Adapter} failed for {Region}: {Error}", s.Adapter, region.Slug, s.Error);
                }

                foreach (var r in result.Rejected)
                {
                    var (min, max) = MetricRanges.Of(r.Metric);
                    _logger.LogWarning(
                        "Out-of-range value dropped for {Region}: metric {Metric}, source {Source}, value {Value} (valid {Min}..{Max})",
                        region.Slug, r.Metric, r.Source, r.Value, min, max);
                }

                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug("Polled {Region}: {Selected} | {Statuses}", region.Slug,
                        string.Join(", ", result.Selected.Select(m => $"{m.Metric}={m.Value}({m.Source})")),
                        string.Join(", ", result.Statuses.Select(s =>
                            $"{s.Adapter}:{(s.Ok ? "ok" : "FAIL")}/{s.Count}/{s.Elapsed.TotalMilliseconds:0}ms")));
                }

                await _sink.PublishAsync(region, result.Selected, now, token).ConfigureAwait(false);

                Interlocked.Add(ref published, result.Selected.Count);
                Interlocked.Add(ref adapterFailures, result.AdapterFailures);
                Interlocked.Add(ref fallbackFilled, result.FallbackFilled);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref failedRegions);
                _logger.LogError(ex, "Ingestion failed for region {Region}; other regions continue", region.Slug);
            }
        }).ConfigureAwait(false);

        var summary = new CycleSummary(_regions.Count, published, adapterFailures, fallbackFilled, failedRegions, sw.Elapsed);
        _logger.LogInformation(
            "Ingestion cycle done: {Regions} regions, {Published} MeasurementRecorded published, {AdapterFailures} adapter failures, {FallbackFilled} fallback-filled, {FailedRegions} failed regions, {ElapsedMs:0} ms",
            summary.Regions, summary.Published, summary.AdapterFailures, summary.FallbackFilled, summary.FailedRegions,
            summary.Elapsed.TotalMilliseconds);
        return summary;
    }
}
