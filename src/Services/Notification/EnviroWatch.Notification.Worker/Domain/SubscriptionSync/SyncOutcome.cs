namespace EnviroWatch.Notification.Worker.Domain.SubscriptionSync;

/// <param name="Applied"><c>false</c> = bản trùng hoặc cũ hơn, không có gì thay đổi.</param>
/// <param name="Retired">Số dòng vừa về hưu.</param>
/// <param name="CancelledDeliveries">Số mail còn nợ vừa bị hủy.</param>
public sealed record SyncOutcome(bool Applied, int Retired, int CancelledDeliveries)
{
    public static readonly SyncOutcome Stale = new(false, 0, 0);
}
