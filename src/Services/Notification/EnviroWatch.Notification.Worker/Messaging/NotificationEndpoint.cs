using EnviroWatch.Contracts.Events;
using EnviroWatch.Notification.Worker.Domain;
using MassTransit;
using Npgsql;

namespace EnviroWatch.Notification.Worker.Messaging;

/// <summary>
/// Cấu hình receive endpoint <c>notification-alerts</c> (một queue cho cả hai event, error queue
/// <c>notification-alerts_error</c>) — docs/notification-service-design.md §6.1.
/// </summary>
public static class NotificationEndpoint
{
    public const string QueueName = "notification-alerts";

    /// <summary>5 lần retry, tổng ≈ 3 phút 50 giây; sau đó message vào <c>_error</c>, sweeper lo phần còn lại.</summary>
    public static readonly TimeSpan[] RetryIntervals =
    {
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(60),
        TimeSpan.FromSeconds(120),
    };

    public static void Configure(IReceiveEndpointConfigurator e, IRegistrationContext ctx, TimeSpan[]? retryIntervals = null)
    {
        e.ConcurrentMessageLimit = 4;

        e.UseMessageRetry(r =>
        {
            r.Intervals(retryIntervals ?? RetryIntervals);
            r.Handle<NotificationDeliveryException>();
            r.Handle<NpgsqlException>();
            r.Handle<TimeoutException>();
        });

        // Cùng một vùng xử lý tuần tự (cả hai loại event dùng chung partitioner): hai bản sao của một đợt
        // cảnh báo không chạy song song, và truy vấn cooldown không bị race.
        var partitioner = e.CreatePartitioner(4);

        e.ConfigureConsumer<AlertTriggeredConsumer>(ctx, c =>
            c.Message<AlertTriggered>(m => m.UsePartitioner(partitioner, p => p.Message.RegionId)));

        e.ConfigureConsumer<CompositeAlertTriggeredConsumer>(ctx, c =>
            c.Message<CompositeAlertTriggered>(m => m.UsePartitioner(partitioner, p => p.Message.RegionId)));
    }
}
