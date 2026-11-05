using System.Text.RegularExpressions;

namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Che địa chỉ email trước khi log hoặc ghi <c>detail</c> (yêu cầu h): <c>alice@x.local</c> → <c>a***@x.local</c>.
/// </summary>
public static partial class EmailMask
{
    public static string Mask(string? email)
    {
        if (string.IsNullOrEmpty(email))
        {
            return "***";
        }

        var at = email.LastIndexOf('@');
        if (at <= 0 || at == email.Length - 1)
        {
            return "***";
        }

        var local = email[..at];
        var domain = email[(at + 1)..];
        var masked = local.Length == 1 ? "*" : $"{local[0]}***";
        return $"{masked}@{domain}";
    }

    /// <summary>Thay mọi chuỗi trông như email trong một đoạn văn (ví dụ message lỗi SMTP) bằng bản đã che.</summary>
    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return EmailPattern().Replace(text, m => Mask(m.Value));
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();
}
