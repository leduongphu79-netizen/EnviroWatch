using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Adapters;
using EnviroWatch.Ingestion.Worker.Domain;
using EnviroWatch.Ingestion.Worker.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Ingestion.Worker.Hosting;

/// <summary>Danh sách adapter đã dựng theo Mode (thứ tự = thứ tự gọi).</summary>
public sealed record AdapterSet(IReadOnlyList<IDataSourceAdapter> Adapters);

public static class IngestionServiceCollectionExtensions
{
    /// <summary>
    /// Đăng ký lõi Ingestion (options, HttpClient, adapter, poller, cycle). KHÔNG đăng ký MassTransit
    /// và KHÔNG đăng ký hosted service — Program / smoke / test tự quyết.
    /// </summary>
    public static IServiceCollection AddIngestionCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<IngestionOptions>()
            .Bind(configuration.GetSection(IngestionOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<IngestionOptions>, IngestionOptionsValidator>();
        services.TryAddSingleton(TimeProvider.System);

        var httpTimeout = configuration.GetSection(IngestionOptions.SectionName)
            .GetValue(nameof(IngestionOptions.HttpTimeout), new IngestionOptions().HttpTimeout);
        if (httpTimeout <= TimeSpan.Zero)
        {
            httpTimeout = new IngestionOptions().HttpTimeout; // validator sẽ báo lỗi cấu hình
        }

        services.AddHttpClient(OpenMeteoAdapter.HttpClientName, c => c.Timeout = httpTimeout);

        // Token WAQI nằm trên query string → client này KHÔNG có logger nào của IHttpClientFactory,
        // nên URL (kèm token) không bao giờ được log, bất kể cấu hình log level.
        services.AddHttpClient(WaqiAdapter.HttpClientName, c => c.Timeout = httpTimeout)
            .RemoveAllLoggers();

        services.AddSingleton(sp => new AdapterSet(BuildAdapters(sp, sp.GetRequiredService<IOptions<IngestionOptions>>().Value)));

        services.AddSingleton(sp =>
        {
            var o = sp.GetRequiredService<IOptions<IngestionOptions>>().Value;
            return new RegionPoller(
                sp.GetRequiredService<AdapterSet>().Adapters,
                fallbackEnabled: o.Mode == IngestionMode.Live && o.FallbackEnabled,
                scenario: o.BuildScenario());
        });

        services.AddSingleton(sp => new IngestionCycle(
            sp.GetRequiredService<RegionPoller>(),
            sp.GetRequiredService<IMeasurementSink>(),
            RegionCatalog.All,
            sp.GetRequiredService<IOptions<IngestionOptions>>().Value.MaxConcurrency,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<IngestionCycle>>()));

        return services;
    }

    /// <summary>Thêm sink MassTransit + BackgroundService (dùng trong Program; MassTransit đăng ký riêng).</summary>
    public static IServiceCollection AddIngestionWorker(this IServiceCollection services)
    {
        services.TryAddSingleton<IMeasurementSink, MassTransitMeasurementSink>();
        services.AddHostedService<IngestionWorker>();
        return services;
    }

    /// <summary>Simulated: [simulated]. Live: [open-meteo, waqi (nếu có token), simulated-noise].</summary>
    public static IReadOnlyList<IDataSourceAdapter> BuildAdapters(IServiceProvider sp, IngestionOptions o)
    {
        if (o.Mode == IngestionMode.Simulated)
        {
            return [new SimulatedAdapter(Sources.Simulated)];
        }

        var http = sp.GetRequiredService<IHttpClientFactory>();
        var adapters = new List<IDataSourceAdapter>
        {
            new OpenMeteoAdapter(http, o.OpenMeteo, sp.GetService<ILogger<OpenMeteoAdapter>>()),
        };

        if (o.Waqi.HasToken)
        {
            adapters.Add(new WaqiAdapter(http, o.Waqi, sp.GetService<ILogger<WaqiAdapter>>()));
        }

        adapters.Add(new SimulatedAdapter(Sources.SimulatedNoise, new HashSet<string>(StringComparer.Ordinal) { EnviroMetrics.Noise }));
        return adapters;
    }
}
