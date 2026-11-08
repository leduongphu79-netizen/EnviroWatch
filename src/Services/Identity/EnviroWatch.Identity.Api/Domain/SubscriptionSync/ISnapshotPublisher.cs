using EnviroWatch.Contracts.Events;

namespace EnviroWatch.Identity.Api.Domain.SubscriptionSync;

public interface ISnapshotPublisher
{
    /// <summary>
    /// Chỉ hoàn tất khi broker đã xác nhận VÀ message đã được route vào ít nhất một queue. Ném exception nếu không,
    /// và khi đó người gọi KHÔNG được đánh dấu đã phát (design §2.2).
    /// </summary>
    Task PublishAsync(UserSubscriptionsSnapshot snapshot, CancellationToken ct);
}
