namespace EnviroWatch.Identity.Api.Domain.SubscriptionSync;

/// <summary>
/// Outbox theo trạng thái (docs/subscription-sync-design.md §2): "việc cần gửi" chính là <c>users.published_version &lt; version</c>;
/// <c>version</c> đã tăng trong cùng giao dịch với mọi thay đổi nên không thay đổi nào bị bỏ sót.
/// </summary>
public interface ISnapshotOutbox
{
    /// <summary>
    /// Người dùng đang chờ gửi, sắp theo Id, kèm subscription. BẮT BUỘC đọc trong một ảnh dữ liệu: subscription mới đi kèm
    /// <c>Version</c> cũ thì vô hại, nhưng subscription cũ đi kèm <c>Version</c> mới sẽ khiến Notification bỏ qua bản đúng.
    /// </summary>
    Task<IReadOnlyList<PendingUser>> ReadPendingAsync(int limit, CancellationToken ct);

    /// <summary>Đánh dấu đã phát tới <paramref name="version"/>. Không bao giờ kéo lùi.</summary>
    Task MarkPublishedAsync(Guid userId, long version, CancellationToken ct);

    Task<long> CountPendingAsync(CancellationToken ct);
}
