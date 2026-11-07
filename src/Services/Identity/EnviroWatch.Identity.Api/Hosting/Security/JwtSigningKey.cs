using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace EnviroWatch.Identity.Api.Hosting.Security;

/// <summary>
/// Khóa HS256 đã giải mã. Chỉ tạo được từ <see cref="JwtOptions"/> đã qua <see cref="JwtOptionsValidator"/>: đọc
/// <c>IOptions.Value</c> sẽ ném <see cref="OptionsValidationException"/> nếu khóa rỗng / placeholder / ngắn.
/// </summary>
/// <remarks>
/// <c>kid</c> = 8 ký tự hex đầu của SHA-256 khóa: đủ để phân biệt khi xoay khóa sau này, không lộ gì về khóa.
/// </remarks>
public sealed class JwtSigningKey
{
    private JwtSigningKey(SymmetricSecurityKey key)
    {
        SecurityKey = key;
    }

    public SymmetricSecurityKey SecurityKey { get; }

    public static JwtSigningKey From(IOptions<JwtOptions> options)
    {
        var bytes = JwtSigningKeyRules.Decode(options.Value.SigningKey);
        var kid = Convert.ToHexStringLower(SHA256.HashData(bytes))[..8];
        return new JwtSigningKey(new SymmetricSecurityKey(bytes) { KeyId = kid });
    }
}
