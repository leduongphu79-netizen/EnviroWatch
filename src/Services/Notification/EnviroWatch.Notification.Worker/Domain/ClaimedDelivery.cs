namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Một delivery đã được claim nguyên tử (status = <c>sending</c>) — chỉ bên claim được gửi.
/// Mang theo bản chụp email lúc lập kế hoạch, nên sweeper gửi lại đúng nội dung cũ.
/// </summary>
public sealed record ClaimedDelivery(
    Guid Id,
    Guid NotificationId,
    Guid SubscriptionId,
    string Recipient,
    string RecipientName,
    string Subject,
    string BodyText,
    string BodyHtml,
    string AlertTag,
    int Attempts);
