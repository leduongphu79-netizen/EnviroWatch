namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Một đăng ký nhận cảnh báo (bản sao cục bộ trong <c>notification_db</c>). Phase 1 do
/// <c>SubscriptionSeeder</c> ghi từ cấu hình; Phase 2 do consumer event của Identity ghi.
/// </summary>
/// <param name="RuleIds">null = mọi luật; ngược lại chỉ các RuleId này.</param>
public sealed record Subscription(
    Guid Id,
    Guid UserId,
    string Email,
    string DisplayName,
    Guid RegionId,
    string MinSeverity,
    IReadOnlyList<Guid>? RuleIds,
    bool Enabled);
