using EnviroWatch.Contracts.Events;
using EnviroWatch.Notification.Worker.Domain;
using MassTransit;

namespace EnviroWatch.Notification.Worker.Messaging;

/// <summary>Vỏ mỏng: kiểm tra event, dữ liệu rác thì log và bỏ (không retry), còn lại giao cho lõi.</summary>
public sealed class AlertTriggeredConsumer : IConsumer<AlertTriggered>
{
    private readonly AlertNotificationService _service;
    private readonly TimeProvider _time;
    private readonly ILogger<AlertTriggeredConsumer> _log;

    public AlertTriggeredConsumer(AlertNotificationService service, TimeProvider time, ILogger<AlertTriggeredConsumer> log)
    {
        _service = service;
        _time = time;
        _log = log;
    }

    public async Task Consume(ConsumeContext<AlertTriggered> context)
    {
        var result = AlertNoticeFactory.From(context.Message, _time.GetUtcNow());
        if (!result.IsValid)
        {
            _log.LogWarning(
                "Dropping invalid AlertTriggered (message {MessageId}): {Reason}",
                context.MessageId, result.RejectReason);
            return;
        }

        await _service.HandleAsync(result.Notice!, context.MessageId, context.CancellationToken);
    }
}
