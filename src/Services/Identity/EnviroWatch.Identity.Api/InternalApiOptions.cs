using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api;

/// <summary>
/// Khóa nội bộ cho endpoint introspect API key mà CHỈ Gateway gọi (docs/gateway-design.md §8.2, quyết định câu 14/18). BÍ MẬT: chỉ từ biến môi
/// trường <c>Identity__Internal__ApiKey</c> (compose ánh xạ từ <c>INTERNAL_API_KEY</c>), không bao giờ có trong <c>appsettings*.json</c>.
/// RỖNG = Tầng 2 tắt: endpoint không được map (404), Identity vẫn khởi động bình thường.
/// </summary>
public sealed class InternalApiOptions
{
    public const string SectionName = "Identity:Internal";

    public string ApiKey { get; set; } = string.Empty;

    public bool Enabled => !string.IsNullOrWhiteSpace(ApiKey);
}

/// <summary>
/// Đặt nhưng yếu (cùng quy tắc với khóa ký JWT) hoặc TRÙNG khóa ký JWT → từ chối khởi động. Một bí mật không dùng cho hai việc: ai giữ khóa nội
/// bộ (Gateway) không được vì thế mà ký được token, và ngược lại. Message chỉ nêu tên khóa + lý do, không bao giờ giá trị.
/// </summary>
public sealed class InternalApiOptionsValidator : IValidateOptions<InternalApiOptions>
{
    private readonly IConfiguration _configuration;

    public InternalApiOptionsValidator(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public ValidateOptionsResult Validate(string? name, InternalApiOptions o)
    {
        if (!o.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        const string Name = "Identity:Internal:ApiKey (biến môi trường INTERNAL_API_KEY → Identity__Internal__ApiKey)";
        if (JwtSigningKeyRules.Check(o.ApiKey) is { } reason)
        {
            return ValidateOptionsResult.Fail($"{Name} không dùng được: {reason}. Sinh khóa: openssl rand -base64 32");
        }

        var jwtKey = _configuration[$"{JwtOptions.SectionName}:{nameof(JwtOptions.SigningKey)}"];
        if (JwtSigningKeyRules.Check(jwtKey) is null
            && JwtSigningKeyRules.Decode(jwtKey!).AsSpan().SequenceEqual(JwtSigningKeyRules.Decode(o.ApiKey)))
        {
            return ValidateOptionsResult.Fail($"{Name} không được trùng khóa ký JWT (JWT_SIGNING_KEY).");
        }

        return ValidateOptionsResult.Success;
    }
}
