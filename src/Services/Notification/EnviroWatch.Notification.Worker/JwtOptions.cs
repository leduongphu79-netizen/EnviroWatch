using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace EnviroWatch.Notification.Worker;

/// <summary>
/// Cấu hình <c>Jwt:*</c> — CÙNG tên khóa và cùng nguồn biến môi trường với Identity và Gateway. Notification chỉ KIỂM token, không phát hành.
/// <see cref="SigningKey"/> là BÍ MẬT: chỉ đến từ <c>Jwt__SigningKey</c> (compose ánh xạ từ <c>JWT_SIGNING_KEY</c>), không bao giờ có trong
/// <c>appsettings*.json</c>.
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    /// <summary>Base64 của ≥ 32 byte ngẫu nhiên. Rỗng = API đọc thông báo TẮT, đường gửi email vẫn chạy (design §4.2).</summary>
    public string SigningKey { get; set; } = string.Empty;

    /// <summary>Mặc định của thư viện là 5 phút — quá rộng cho token 15 phút. Phải bằng giá trị của Identity (test đối chiếu).</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromSeconds(30);

    public bool IsApiEnabled => !string.IsNullOrWhiteSpace(SigningKey);
}

/// <summary>
/// Khóa rỗng hợp lệ (tắt API): cảnh báo qua email là chức năng an toàn, không được phụ thuộc một khóa chỉ dùng cho API đọc. Có giá trị mà yếu thì
/// từ chối khởi động như Identity / Gateway: dịch vụ "chạy" với khóa đoán được còn tệ hơn không có API.
/// </summary>
public sealed class JwtOptionsValidator : IValidateOptions<JwtOptions>
{
    public ValidateOptionsResult Validate(string? name, JwtOptions o)
    {
        if (!o.IsApiEnabled)
        {
            return ValidateOptionsResult.Success;
        }

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(o.Issuer))
        {
            errors.Add("Jwt:Issuer không được rỗng.");
        }

        if (string.IsNullOrWhiteSpace(o.Audience))
        {
            errors.Add("Jwt:Audience không được rỗng.");
        }

        // Message chỉ nêu TÊN khóa và LÝ DO — không bao giờ giá trị hay độ dài thật.
        if (JwtSigningKeyRules.Check(o.SigningKey) is { } reason)
        {
            errors.Add($"Jwt:SigningKey (biến môi trường JWT_SIGNING_KEY → Jwt__SigningKey) không dùng được: {reason}. " +
                       "Sinh khóa: openssl rand -base64 48");
        }

        if (o.ClockSkew < TimeSpan.Zero || o.ClockSkew > TimeSpan.FromMinutes(2))
        {
            errors.Add("Jwt:ClockSkew phải trong khoảng 00:00:00..00:02:00.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

/// <summary>
/// BẢN SAO quy tắc khóa ký của Identity (<c>EnviroWatch.Identity.Api.JwtSigningKeyRules</c>), như Gateway: đưa lên Common sẽ kéo JwtBearer vào mọi
/// worker và phải sửa Identity (design §4.3). <c>NotificationIdentityCrossCheckTests</c> (IntegrationTests) ĐỎ nếu các bản cho kết quả khác nhau.
/// </summary>
public static class JwtSigningKeyRules
{
    public const int MinBytes = 32;
    private const int MinDistinctBytes = 16;

    // Lớp phòng thủ dư như ở Identity (đột biến tương đương M10): mọi giá trị ở đây đều đã bị PlaceholderWords chặn.
    private static readonly string[] KnownPlaceholders =
    [
        "REPLACE_WITH_BASE64_OF_48_RANDOM_BYTES",
        "change-me-please-use-a-32-plus-char-key",
    ];

    private static readonly string[] PlaceholderWords = ["change-me", "changeme", "placeholder", "example", "replace"];

    /// <summary><c>null</c> = dùng được; ngược lại là lý do (không chứa giá trị).</summary>
    public static string? Check(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "chưa đặt (rỗng)";
        }

        var trimmed = value.Trim();
        if (KnownPlaceholders.Any(p => string.Equals(p, trimmed, StringComparison.OrdinalIgnoreCase))
            || PlaceholderWords.Any(w => trimmed.Contains(w, StringComparison.OrdinalIgnoreCase)))
        {
            return "vẫn là giá trị mẫu (placeholder)";
        }

        var bytes = TryDecode(trimmed);
        if (bytes is null)
        {
            return "không phải chuỗi base64 hợp lệ";
        }

        if (bytes.Length < MinBytes)
        {
            return $"giải mã ra ít hơn {MinBytes} byte";
        }

        if (bytes.Distinct().Count() < MinDistinctBytes)
        {
            return "quá ít giá trị byte khác nhau (không ngẫu nhiên)";
        }

        return null;
    }

    /// <summary>Chỉ gọi sau khi <see cref="Check"/> trả <c>null</c>.</summary>
    public static byte[] Decode(string value) =>
        TryDecode(value.Trim()) ?? throw new InvalidOperationException("Khóa không phải base64 hợp lệ.");

    /// <summary>
    /// Khóa HS256 với <c>kid</c> = 8 ký tự hex đầu của SHA-256 khóa — giống Identity, để token Identity phát hành (có <c>kid</c>) khớp đúng khóa
    /// thay vì nhờ cơ chế "thử mọi khóa" của thư viện.
    /// </summary>
    public static SymmetricSecurityKey ToSecurityKey(string value)
    {
        var bytes = Decode(value);
        return new SymmetricSecurityKey(bytes) { KeyId = Convert.ToHexStringLower(SHA256.HashData(bytes))[..8] };
    }

    private static byte[]? TryDecode(string s)
    {
        var buffer = new byte[s.Length];
        return Convert.TryFromBase64String(s, buffer, out var written) ? buffer[..written] : null;
    }
}
