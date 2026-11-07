using System.Net.Mail;

namespace EnviroWatch.Identity.Api.Domain.Accounts;

/// <summary>
/// Chuẩn hóa và kiểm email (design §3.2). Quy tắc là TẬP CON CHẶT HƠN quy tắc người nhận của Notification
/// (<c>NotificationOptionsValidator.IsValidEmail</c>): mọi địa chỉ Identity nhận phải gửi được mail ở Phase 2.
/// Viết lại ở đây (không tham chiếu Notification); <c>IntegrationTests</c> đối chiếu hai bên trên cùng bộ ca.
/// </summary>
public static class EmailAddressRules
{
    public const int MaxLength = 254;
    public const int MaxLocalLength = 64;

    /// <summary>Giới hạn độ dài khi chỉ chuẩn hóa để tra cứu (đăng nhập), để khóa throttle không phình theo input rác.</summary>
    private const int MaxLookupLength = 320;

    // Ký tự đặc biệt của cú pháp địa chỉ (ngoặc kép, comment, domain literal...). Chặn hết thay vì cố hiểu đúng RFC 5322:
    // địa chỉ nào cần chúng thì cũng không an toàn để đưa vào header mail.
    private const string Forbidden = " <>,;\"()\\[]:";

    /// <summary>
    /// <c>true</c> + bản chuẩn hóa (trim, chữ thường) nếu hợp lệ. Hoa thường của local part bị gộp có chủ đích:
    /// <c>Alice@x</c> và <c>alice@x</c> là hai tài khoản thì đó là lỗ hổng mạo danh.
    /// </summary>
    public static bool TryNormalize(string? input, out string normalized)
    {
        normalized = string.Empty;
        if (input is null)
        {
            return false;
        }

        var s = input.Trim();
        if (s.Length == 0 || s.Length > MaxLength)
        {
            return false;
        }

        foreach (var c in s)
        {
            // Chỉ ASCII in được: non-ASCII (IDN, SMTPUTF8) không qua được mọi máy chủ mail và dễ giả mạo bằng ký tự giống nhau.
            if (c < '!' || c > '~' || Forbidden.Contains(c))
            {
                return false;
            }
        }

        var at = s.IndexOf('@');
        if (at <= 0 || at != s.LastIndexOf('@') || at == s.Length - 1)
        {
            return false;
        }

        var local = s[..at];
        var domain = s[(at + 1)..];
        if (local.Length > MaxLocalLength || local[0] == '.' || local[^1] == '.' || local.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        if (!IsValidDomain(domain))
        {
            return false;
        }

        var lower = s.ToLowerInvariant();

        // Lớp cuối: bộ parse của .NET (cùng bộ Notification dùng) phải cho lại đúng chuỗi.
        if (!MailAddress.TryCreate(lower, out var parsed) || !string.Equals(parsed.Address, lower, StringComparison.Ordinal))
        {
            return false;
        }

        normalized = lower;
        return true;
    }

    /// <summary>
    /// Chuẩn hóa để tra cứu và làm khóa throttle, KHÔNG kiểm hợp lệ. Đăng nhập bằng chuỗi sai cú pháp vẫn phải đi
    /// đúng đường của "email không tồn tại" (cùng lỗi, cùng throttle) để không lộ gì.
    /// </summary>
    public static string NormalizeForLookup(string? input)
    {
        var s = (input ?? string.Empty).Trim().ToLowerInvariant();
        return s.Length > MaxLookupLength ? s[..MaxLookupLength] : s;
    }

    private static bool IsValidDomain(string domain)
    {
        if (domain.Length > 253)
        {
            return false;
        }

        var labels = domain.Split('.');
        if (labels.Length < 2)
        {
            return false;
        }

        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-')
            {
                return false;
            }

            foreach (var c in label)
            {
                if (!char.IsAsciiLetterOrDigit(c) && c != '-')
                {
                    return false;
                }
            }
        }

        // TLD toàn số trông như địa chỉ IP, không phải tên miền.
        return !labels[^1].All(char.IsAsciiDigit);
    }
}
