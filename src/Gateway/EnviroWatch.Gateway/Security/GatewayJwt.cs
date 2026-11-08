using EnviroWatch.Gateway.Hosting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace EnviroWatch.Gateway.Security;

/// <summary>Tên claim — giống hệt Identity (<c>JwtClaims</c>), có test đối chiếu.</summary>
public static class GatewayClaims
{
    public const string Subject = "sub";
    public const string Role = "role";
}

/// <summary>Ba vai trò của Identity (<c>Roles</c>), phân biệt hoa thường. Có test đối chiếu.</summary>
public static class GatewayRoles
{
    public const string User = "user";
    public const string Developer = "developer";
    public const string Admin = "admin";

    public static IReadOnlyList<string> All { get; } = [User, Developer, Admin];

    public static bool IsValid(string? role) => role is User or Developer or Admin;
}

/// <summary>
/// Kiểm JWT ở Gateway (design §2.1): tham số GIỐNG Identity <c>JwtSetup.CreateValidationParameters</c>, trừ bước so <c>token_version</c> với
/// DB — Gateway không có DB của Identity (giới hạn đã biết §3).
/// </summary>
public static class GatewayJwt
{
    public static void Configure(JwtBearerOptions o, JwtOptions jwt, SymmetricSecurityKey key, TimeProvider time)
    {
        o.MapInboundClaims = false;
        o.IncludeErrorDetails = false;
        o.RequireHttpsMetadata = false;
        o.TokenValidationParameters = CreateValidationParameters(jwt, key, time);
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = RequireClaimShape,
            OnAuthenticationFailed = ctx =>
            {
                GatewayItems.SetReason(ctx.HttpContext, Classify(ctx.Exception));
                return Task.CompletedTask;
            },
            OnChallenge = async ctx =>
            {
                // Thay body rỗng mặc định bằng ProblemDetails; WWW-Authenticate không kèm error_description (không lộ lý do).
                ctx.HandleResponse();
                ctx.Response.Headers.WWWAuthenticate = "Bearer";
                await GatewayProblems.WriteAsync(ctx.HttpContext, GatewayProblem.Unauthorized);
            },
            OnForbidden = ctx => GatewayProblems.WriteAsync(ctx.HttpContext, GatewayProblem.Forbidden),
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

            // IdentityModel 8.0.1 lấy DateTime.UtcNow, không dùng TimeProvider (đã kiểm ở Identity §19). Kiểm hạn bằng TimeProvider của host
            // để test hết hạn chạy với đồng hồ điều khiển. Phải tự đòi có exp: có delegate này thì thư viện không tự kiểm RequireExpirationTime.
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

            NameClaimType = GatewayClaims.Subject,
            RoleClaimType = GatewayClaims.Role,
        };
    }

    /// <summary>
    /// Chữ ký đúng mà hình dạng sai (thiếu <c>sub</c> Guid, <c>role</c> lạ) là dấu hiệu lỗi phát hành hoặc khóa bị lạm dụng → 401. <c>tv</c>
    /// không đòi: Gateway không dùng.
    /// </summary>
    private static Task RequireClaimShape(TokenValidatedContext ctx)
    {
        var principal = ctx.Principal;
        if (!Guid.TryParse(principal?.FindFirst(GatewayClaims.Subject)?.Value, out _)
            || !GatewayRoles.IsValid(principal?.FindFirst(GatewayClaims.Role)?.Value))
        {
            GatewayItems.SetReason(ctx.HttpContext, "bad-claims");
            ctx.Fail("Token is missing required claims.");
        }

        return Task.CompletedTask;
    }

    /// <summary>Mã lý do CHỈ cho log nội bộ — không bao giờ ra phản hồi.</summary>
    private static string Classify(Exception e) => e switch
    {
        SecurityTokenInvalidLifetimeException or SecurityTokenExpiredException or SecurityTokenNotYetValidException => "lifetime",
        SecurityTokenSignatureKeyNotFoundException or SecurityTokenInvalidSignatureException => "bad-signature",
        SecurityTokenInvalidAlgorithmException => "bad-algorithm",
        SecurityTokenInvalidIssuerException => "bad-issuer",
        SecurityTokenInvalidAudienceException => "bad-audience",
        SecurityTokenInvalidTypeException => "bad-type",
        _ => "invalid-token",
    };
}

/// <summary>Tên policy dùng trong <c>AuthorizationPolicy</c> của route YARP. <c>anonymous</c> là giá trị đặc biệt của YARP.</summary>
public static class GatewayPolicies
{
    public const string Anonymous = "anonymous";
    public const string User = "gateway-user";
    public const string Developer = "gateway-developer";
    public const string Admin = "gateway-admin";

    public static IReadOnlyList<string> All { get; } = [Anonymous, User, Developer, Admin];
}
