using EnviroWatch.Notification.Worker.Domain;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Notification.Worker.Hosting;

/// <summary>
/// Chạy <see cref="RetrySweepRunner"/> mỗi <c>Notification:RetrySweep:Interval</c>. Lỗi một lượt chỉ được
/// log — worker không chết; lượt sau thử lại.
/// </summary>
public sealed class RetrySweeperService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly NotificationOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<RetrySweeperService> _log;

    public RetrySweeperService(
        IServiceScopeFactory scopes, IOptions<NotificationOptions> options, TimeProvider time, ILogger<RetrySweeperService> log)
    {
        _scopes = scopes;
        _options = options.Value;
        _time = time;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.RetrySweep.Enabled)
        {
            _log.LogInformation("Retry sweeper disabled");
            return;
        }

        _log.LogInformation("Retry sweeper every {Interval}", _options.RetrySweep.Interval);
        using var timer = new PeriodicTimer(_options.RetrySweep.Interval, _time);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var runner = scope.ServiceProvider.GetRequiredService<RetrySweepRunner>();
                await runner.RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log.LogError("Retry sweep failed: {Error}", DeliveryDispatcher.Describe(ex));
            }
        }
    }
}
