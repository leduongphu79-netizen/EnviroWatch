using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api;

/// <summary>
/// Cấu hình <c>Jwt:*</c>. Tên khóa đã chốt (design §6.6) để Gateway / Environmental dùng lại nguyên vẹn ở Phase 2/3.
/// <see cref="SigningKey"/> là BÍ MẬT: chỉ đến từ biến môi trường <c>Jwt__SigningKey</c> (compose ánh xạ từ
/// <c>JWT_SIGNING_KEY</c> trong <c>.env</c>), không bao giờ có trong <c>appsettings*.json</c>.
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    /// <summary>Base64 của ≥ 32 byte ngẫu nhiên (design §6.5).</summary>
    public string SigningKey { get; set; } = string.Empty;

    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Mặc định của thư viện là 5 phút — quá rộng cho token 15 phút.</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromSeconds(30);
}

public sealed class JwtOptionsValidator : IValidateOptions<JwtOptions>
{
    public ValidateOptionsResult Validate(string? name, JwtOptions o)
    {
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

        if (o.AccessTokenLifetime < TimeSpan.FromMinutes(1) || o.AccessTokenLifetime > TimeSpan.FromHours(1))
        {
            errors.Add("Jwt:AccessTokenLifetime phải trong khoảng 00:01:00..01:00:00.");
        }

        if (o.ClockSkew < TimeSpan.Zero || o.ClockSkew > TimeSpan.FromMinutes(2))
        {
            errors.Add("Jwt:ClockSkew phải trong khoảng 00:00:00..00:02:00.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

/// <summary>Quy tắc khóa ký (design §6.5). Tách riêng để test từng lý do.</summary>
public static class JwtSigningKeyRules
{
    public const int MinBytes = 32;
    private const int MinDistinctBytes = 16;

    // So khớp chính xác các giá trị mẫu đã từng có trong .env.example. Placeholder cũ dài 39 ký tự: nếu chỉ kiểm
    // "≥ 32 ký tự" thì nó lọt qua.
    // LỚP PHÒNG THỦ DƯ (có chủ đích): mọi giá trị ở đây đều đã bị PlaceholderWords chặn, nên bỏ danh sách này không làm test nào đỏ —
    // đột biến tương đương M10 ở design §19, chủ dự án chấp nhận. Giữ lại để nếu ai nới PlaceholderWords thì hai mẫu này vẫn bị chặn.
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
        TryDecode(value.Trim()) ?? throw new InvalidOperationException("Jwt:SigningKey không phải base64 hợp lệ.");

    private static byte[]? TryDecode(string s)
    {
        var buffer = new byte[s.Length];
        return Convert.TryFromBase64String(s, buffer, out var written) ? buffer[..written] : null;
    }
}
