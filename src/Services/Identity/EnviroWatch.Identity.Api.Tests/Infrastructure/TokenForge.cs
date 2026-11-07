using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EnviroWatch.Identity.Api.Tests.Infrastructure;

/// <summary>Tạo token GIẢ cho test tấn công: khóa khác, issuer / audience khác, thuật toán khác, "alg":"none", claim bị sửa.</summary>
public static class TokenForge
{
    public static string Sign(
        string base64Key,
        IDictionary<string, object> claims,
        DateTimeOffset issuedAt,
        TimeSpan lifetime,
        string issuer = "envirowatch",
        string audience = "envirowatch-clients",
        string algorithm = SecurityAlgorithms.HmacSha256,
        bool includeExpiry = true)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = includeExpiry ? (issuedAt + lifetime).UtcDateTime : null,
            Claims = claims,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Convert.FromBase64String(base64Key)), algorithm),
        };

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
    }

    /// <summary>Token không ký: header <c>{"alg":"none"}</c>, chữ ký rỗng.</summary>
    public static string Unsigned(IDictionary<string, object> claims)
    {
        var header = Base64Url.EncodeToString(Encoding.UTF8.GetBytes("""{"alg":"none","typ":"JWT"}"""));
        var payload = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(claims));
        return $"{header}.{payload}.";
    }

    /// <summary>Thay payload của token thật bằng payload khác, GIỮ nguyên header và chữ ký cũ.</summary>
    public static string ReplacePayload(string token, Func<Dictionary<string, JsonElement>, Dictionary<string, object>> change)
    {
        var parts = token.Split('.');
        var payload = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Base64Url.DecodeFromChars(parts[1]))!;
        var forged = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(change(payload)));
        return $"{parts[0]}.{forged}.{parts[2]}";
    }

    public static Dictionary<string, JsonElement> ReadPayload(string token) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Base64Url.DecodeFromChars(token.Split('.')[1]))!;
}
