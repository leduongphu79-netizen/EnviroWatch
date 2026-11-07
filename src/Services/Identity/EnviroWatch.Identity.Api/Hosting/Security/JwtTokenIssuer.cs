using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Security;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EnviroWatch.Identity.Api.Hosting.Security;

/// <summary>
/// Phát hành access token HS256 (design §6.2). Claims tối thiểu: <c>sub</c>, <c>role</c>, <c>tv</c>, <c>jti</c>, <c>iss</c>,
/// <c>aud</c>, <c>iat/nbf/exp</c>. KHÔNG có email hay tên: token đi qua Gateway và có thể bị log ở nơi khác.
/// </summary>
/// <remarks>
/// Dùng <c>JsonWebTokenHandler</c> của <c>Microsoft.IdentityModel.JsonWebTokens</c> 8.0.1 — có sẵn bắc cầu qua JwtBearer 10.0.0,
/// không thêm package (design §12). Mốc thời gian lấy từ tham số <c>now</c> (TimeProvider của host), không để thư viện tự lấy
/// giờ hệ thống (<c>SetDefaultTimesOnTokenCreation = false</c>).
/// </remarks>
public sealed class JwtTokenIssuer : ITokenIssuer
{
    private readonly JwtSigningKey _key;
    private readonly JwtOptions _options;
    private readonly JsonWebTokenHandler _handler = new() { SetDefaultTimesOnTokenCreation = false };

    public JwtTokenIssuer(JwtSigningKey key, IOptions<JwtOptions> options)
    {
        _key = key;
        _options = options.Value;
    }

    public TimeSpan AccessTokenLifetime => _options.AccessTokenLifetime;

    public AccessToken Issue(UserAccount user, DateTimeOffset now)
    {
        var expires = now + _options.AccessTokenLifetime;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(_key.SecurityKey, SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                [JwtClaims.Subject] = user.Id.ToString(),
                [JwtClaims.Role] = user.Role,
                [JwtClaims.TokenVersion] = user.TokenVersion,
                [JwtClaims.TokenId] = Guid.NewGuid().ToString(),
            },
        };

        return new AccessToken(_handler.CreateToken(descriptor), expires);
    }
}

/// <summary>Tên claim. <c>MapInboundClaims = false</c> ở phía kiểm, nên tên giữ nguyên như ở đây.</summary>
public static class JwtClaims
{
    public const string Subject = "sub";
    public const string Role = "role";
    public const string TokenVersion = "tv";
    public const string TokenId = "jti";
}
