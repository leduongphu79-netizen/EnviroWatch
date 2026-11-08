namespace EnviroWatch.Identity.Api.Domain.SubscriptionSync;

/// <summary>Một dòng <c>subscriptions</c> như outbox đọc được, chưa lọc theo hiệu lực (lọc nằm ở <see cref="SnapshotFactory"/>).</summary>
public sealed record PendingSubscription(Guid RegionId, string MinSeverity, IReadOnlyList<Guid>? RuleIds, bool Enabled);

/// <summary>Người dùng có <c>published_version &lt; version</c>, đọc trong MỘT ảnh dữ liệu cùng toàn bộ subscription của họ.</summary>
public sealed record PendingUser(
    Guid UserId,
    string Email,
    string DisplayName,
    string Status,
    long Version,
    IReadOnlyList<PendingSubscription> Subscriptions);
