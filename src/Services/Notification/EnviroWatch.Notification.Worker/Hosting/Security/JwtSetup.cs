using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace EnviroWatch.Notification.Worker.Hosting.Security;

/// <summary>Tên claim — giống hệt Identity (<c>JwtClaims</c>), có test đối chiếu.</summary>
public static class JwtClaims
{
    public const string Subject = "sub";
    public const string Role = "role";
}

/// <summary>Ba vai trò của Identity, phân biệt hoa thường. Có test đối chiếu.</summary>
public static class JwtRoles
{
    public const string User = "user";
    public const string Developer = "developer";
    public const string Admin = "admin";

    public static IReadOnlyList<string> All { get; } = [User, Developer, Admin];

    public static bool IsValid(string? role) => role is User or Developer or Admin;
}

/// <summary>
/// Kiểm JWT ở Notification (design §4.1): tham số GIỐNG Identity <c>JwtSetup.CreateValidationParameters</c> và Gateway <c>GatewayJwt</c>, trừ bước so
/// <c>token_version</c> với DB — Notification không có DB của Identity (giới hạn đã chấp nhận, design §4.5). KHÔNG tin header danh tính nào: danh tính
/// chỉ đến từ token đã kiểm chữ ký, vì cổng service có thể bị gọi thẳng ở dev.
/// </summary>
public static class JwtSetup
{
    public static void Configure(JwtBearerOptions o, JwtOptions jwt, SymmetricSecurityKey key, TimeProvider time)
    {
        o.MapInboundClaims = false;
        o.IncludeErrorDetails = false;
        o.RequireHttpsMetadata = false;
        o.TokenValidationParameters = CreateValidationParameters(jwt, key, time);
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = ctx =>
            {
                if (!HasRequiredClaims(ctx.Principal))
                {
                    ctx.Fail("Token is missing required claims.");
                }

                return Task.CompletedTask;
            },
            OnChallenge = async ctx =>
            {
                // Thay body rỗng mặc định bằng ProblemDetails; WWW-Authenticate không kèm error_description (không lộ lý do).
                ctx.HandleResponse();
                ctx.Response.Headers.WWWAuthenticate = "Bearer";
                await ProblemResults.Unauthorized(ctx.HttpContext).ExecuteAsync(ctx.HttpContext);
            },
        };
    }

    public static TokenValidationParameters CreateValidationParameters(JwtOptions jwt, SymmetricSecurityKey key, TimeProvider time)
    {
        var skew = jwt.ClockSkew;
        return new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = key,

            // Chỉ HS256: "none", "HS384/HS512" cùng khóa, RS256 đều bị loại (chống nhầm thuật toán).
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidTypes = ["JWT"],
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ClockSkew = skew,

            // IdentityModel 8.0.1 lấy DateTime.UtcNow, không dùng TimeProvider. Kiểm hạn bằng TimeProvider của host để test hết hạn chạy với đồng hồ
            // điều khiển. Phải tự đòi có exp: có delegate này thì thư viện không tự kiểm RequireExpirationTime.
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                if (expires is null)
                {
                    return false;
                }

                var now = time.GetUtcNow().UtcDateTime;
                if (notBefore is { } nbf && now + skew < nbf)
                {
                    return false;
                }

                return now - skew < expires.Value;
            },

            NameClaimType = JwtClaims.Subject,
            RoleClaimType = JwtClaims.Role,
        };
    }

    /// <summary>
    /// Chữ ký đúng mà hình dạng sai (thiếu <c>sub</c> Guid, <c>role</c> lạ) là dấu hiệu lỗi phát hành hoặc khóa bị lạm dụng → 401, như Gateway. <c>role</c>
    /// chỉ được kiểm hợp lệ, không dùng để phân quyền: mọi vai trò đọc thông báo của chính mình. <c>tv</c> không đòi: Notification không dùng.
    /// </summary>
    public static bool HasRequiredClaims(ClaimsPrincipal? principal) =>
        Guid.TryParse(principal?.FindFirst(JwtClaims.Subject)?.Value, out var id)
        && id != Guid.Empty
        && JwtRoles.IsValid(principal?.FindFirst(JwtClaims.Role)?.Value);
}
