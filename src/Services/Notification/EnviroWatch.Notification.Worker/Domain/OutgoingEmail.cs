namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Một email cụ thể giao cho <see cref="IEmailSender"/>. <paramref name="DeliveryId"/> dùng làm Message-Id.</summary>
public sealed record OutgoingEmail(
    Guid DeliveryId,
    string To,
    string ToName,
    string Subject,
    string TextBody,
    string HtmlBody,
    string AlertTag);
