using System.Globalization;
using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Adapters;
using EnviroWatch.Ingestion.Worker.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Ingestion.Worker.Hosting;

/// <summary>
/// <c>--smoke &lt;slug&gt;</c>: gọi các adapter Live MỘT lần cho một region và in kết quả.
/// KHÔNG kết nối RabbitMQ, KHÔNG publish. Không in token (message lỗi đã được che).
/// </summary>
public static class SmokeRunner
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Expected =
        new Dictionary<string, IReadOnlyList<string>>
        {
            [Sources.OpenMeteo] = OpenMeteoAdapter.WeatherFields.Concat(OpenMeteoAdapter.AirFields).Select(f => f.Metric).ToList(),
            [Sources.Waqi] = [EnviroMetrics.Aqi, EnviroMetrics.Temperature, EnviroMetrics.Humidity, EnviroMetrics.Wind],
            [Sources.SimulatedNoise] = [EnviroMetrics.Noise],
        };

    public static async Task<int> RunAsync(IServiceProvider services, string slug, TextWriter output, CancellationToken ct)
    {
        var region = RegionCatalog.FindBySlug(slug);
        if (region is null)
        {
            await output.WriteLineAsync($"Unknown region slug '{slug}'. Known: {string.Join(", ", RegionCatalog.All.Select(r => r.Slug))}");
            return 2;
        }

        var options = services.GetRequiredService<IOptions<IngestionOptions>>().Value; // chạy validator
        var adapters = services.GetRequiredService<AdapterSet>().Adapters;
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();

        await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"== SMOKE {region.Slug} ({region.Name}, {region.Latitude}, {region.Longitude}) at {now:O} — no RabbitMQ, nothing published"));
        await output.WriteLineAsync($"   adapters: {string.Join(", ", adapters.Select(a => a.Name))}; WAQI token: {(options.Waqi.HasToken ? "configured" : "NOT configured — WAQI skipped")}");

        var openMeteoOk = false;
        foreach (var adapter in adapters)
        {
            await output.WriteLineAsync();
            await output.WriteLineAsync($"-- {adapter.Name}");
            try
            {
                var ms = await adapter.FetchAsync(region, now, ct);
                foreach (var m in ms)
                {
                    await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                        $"   {m.Metric,-12} {m.Value,10} {MetricUnits.Of(m.Metric)}"));
                }

                if (Expected.TryGetValue(adapter.Name, out var expected))
                {
                    var missing = expected.Where(e => ms.All(m => m.Metric != e)).ToList();
                    await output.WriteLineAsync(missing.Count == 0
                        ? $"   => {ms.Count}/{expected.Count} expected metrics, none missing"
                        : $"   => {ms.Count}/{expected.Count} expected metrics, MISSING: {string.Join(", ", missing)}");
                }

                openMeteoOk |= adapter.Name == Sources.OpenMeteo && ms.Count > 0;
            }
            catch (Exception ex)
            {
                await output.WriteLineAsync($"   FAILED: {ex.Message}");
            }
        }

        var poller = services.GetRequiredService<RegionPoller>();
        var result = await poller.PollAsync(region, now, ct);

        foreach (var r in result.Rejected)
        {
            var (min, max) = MetricRanges.Of(r.Metric);
            await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                $"   OUT-OF-RANGE dropped: {r.Metric}={r.Value} from {r.Source} (valid {min}..{max})"));
        }

        await output.WriteLineAsync();
        await output.WriteLineAsync($"-- selected (what would be published: {result.Selected.Count} MeasurementRecorded)");
        foreach (var m in result.Selected)
        {
            await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                $"   {m.Metric,-12} {m.Value,10} {MetricUnits.Of(m.Metric),-6} source={m.Source}"));
        }

        return openMeteoOk ? 0 : 1;
    }
}
