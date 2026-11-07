namespace EnviroWatch.Identity.Api.Domain.Security;

/// <summary>
/// Che email trước khi log, đúng quy ước của Notification (design §11): <c>alice@x.local</c> → <c>a***@x.local</c>;
/// local part một ký tự → <c>*@domain</c>; không phải email → <c>***</c>. Viết lại ở đây (không tham chiếu Notification);
/// <c>IntegrationTests</c> kiểm hai bản cho cùng kết quả.
/// </summary>
public static class EmailMask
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
        return local.Length == 1 ? $"*@{domain}" : $"{local[0]}***@{domain}";
    }
}
