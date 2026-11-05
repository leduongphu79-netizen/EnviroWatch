namespace EnviroWatch.Notification.Worker;

/// <summary>
/// Section <c>Smtp</c> (giữ ở cấp gốc vì compose đã dùng <c>Smtp__Host</c> / <c>Smtp__Port</c>).
/// <see cref="Password"/> không bao giờ được log.
/// </summary>
public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 1025;

    public string From { get; set; } = "no-reply@envirowatch.local";

    public string FromName { get; set; } = "EnviroWatch Alerts";

    /// <summary>MailHog không có TLS. SMTP thật thì bật.</summary>
    public bool UseStartTls { get; set; }

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);
}
