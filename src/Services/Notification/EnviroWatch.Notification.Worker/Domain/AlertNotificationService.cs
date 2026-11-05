using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Lõi xử lý một sự kiện cảnh báo (docs §3.2). Không biết gì về RabbitMQ, EF Core hay SMTP — chỉ dùng interface.
/// </summary>
public sealed class AlertNotificationService
{
    private readonly ISubscriptionSource _subscriptions;
    private readonly INotificationStore _store;
    private readonly DeliveryDispatcher _dispatcher;
    private readonly TimeProvider _time;
    private readonly NotificationOptions _options;
    private readonly ILogger<AlertNotificationService> _log;

    public AlertNotificationService(
        ISubscriptionSource subscriptions,
        INotificationStore store,
        DeliveryDispatcher dispatcher,
        TimeProvider time,
        IOptions<NotificationOptions> options,
        ILogger<AlertNotificationService> log)
    {
        _subscriptions = subscriptions;
        _store = store;
        _dispatcher = dispatcher;
        _time = time;
        _options = options.Value;
        _log = log;
    }

    /// <exception cref="NotificationDeliveryException">Còn delivery lỗi tạm thời — để MassTransit retry.</exception>
    public async Task<NotificationOutcome> HandleAsync(AlertNotice notice, Guid? sourceMessageId, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var all = await _subscriptions.GetEnabledForRegionAsync(notice.Key.RegionId, ct);
        var recipients = RecipientSelector.Select(notice, all);

        var inserted = 0;
        if (recipients.Count > 0)
        {
            var cooldown = _options.EmailCooldown;
            var lastSent = cooldown > TimeSpan.Zero
                ? await _store.GetLastEmailSentAsync(
                    recipients.Select(r => r.Id).ToArray(), notice.Key.RuleId, notice.Key.RegionId, now - cooldown, ct)
                : new Dictionary<Guid, DateTimeOffset>();

            var plan = NotificationPlanner.Plan(notice, recipients, lastSent, cooldown, Guid.NewGuid);
            inserted = await _store.InsertPlannedAsync(notice, plan, sourceMessageId, now, ct);
        }

        // Claim cả khi recipients rỗng: delivery cũ của đợt này (nếu có) vẫn phải được hoàn tất.
        var claimed = await _store.ClaimForAlertAsync(notice.Key, _options.ToClaimPolicy(), now, ct);
        var dispatch = await _dispatcher.DispatchAsync(claimed, ct);
        var deliveries = await _store.GetDeliveriesForAlertAsync(notice.Key, ct);
        var outcome = new NotificationOutcome(recipients.Count, inserted, dispatch, deliveries);

        _log.LogInformation(
            "{Kind} alert {RuleCode} ({Severity}) {Region} since {Since:O}: {Recipients} recipient(s), {New} new — " +
            "{Sent} sent now, {Failed} failed, {Rejected} rejected, {Suppressed} suppressed, {AlreadySent} sent in total",
            notice.KindValue,
            notice.RuleCode,
            notice.Severity,
            notice.Region.Slug,
            notice.Key.Since,
            recipients.Count,
            inserted,
            dispatch.Sent,
            dispatch.Failed,
            dispatch.Rejected,
            outcome.CountByStatus(DeliveryStatus.Suppressed),
            outcome.CountByStatus(DeliveryStatus.Sent));

        if (notice.Rule is null)
        {
            _log.LogWarning(
                "RuleId {RuleId} is not in AlertRuleDisplay — sent with generic name '{Name}'. Update the table copied from Alert.",
                notice.Key.RuleId, AlertRuleDisplay.UnknownRuleName);
        }

        if (dispatch.Failed > 0)
        {
            throw new NotificationDeliveryException(
                $"{dispatch.Failed} email delivery(ies) failed for alert {notice.RuleCode} in {notice.Region.Slug}; message will be retried.",
                outcome);
        }

        return outcome;
    }
}
