namespace EnviroWatch.Notification.Worker;

/// <summary>Section <c>Notification:Recipients</c>.</summary>
public sealed class RecipientOptions
{
    /// <summary>Domain cách nhau bằng dấu phẩy; rỗng = không gửi cho ai; <c>*</c> = mọi domain (chỉ khi SMTP là mailhog / localhost).</summary>
    public string AllowedDomains { get; set; } = string.Empty;
}
