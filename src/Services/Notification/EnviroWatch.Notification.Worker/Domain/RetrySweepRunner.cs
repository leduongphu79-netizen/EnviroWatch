using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Một lượt quét phục hồi (docs §6.3): bỏ cuộc các delivery hết lượt / quá cũ, rồi claim nguyên tử
/// (SKIP LOCKED) và gửi lại các delivery pending/failed đã nằm yên ≥ <c>RetrySweep:Interval</c>.
/// Claim dùng chung <see cref="ClaimPolicy"/> với consumer, nên hai đường không bao giờ gửi trùng.
/// Lỗi vĩnh viễn (<c>rejected</c>) không bao giờ được claim lại.
/// </summary>
public sealed class RetrySweepRunner
{
    private readonly INotificationStore _store;
    private readonly DeliveryDispatcher _dispatcher;
    private readonly TimeProvider _time;
    private readonly NotificationOptions _options;
    private readonly ILogger<RetrySweepRunner> _log;

    public RetrySweepRunner(
        INotificationStore store,
        DeliveryDispatcher dispatcher,
        TimeProvider time,
        IOptions<NotificationOptions> options,
        ILogger<RetrySweepRunner> log)
    {
        _store = store;
        _dispatcher = dispatcher;
        _time = time;
        _options = options.Value;
        _log = log;
    }

    public async Task<SweepResult> RunOnceAsync(CancellationToken ct)
    {
        var policy = _options.ToClaimPolicy();
        var now = _time.GetUtcNow();

        var abandoned = await _store.AbandonExhaustedAsync(policy, now, ct);
        var claimed = await _store.ClaimDueForRetryAsync(policy, _options.RetrySweep.Interval, _options.RetrySweep.BatchSize, now, ct);
        var dispatch = claimed.Count > 0 ? await _dispatcher.DispatchAsync(claimed, ct) : DispatchResult.Empty;

        if (abandoned > 0 || claimed.Count > 0)
        {
            _log.LogInformation(
                "Retry sweep: {Claimed} claimed — {Sent} sent, {Failed} failed, {Rejected} rejected; {Abandoned} abandoned",
                claimed.Count, dispatch.Sent, dispatch.Failed, dispatch.Rejected, abandoned + dispatch.Abandoned);
        }

        return new SweepResult(abandoned, claimed.Count, dispatch);
    }
}
