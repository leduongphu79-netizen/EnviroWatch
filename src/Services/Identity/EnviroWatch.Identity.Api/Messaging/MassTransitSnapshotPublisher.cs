using EnviroWatch.Contracts.Events;
using EnviroWatch.Identity.Api.Domain.SubscriptionSync;
using MassTransit;

namespace EnviroWatch.Identity.Api.Messaging;

/// <summary>
/// Publish qua <see cref="IBus"/> (singleton; <c>IPublishEndpoint</c> là scoped) với cờ Mandatory: RabbitMQ VỨT BỎ âm thầm message vào
/// exchange chưa có binding mà vẫn xác nhận thành công, nên không có cờ này thì snapshot gửi trước khi Notification kịp tạo queue sẽ
/// bị đánh dấu "đã phát" mà không ai nhận (design §2.2).
/// </summary>
public sealed class MassTransitSnapshotPublisher : ISnapshotPublisher
{
    private readonly IBus _bus;

    public MassTransitSnapshotPublisher(IBus bus)
    {
        _bus = bus;
    }

    public Task PublishAsync(UserSubscriptionsSnapshot snapshot, CancellationToken ct) =>
        _bus.Publish(snapshot, context =>
        {
            // Payload này chỉ có trên transport RabbitMQ; bus in-memory của test không có khái niệm route thất bại.
            if (context.TryGetPayload<RabbitMqSendContext>(out var rabbit))
            {
                rabbit.Mandatory = true;
            }
        }, ct);
}
