namespace EnviroWatch.Notification.Worker.Domain.SubscriptionSync;

/// <summary>Một mục đã qua kiểm tra, sẵn sàng ghi vào <c>subscriptions</c>.</summary>
/// <param name="RuleIds"><c>null</c> = mọi luật; ngược lại luôn có ít nhất một luật đã biết (không bao giờ rỗng).</param>
public sealed record SyncedSubscription(Guid RegionId, string MinSeverity, IReadOnlyList<Guid>? RuleIds);
