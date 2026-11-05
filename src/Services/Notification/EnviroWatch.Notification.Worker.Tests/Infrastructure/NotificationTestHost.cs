using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Domain.InMemory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Notification.Worker.Tests.Infrastructure;

/// <summary>Dựng lõi xử lý (service + dispatcher + sweeper) trên store/sender giả hoặc store thật.</summary>
public sealed class NotificationTestHost
{
    public NotificationTestHost(
        IEnumerable<Subscription>? subscriptions = null,
        INotificationStore? store = null,
        ISubscriptionSource? source = null,
        Action<NotificationOptions>? configure = null,
        ILoggerFactory? loggers = null)
    {
        Options = new NotificationOptions();
        configure?.Invoke(Options);

        Store = store ?? new InMemoryNotificationStore();
        Source = source ?? new InMemorySubscriptionSource(subscriptions ?? TestData.All);
        Loggers = loggers ?? NullLoggerFactory.Instance;

        var options = Microsoft.Extensions.Options.Options.Create(Options);
        Dispatcher = new DeliveryDispatcher(Store, Sender, Time, options, Loggers.CreateLogger<DeliveryDispatcher>());
        Service = new AlertNotificationService(Source, Store, Dispatcher, Time, options, Loggers.CreateLogger<AlertNotificationService>());
        Sweeper = new RetrySweepRunner(Store, Dispatcher, Time, options, Loggers.CreateLogger<RetrySweepRunner>());
    }

    public NotificationOptions Options { get; }

    public INotificationStore Store { get; }

    public InMemoryNotificationStore Memory => (InMemoryNotificationStore)Store;

    public ISubscriptionSource Source { get; }

    public ILoggerFactory Loggers { get; }

    public RecordingEmailSender Sender { get; } = new();

    public ManualTimeProvider Time { get; } = new(TestData.Now);

    public DeliveryDispatcher Dispatcher { get; }

    public AlertNotificationService Service { get; }

    public RetrySweepRunner Sweeper { get; }

    /// <summary>Gọi service; nuốt <see cref="NotificationDeliveryException"/> (như MassTransit sẽ retry) và trả về outcome.</summary>
    public async Task<NotificationOutcome> HandleAsync(AlertNotice notice, Guid? messageId = null)
    {
        try
        {
            return await Service.HandleAsync(notice, messageId ?? Guid.NewGuid(), CancellationToken.None);
        }
        catch (NotificationDeliveryException ex)
        {
            return ex.Outcome;
        }
    }
}
