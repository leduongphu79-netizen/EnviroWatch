namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Kết quả xử lý một sự kiện cảnh báo (một lần consume).</summary>
public sealed record NotificationOutcome(
    int Recipients,
    int NewNotifications,
    DispatchResult Dispatch,
    IReadOnlyList<DeliverySummary> Deliveries)
{
    public int CountByStatus(string status) => Deliveries.Count(d => d.Status == status);
}
