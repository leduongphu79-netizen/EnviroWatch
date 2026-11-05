namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Một (người nhận, đợt cảnh báo) cần ghi: dòng <c>notifications</c> (in-app) + dòng delivery email.
/// <paramref name="DeliveryStatus"/> là <c>pending</c> hoặc <c>suppressed</c> (cooldown, kèm <paramref name="Detail"/>).
/// </summary>
public sealed record PlannedNotification(
    Guid NotificationId,
    Guid DeliveryId,
    Subscription Subscription,
    string Title,
    string Body,
    RenderedEmail Email,
    string DeliveryStatus,
    string? Detail);
