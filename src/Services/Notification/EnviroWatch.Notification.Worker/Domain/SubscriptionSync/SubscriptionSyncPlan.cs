namespace EnviroWatch.Notification.Worker.Domain.SubscriptionSync;

/// <summary>Trạng thái mới của một người dùng sau kiểm tra. <paramref name="Entries"/> rỗng = không còn nhận gì.</summary>
/// <param name="Email">Có giá trị hợp lệ khi và chỉ khi <paramref name="Entries"/> khác rỗng.</param>
public sealed record SubscriptionSyncPlan(
    Guid UserId,
    long Version,
    string? Email,
    string DisplayName,
    IReadOnlyList<SyncedSubscription> Entries);
