using EnviroWatch.Contracts.Events;
using EnviroWatch.Identity.Api.Domain.Accounts;

namespace EnviroWatch.Identity.Api.Domain.SubscriptionSync;

/// <summary>
/// Dựng event từ trạng thái đọc được (thuần). Đây là nơi DUY NHẤT quyết định mục nào "đang hiệu lực" (design §1).
/// </summary>
public static class SnapshotFactory
{
    public static UserSubscriptionsSnapshot From(PendingUser user, DateTimeOffset now)
    {
        var active = user.Status == AccountStatus.Active;

        // Subscription của người bị vô hiệu hóa vẫn giữ trong DB Identity để bật lại được, nhưng không đi qua bus.
        UserSubscriptionEntry[] entries = active
            ? user.Subscriptions
                .Where(s => s.Enabled)
                .OrderBy(s => s.RegionId)
                .Select(s => new UserSubscriptionEntry(s.RegionId, s.MinSeverity, s.RuleIds))
                .ToArray()
            : [];

        // Không có mục nào thì Notification không gửi cho ai, nên email không có lý do gì để lên bus (design §6).
        var needsAddress = entries.Length > 0;

        return new UserSubscriptionsSnapshot(
            user.UserId,
            user.Version,
            active,
            needsAddress ? user.Email : null,
            needsAddress ? user.DisplayName : null,
            entries,
            now);
    }
}
