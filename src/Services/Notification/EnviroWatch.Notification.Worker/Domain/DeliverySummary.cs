namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Trạng thái hiện tại của một delivery (để log tổng kết và kiểm chứng).</summary>
public sealed record DeliverySummary(Guid Id, Guid NotificationId, Guid SubscriptionId, string Status, int Attempts, string? Detail);
