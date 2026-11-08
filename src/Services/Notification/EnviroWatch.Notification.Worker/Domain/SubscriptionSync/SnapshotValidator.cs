using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Regions;

namespace EnviroWatch.Notification.Worker.Domain.SubscriptionSync;

/// <summary>
/// Kiểm tra snapshot trước khi ghi (thuần; bảng quy tắc ở docs/subscription-sync-design.md §3.4). Nguyên tắc: mục hỏng thì bỏ riêng mục đó,
/// để một vùng lỗi không làm người dùng mất cảnh báo các vùng khác; chỉ bỏ cả snapshot khi không biết áp cho ai hoặc không có địa chỉ gửi.
/// </summary>
public static class SnapshotValidator
{
    public static SnapshotValidation Validate(UserSubscriptionsSnapshot snapshot)
    {
        if (snapshot.UserId == Guid.Empty)
        {
            return Rejected("empty UserId");
        }

        if (snapshot.Version < 1)
        {
            return Rejected("Version must be at least 1");
        }

        // Kiểu khai báo không null, nhưng message đến từ bus thì không gì bảo đảm điều đó.
        if (snapshot.Subscriptions is null)
        {
            return Rejected("missing Subscriptions");
        }

        if (snapshot.Subscriptions.Count > RegionCatalog.All.Count)
        {
            return Rejected("more entries than known regions");
        }

        var dropped = new List<string>();

        if (!snapshot.Active)
        {
            // Lệch về phía không gửi: tuyệt đối không áp danh sách của người đã bị khóa.
            if (snapshot.Subscriptions.Count > 0)
            {
                dropped.Add($"inactive user carried {snapshot.Subscriptions.Count} entries; treated as empty");
            }

            return Accepted(snapshot, null, [], dropped);
        }

        if (snapshot.Subscriptions.Count > 0 && !NotificationOptionsValidator.IsValidEmail(snapshot.Email))
        {
            return Rejected("invalid email address");
        }

        var entries = new List<SyncedSubscription>();
        var regions = new HashSet<Guid>();
        foreach (var entry in snapshot.Subscriptions)
        {
            var valid = ValidateEntry(entry, regions, dropped);
            if (valid is not null)
            {
                entries.Add(valid);
            }
        }

        return Accepted(snapshot, entries.Count > 0 ? snapshot.Email : null, entries, dropped);
    }

    private static SyncedSubscription? ValidateEntry(UserSubscriptionEntry? entry, HashSet<Guid> regions, List<string> dropped)
    {
        if (entry is null)
        {
            dropped.Add("null entry");
            return null;
        }

        if (RegionCatalog.FindById(entry.RegionId) is null)
        {
            dropped.Add($"unknown region {entry.RegionId}");
            return null;
        }

        if (!AlertSeverity.IsKnown(entry.MinSeverity))
        {
            dropped.Add($"unknown severity '{TextSanitizer.ForLog(entry.MinSeverity)}' for region {entry.RegionId}");
            return null;
        }

        if (!regions.Add(entry.RegionId))
        {
            dropped.Add($"duplicate region {entry.RegionId}");
            return null;
        }

        if (entry.RuleIds is null)
        {
            return new SyncedSubscription(entry.RegionId, entry.MinSeverity, null);
        }

        // RecipientSelector coi danh sách RỖNG là MỌI luật: một mục rỗng lọt xuống DB sẽ nới rộng subscription thành nhận tất cả.
        if (entry.RuleIds.Count == 0)
        {
            dropped.Add($"empty RuleIds for region {entry.RegionId}");
            return null;
        }

        var known = entry.RuleIds.Where(id => AlertRuleDisplay.Find(id) is not null).Distinct().ToArray();
        foreach (var unknown in entry.RuleIds.Where(id => AlertRuleDisplay.Find(id) is null).Distinct())
        {
            dropped.Add($"unknown rule {unknown} for region {entry.RegionId}");
        }

        if (known.Length == 0)
        {
            dropped.Add($"no known rule left for region {entry.RegionId}");
            return null;
        }

        return new SyncedSubscription(entry.RegionId, entry.MinSeverity, known);
    }

    private static SnapshotValidation Rejected(string reason) => new(null, reason, []);

    private static SnapshotValidation Accepted(
        UserSubscriptionsSnapshot snapshot, string? email, IReadOnlyList<SyncedSubscription> entries, IReadOnlyList<string> dropped) =>
        new(
            new SubscriptionSyncPlan(snapshot.UserId, snapshot.Version, email, TextSanitizer.Clean(snapshot.DisplayName, EmailRenderer.MaxNameLength), entries),
            null,
            dropped);
}
