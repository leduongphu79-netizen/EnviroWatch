using EnviroWatch.Contracts.Events;
using EnviroWatch.Notification.Worker.Domain;
using MassTransit;

namespace EnviroWatch.Notification.Worker.Messaging;

/// <summary>Vỏ mỏng cho <see cref="CompositeAlertTriggered"/>, giống <see cref="AlertTriggeredConsumer"/>.</summary>
public sealed class CompositeAlertTriggeredConsumer : IConsumer<CompositeAlertTriggered>
{
    private readonly AlertNotificationService _service;
    private readonly TimeProvider _time;
    private readonly ILogger<CompositeAlertTriggeredConsumer> _log;

    public CompositeAlertTriggeredConsumer(
        AlertNotificationService service, TimeProvider time, ILogger<CompositeAlertTriggeredConsumer> log)
    {
        _service = service;
        _time = time;
        _log = log;
    }

    public async Task Consume(ConsumeContext<CompositeAlertTriggered> context)
    {
        var result = AlertNoticeFactory.From(context.Message, _time.GetUtcNow());
        if (!result.IsValid)
        {
            _log.LogWarning(
                "Dropping invalid CompositeAlertTriggered (message {MessageId}): {Reason}",
                context.MessageId, result.RejectReason);
            return;
        }

        await _service.HandleAsync(result.Notice!, context.MessageId, context.CancellationToken);
    }
}
