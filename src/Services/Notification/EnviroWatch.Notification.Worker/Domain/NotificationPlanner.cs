namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Lập kế hoạch (thuần): mỗi người nhận một notification + một delivery email; quyết định cooldown.
/// </summary>
/// <remarks>
/// Cooldown (docs §7): nếu đã có email <c>sent</c> cho cùng subscription + cùng luật + cùng vùng trong
/// <c>cooldown</c>, delivery mới mang trạng thái <c>suppressed</c> kèm lý do ở <c>Detail</c> — KHÔNG gửi,
/// nhưng thông báo in-app vẫn được ghi. <c>cooldown = 0</c> tắt tính năng.
/// </remarks>
public static class NotificationPlanner
{
    public static IReadOnlyList<PlannedNotification> Plan(
        AlertNotice notice,
        IReadOnlyList<Subscription> recipients,
        IReadOnlyDictionary<Guid, DateTimeOffset> lastEmailSent,
        TimeSpan cooldown,
        Func<Guid> newId)
    {
        var title = EmailRenderer.Subject(notice);
        var body = EmailRenderer.InAppBody(notice);
        var planned = new List<PlannedNotification>(recipients.Count);

        foreach (var s in recipients)
        {
            var notificationId = newId();
            var deliveryId = newId();
            var email = EmailRenderer.Render(notice, s.DisplayName, notificationId);

            var status = DeliveryStatus.Pending;
            string? detail = null;

            if (cooldown > TimeSpan.Zero && lastEmailSent.TryGetValue(s.Id, out var sentAt))
            {
                status = DeliveryStatus.Suppressed;
                detail = $"cooldown: email for rule '{notice.RuleCode}' in {notice.Region.Slug} already sent at {sentAt.UtcDateTime:O} (cooldown {cooldown:c})";
            }

            planned.Add(new PlannedNotification(notificationId, deliveryId, s, title, body, email, status, detail));
        }

        return planned;
    }
}
