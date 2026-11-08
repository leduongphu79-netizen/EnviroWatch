using EnviroWatch.Identity.Api.Domain.SubscriptionSync;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Hosting;

/// <summary>
/// Vòng lặp nền của publisher (design §2.1). API không bao giờ chạm tới bus, nên RabbitMQ sập chỉ làm vòng lặp này lùi lại.
/// </summary>
public sealed class SubscriptionSnapshotPublisherService : BackgroundService
{
    private static readonly TimeSpan WarningInterval = TimeSpan.FromMinutes(1);

    private readonly SnapshotPublishRunner _runner;
    private readonly ISnapshotOutbox _outbox;
    private readonly SubscriptionSyncOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<SubscriptionSnapshotPublisherService> _log;

    private DateTimeOffset _lastWarningAt = DateTimeOffset.MinValue;

    public SubscriptionSnapshotPublisherService(
        SnapshotPublishRunner runner, ISnapshotOutbox outbox, IOptions<IdentityServiceOptions> options,
        TimeProvider time, ILogger<SubscriptionSnapshotPublisherService> log)
    {
        _runner = runner;
        _outbox = outbox;
        _options = options.Value.SubscriptionSync;
        _time = time;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _log.LogWarning("Subscription snapshot publisher is disabled (Identity:SubscriptionSync:Enabled=false)");
            return;
        }

        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            string? failure;
            try
            {
                var result = await _runner.RunOnceAsync(stoppingToken);
                failure = result.FailureType;
                if (result.Published > 0)
                {
                    _log.LogInformation("Published {Count} subscription snapshot(s)", result.Published);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failure = ex.GetType().Name; // Postgres chập chờn: chỉ tên kiểu (message có thể nêu host DB)
            }

            failures = failure is null ? 0 : failures + 1;
            if (failure is not null)
            {
                await WarnAsync(failure, failures, stoppingToken);
            }

            try
            {
                await Task.Delay(PublishBackoff.Next(failures, _options.PollInterval, _options.MaxBackoff), _time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task WarnAsync(string failure, int failures, CancellationToken ct)
    {
        // Sập nhiều giờ không được làm ngập log: tối đa một dòng mỗi phút.
        var now = _time.GetUtcNow();
        if (now - _lastWarningAt < WarningInterval)
        {
            return;
        }

        _lastWarningAt = now;
        long? pending = null;
        try
        {
            pending = await _outbox.CountPendingAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogDebug("Could not count pending snapshots ({ExceptionType})", ex.GetType().Name);
        }

        _log.LogWarning(
            "Publishing subscription snapshots failed ({ExceptionType}), {Failures} consecutive failure(s), {Pending} user(s) waiting; will retry",
            failure, failures, pending);
    }
}
