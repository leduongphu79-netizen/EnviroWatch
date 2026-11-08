using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EnviroWatch.Notification.Worker.Tests.Infrastructure;

/// <summary>Tạo token thật và token GIẢ cho test tấn công: khóa khác, issuer / audience khác, thuật toán khác, "alg":"none", claim bị sửa. Khóa sinh lúc chạy.</summary>
public static class TokenForge
{
    public static string NewSigningKey(int bytes = 48) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));

    public static Dictionary<string, object> Claims(Guid? sub = null, string role = "user") => new()
    {
        ["sub"] = (sub ?? Guid.NewGuid()).ToString(),
        ["role"] = role,
        ["tv"] = 1,
        ["jti"] = Guid.NewGuid().ToString(),
    };

    public static string Sign(
        string base64Key,
        IDictionary<string, object> claims,
        DateTimeOffset issuedAt,
        TimeSpan? lifetime = null,
        string issuer = "envirowatch",
        string audience = "envirowatch-clients",
        string algorithm = SecurityAlgorithms.HmacSha256,
        bool includeExpiry = true,
        DateTimeOffset? notBefore = null,
        string? tokenType = null)
    {
        var bytes = Convert.FromBase64String(base64Key);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = (notBefore ?? issuedAt).UtcDateTime,
            Expires = includeExpiry ? (issuedAt + (lifetime ?? TimeSpan.FromMinutes(15))).UtcDateTime : null,
            Claims = claims,
            TokenType = tokenType,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(bytes) { KeyId = Convert.ToHexStringLower(SHA256.HashData(bytes))[..8] }, algorithm),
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

    /// <summary>Thay header (ví dụ khai RS256) nhưng giữ payload + chữ ký HMAC cũ (tấn công nhầm thuật toán).</summary>
    public static string WithHeader(string token, string headerJson)
    {
        var parts = token.Split('.');
        return $"{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(headerJson))}.{parts[1]}.{parts[2]}";
    }

    /// <summary>Thay payload của token thật, GIỮ nguyên header và chữ ký cũ.</summary>
    public static string ReplacePayload(string token, Action<Dictionary<string, JsonElement>> change)
    {
        var parts = token.Split('.');
        var payload = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Base64Url.DecodeFromChars(parts[1]))!;
        change(payload);
        return $"{parts[0]}.{Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload))}.{parts[2]}";
    }
}
