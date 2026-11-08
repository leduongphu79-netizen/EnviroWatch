using EnviroWatch.Contracts.Events;
using MassTransit;
using Npgsql;

namespace EnviroWatch.Notification.Worker.Messaging;

/// <summary>
/// Queue riêng <c>notification-user-subscriptions</c> (docs/subscription-sync-design.md §3.1): republish hàng loạt không được làm chậm queue cảnh
/// báo, retry khác nhau, và <c>_error</c> tách bạch vì chứa email.
/// </summary>
public static class SubscriptionSyncEndpoint
{
    public const string QueueName = "notification-user-subscriptions";

    /// <summary>5 lần, tổng gần 2 phút. Hết lượt thì message vào <c>_error</c>; phục hồi bằng CLI <c>--republish-subscriptions</c> của Identity.</summary>
    public static readonly TimeSpan[] RetryIntervals =
    {
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(60),
    };

    public static void Configure(IReceiveEndpointConfigurator e, IRegistrationContext ctx, TimeSpan[]? retryIntervals = null)
    {
        e.ConcurrentMessageLimit = 4;

        e.UseMessageRetry(r =>
        {
            r.Intervals(retryIntervals ?? RetryIntervals);
            r.Handle<NpgsqlException>();
            r.Handle<TimeoutException>();
        });

        // Khóa ở cổng Version đã đủ đúng; partition chỉ để các snapshot của một người không chờ khóa của nhau.
        var partitioner = e.CreatePartitioner(4);
        e.ConfigureConsumer<SubscriptionSnapshotConsumer>(ctx, c =>
            c.Message<UserSubscriptionsSnapshot>(m => m.UsePartitioner(partitioner, p => p.Message.UserId)));
    }
}
