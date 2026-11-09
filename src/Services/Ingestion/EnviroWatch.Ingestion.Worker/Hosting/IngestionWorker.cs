using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Ingestion.Worker.Hosting;

/// <summary>
/// Chạy một chu kỳ sau <c>Ingestion:InitialDelay</c> (mặc định ngay lập tức), sau đó mỗi <c>Ingestion:PollInterval</c>. Lỗi của một chu kỳ được
/// log và worker vẫn sống tới tick sau; chỉ thoát khi host dừng.
/// </summary>
public sealed class IngestionWorker : BackgroundService
{
    private readonly IngestionCycle _cycle;
    private readonly IngestionOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<IngestionWorker> _logger;
    private readonly IReadOnlyList<string> _adapterNames;

    public IngestionWorker(
        IngestionCycle cycle,
        IOptions<IngestionOptions> options,
        TimeProvider time,
        AdapterSet adapters,
        ILogger<IngestionWorker> logger)
    {
        _cycle = cycle;
        _options = options.Value;
        _time = time;
        _logger = logger;
        _adapterNames = adapters.Adapters.Select(a => a.Name).ToList();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Ingestion worker started: mode={Mode}, pollInterval={PollInterval}, adapters=[{Adapters}], fallback={Fallback}, waqiToken={WaqiConfigured}, maxConcurrency={MaxConcurrency}",
            _options.Mode, _options.PollInterval, string.Join(", ", _adapterNames),
            _options.Mode == IngestionMode.Live && _options.FallbackEnabled,
            _options.Waqi.HasToken ? "configured" : "not configured", // KHÔNG log giá trị token
            _options.MaxConcurrency);

        if (_options.Mode == IngestionMode.Live && _options.PollInterval < TimeSpan.FromMinutes(10))
        {
            _logger.LogWarning(
                "PollInterval {PollInterval} < 10 min in Live mode: 28 regions x 2 Open-Meteo calls may exceed the free quota (10,000 requests/day)",
                _options.PollInterval);
        }

        // Chờ TRƯỚC khi tạo timer: chu kỳ thứ hai vẫn cách chu kỳ đầu đúng PollInterval.
        if (_options.InitialDelay > TimeSpan.Zero)
        {
            _logger.LogInformation("Waiting {InitialDelay} before the first ingestion cycle", _options.InitialDelay);
            try
            {
                await Task.Delay(_options.InitialDelay, _time, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("Ingestion worker stopped during the initial delay");
                return;
            }
        }

        using var timer = new PeriodicTimer(_options.PollInterval, _time);
        try
        {
            do
            {
                try
                {
                    await _cycle.RunOnceAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Ingestion cycle failed; retrying at next tick");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // host dừng — thoát sạch
        }

        _logger.LogInformation("Ingestion worker stopped");
    }
}
