namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Nội dung email đã render cho một người nhận.</summary>
public sealed record RenderedEmail(string Subject, string TextBody, string HtmlBody);
