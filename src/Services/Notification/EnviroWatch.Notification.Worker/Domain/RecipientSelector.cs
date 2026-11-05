namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Lọc người nhận theo vùng, mức độ tối thiểu, danh sách luật và cờ bật/tắt. Thuần.</summary>
public static class RecipientSelector
{
    public static IReadOnlyList<Subscription> Select(AlertNotice notice, IEnumerable<Subscription> subscriptions)
    {
        var rank = AlertSeverity.Rank(notice.Severity);
        var result = new List<Subscription>();
        var seenUsers = new HashSet<Guid>();

        foreach (var s in subscriptions)
        {
            if (!s.Enabled || s.RegionId != notice.Key.RegionId)
            {
                continue;
            }

            if (!AlertSeverity.IsKnown(s.MinSeverity) || AlertSeverity.Rank(s.MinSeverity) > rank)
            {
                continue;
            }

            if (s.RuleIds is { Count: > 0 } ruleIds && !ruleIds.Contains(notice.Key.RuleId))
            {
                continue;
            }

            // UNIQUE(user_id, region_id) trong DB đã đảm bảo; chặn thêm ở đây cho nguồn khác.
            if (seenUsers.Add(s.UserId))
            {
                result.Add(s);
            }
        }

        return result;
    }
}
