namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Ném SAU KHI đã gửi xong mọi người nhận khác, khi còn ít nhất một delivery lỗi tạm thời — để
/// MassTransit retry message. Lần retry chỉ gửi lại các delivery <c>failed</c> (người đã nhận được bỏ qua).
/// </summary>
public sealed class NotificationDeliveryException : Exception
{
    public NotificationDeliveryException(string message, NotificationOutcome outcome) : base(message)
    {
        Outcome = outcome;
    }

    public NotificationOutcome Outcome { get; }
}
