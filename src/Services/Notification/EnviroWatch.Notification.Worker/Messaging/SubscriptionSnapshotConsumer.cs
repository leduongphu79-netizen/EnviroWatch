using EnviroWatch.Contracts.Events;
using EnviroWatch.Notification.Worker.Domain.SubscriptionSync;
using MassTransit;

namespace EnviroWatch.Notification.Worker.Messaging;

/// <summary>Vỏ mỏng: dữ liệu rác thì log và bỏ (retry không sửa được nội dung), còn lại giao cho store. Chỉ log định danh và số đếm, không có email.</summary>
public sealed class SubscriptionSnapshotConsumer : IConsumer<UserSubscriptionsSnapshot>
{
    private readonly ISubscriptionSyncStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger<SubscriptionSnapshotConsumer> _log;

    public SubscriptionSnapshotConsumer(ISubscriptionSyncStore store, TimeProvider time, ILogger<SubscriptionSnapshotConsumer> log)
    {
        _store = store;
        _time = time;
        _log = log;
    }

    public async Task Consume(ConsumeContext<UserSubscriptionsSnapshot> context)
    {
        var message = context.Message;
        var validation = SnapshotValidator.Validate(message);

        foreach (var reason in validation.Dropped)
        {
            _log.LogWarning(
                "Dropping part of subscription snapshot for user {UserId} version {Version} (message {MessageId}): {Reason}",
                message.UserId, message.Version, context.MessageId, reason);
        }

        if (validation.Plan is null)
        {
            _log.LogWarning(
                "Dropping invalid subscription snapshot for user {UserId} version {Version} (message {MessageId}): {Reason}",
                message.UserId, message.Version, context.MessageId, validation.RejectReason);
            return;
        }

        var outcome = await _store.ApplyAsync(validation.Plan, _time.GetUtcNow(), context.CancellationToken);
        if (!outcome.Applied)
        {
            _log.LogDebug("Ignoring duplicate or older subscription snapshot for user {UserId} version {Version}", message.UserId, message.Version);
            return;
        }

        _log.LogInformation(
            "Applied subscription snapshot for user {UserId} version {Version}: {Entries} active, {Retired} retired, {Cancelled} open deliveries cancelled",
            message.UserId, message.Version, validation.Plan.Entries.Count, outcome.Retired, outcome.CancelledDeliveries);
    }
}
