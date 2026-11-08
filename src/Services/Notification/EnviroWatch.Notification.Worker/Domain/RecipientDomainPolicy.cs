namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Danh sách domain được phép nhận mail (docs/subscription-sync-design.md §7, phương án c). Identity CHƯA xác minh email, nên ai cũng đăng ký được
/// địa chỉ của người khác; chốt này bảo đảm đổi <c>Smtp:Host</c> sang máy chủ thật không âm thầm biến hệ thống thành công cụ spam.
/// </summary>
/// <remarks>
/// Rỗng = KHÔNG gửi cho ai (fail-closed). <c>*</c> = mọi domain, chỉ hợp lệ khi SMTP là hộp cát (<see cref="SandboxSmtpHosts"/>).
/// So khớp nguyên domain, không tính subdomain. Không phân biệt được người thật trong cùng một domain: việc đó cần xác minh email.
/// </remarks>
public sealed class RecipientDomainPolicy
{
    public const string Wildcard = "*";

    public static readonly IReadOnlyList<string> SandboxSmtpHosts = ["mailhog", "localhost"];

    private readonly HashSet<string> _domains;
    private readonly bool _allowAll;

    private RecipientDomainPolicy(IEnumerable<string> entries)
    {
        _domains = entries.ToHashSet(StringComparer.Ordinal);
        _allowAll = _domains.Contains(Wildcard);
    }

    public static RecipientDomainPolicy Parse(string? allowedDomains) => new(Entries(allowedDomains));

    public bool IsAllowed(string email)
    {
        if (_allowAll)
        {
            return true;
        }

        var at = email.LastIndexOf('@');
        return at >= 0 && _domains.Contains(email[(at + 1)..].ToLowerInvariant());
    }

    /// <summary>Lỗi cấu hình; chỉ nêu tên khóa và lý do.</summary>
    public static IReadOnlyList<string> Validate(string? allowedDomains, string? smtpHost)
    {
        var entries = Entries(allowedDomains);
        var errors = new List<string>();

        if (entries.Contains(Wildcard))
        {
            if (entries.Count > 1)
            {
                errors.Add("Notification:Recipients:AllowedDomains: '*' phải đứng một mình.");
            }

            if (!SandboxSmtpHosts.Contains(smtpHost?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            {
                errors.Add("Notification:Recipients:AllowedDomains: '*' chỉ được dùng khi Smtp:Host là mailhog hoặc localhost; SMTP thật phải liệt kê domain.");
            }
        }

        if (entries.Any(e => e != Wildcard && !IsDomainName(e)))
        {
            errors.Add("Notification:Recipients:AllowedDomains: có mục không phải tên domain.");
        }

        return errors;
    }

    private static List<string> Entries(string? allowedDomains) =>
        (allowedDomains ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => d.ToLowerInvariant())
            .ToList();

    private static bool IsDomainName(string value) =>
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-')
        && value.Split('.').All(label => label.Length > 0 && !label.StartsWith('-') && !label.EndsWith('-'));
}
