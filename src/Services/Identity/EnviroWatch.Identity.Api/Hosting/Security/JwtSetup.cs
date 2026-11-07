using System.Globalization;
using System.Security.Claims;
using EnviroWatch.Identity.Api.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace EnviroWatch.Identity.Api.Hosting.Security;

/// <summary>
/// Tham số kiểm JWT (design §6). Phase 2 chuyển <see cref="CreateValidationParameters"/> lên <c>EnviroWatch.Common</c> để Gateway và
/// Environmental kiểm token bằng ĐÚNG tham số này (quyết định câu 12).
/// </summary>
public static class JwtSetup
{
    public static void Configure(JwtBearerOptions o, JwtOptions jwt, JwtSigningKey key, TimeProvider time)
    {
        o.MapInboundClaims = false;
        o.IncludeErrorDetails = false;
        o.RequireHttpsMetadata = false;
        o.TokenValidationParameters = CreateValidationParameters(jwt, key, time);
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = ValidateAgainstDatabaseAsync,
            OnChallenge = WriteChallengeAsync,
            OnForbidden = ctx => ProblemResults.For(IdentityError.Forbidden, ctx.HttpContext).ExecuteAsync(ctx.HttpContext),
        };
    }

    public static TokenValidationParameters CreateValidationParameters(JwtOptions jwt, JwtSigningKey key, TimeProvider time)
    {
        var skew = jwt.ClockSkew;
        return new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = key.SecurityKey,

            // Chỉ HS256: token khai "none", "HS512" hay RS256 đều bị loại (chống nhầm thuật toán).
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidTypes = ["JWT"],
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ClockSkew = skew,

            // IdentityModel 8.0.1 KHÔNG dùng TimeProvider (đã kiểm: DLL không tham chiếu kiểu này) mà lấy DateTime.UtcNow. Kiểm hạn
            // bằng TimeProvider của host để test hết hạn chạy được với đồng hồ điều khiển (yêu cầu Bước 2). Phải tự đòi có exp:
            // khi có delegate này thư viện không tự kiểm RequireExpirationTime nữa.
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
    /// Chữ ký đúng chưa đủ: user phải còn, đang <c>active</c>, và <c>tv</c> trong token bằng <c>token_version</c> trong DB (design §6.3).
    /// Vai trò dùng cho phân quyền lấy từ DB, không từ token.
    /// </summary>
    private static async Task ValidateAgainstDatabaseAsync(TokenValidatedContext ctx)
    {
        var principal = ctx.Principal;
        if (!Guid.TryParse(principal?.FindFirst(JwtClaims.Subject)?.Value, out var userId)
            || !int.TryParse(principal?.FindFirst(JwtClaims.TokenVersion)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var tokenVersion))
        {
            ctx.Fail("Token is missing required claims.");
            return;
        }

        var users = ctx.HttpContext.RequestServices.GetRequiredService<IUserStore>();
        var user = await users.FindByIdAsync(userId, ctx.HttpContext.RequestAborted);
        if (user is null || !user.IsActive || user.TokenVersion != tokenVersion)
        {
            ctx.Fail("Token is no longer valid for this account.");
            return;
        }

        var identity = new ClaimsIdentity(
            [new Claim(JwtClaims.Subject, user.Id.ToString()), new Claim(JwtClaims.Role, user.Role)],
            ctx.Scheme.Name, JwtClaims.Subject, JwtClaims.Role);
        ctx.Principal = new ClaimsPrincipal(identity);
        CurrentUser.Set(ctx.HttpContext, user);
    }

    private static async Task WriteChallengeAsync(JwtBearerChallengeContext ctx)
    {
        // Thay body rỗng mặc định bằng ProblemDetails; WWW-Authenticate không kèm error_description (không lộ lý do).
        ctx.HandleResponse();
        ctx.Response.Headers.WWWAuthenticate = "Bearer";
        await ProblemResults.For(IdentityError.Unauthorized, ctx.HttpContext).ExecuteAsync(ctx.HttpContext);
    }
}
