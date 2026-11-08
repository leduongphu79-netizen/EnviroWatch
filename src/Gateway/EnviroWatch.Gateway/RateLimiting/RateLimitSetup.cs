using System.Threading.RateLimiting;
using EnviroWatch.Gateway.Hosting;
using EnviroWatch.Gateway.Security;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Gateway.RateLimiting;

/// <summary>Tên policy L3 dùng trong <c>RateLimiterPolicy</c> của route YARP (design §4.1).</summary>
public static class GatewayRateLimitPolicies
{
    public const string AuthStrict = "auth-strict";
    public const string AuthToken = "auth-token";
    public const string Data = "data";
    public const string Account = "account";

    public static IReadOnlyList<string> All { get; } = [AuthStrict, AuthToken, Data, Account];
}

/// <summary>
/// L3 — hạn mức theo route, chạy SAU xác thực (cần biết danh tính). Dùng <c>Microsoft.AspNetCore.RateLimiting</c> của shared framework (không
/// thêm package). Phân vùng theo danh tính chỉ được tạo SAU khi danh tính đã kiểm (chữ ký JWT đúng / key đã introspect), nên token / key rác
/// không tạo phân vùng mới mà rơi vào phân vùng IP — vốn đã có trần (<see cref="ClientPartitionRegistry"/>).
/// </summary>
public static class RateLimitSetup
{
    public static IServiceCollection AddGatewayRateLimiting(this IServiceCollection services)
    {
        services.AddSingleton<ClientPartitionRegistry>();
        services.AddSingleton<FloodGuard>();
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<GatewayOptions>>((o, gateway) =>
        {
            var s = gateway.Value.RateLimiting;
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = (ctx, _) =>
            {
                var policy = ctx.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName ?? "unknown";
                GatewayItems.SetReason(ctx.HttpContext, "rate-limit:" + policy);
                return new ValueTask(GatewayProblems.WriteAsync(ctx.HttpContext, GatewayProblem.TooManyRequests, RetryAfter(s)));
            };

            o.AddPolicy(GatewayRateLimitPolicies.AuthStrict, ctx => ByClient(ctx, "strict", s.AuthStrict, s));
            o.AddPolicy(GatewayRateLimitPolicies.AuthToken, ctx => ByClient(ctx, "token", s.AuthToken, s));
            o.AddPolicy(GatewayRateLimitPolicies.Data, ctx => ByIdentity(ctx, s));
            o.AddPolicy(GatewayRateLimitPolicies.Account, ctx =>
                UserId(ctx) is { } user
                    ? RateLimitPartition.GetSlidingWindowLimiter("user:" + user, _ => Sliding(s, s.Account))
                    : ByClient(ctx, "account", s.Account, s));
        });
        return services;
    }

    public static SlidingWindowRateLimiterOptions Sliding(RateLimitSettings s, int permitLimit) => new()
    {
        PermitLimit = permitLimit,
        Window = s.Window,
        SegmentsPerWindow = s.SegmentsPerWindow,
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    /// <summary>
    /// <c>Retry-After</c> = độ dài CẢ cửa sổ, đọc từ cấu hình (quyết định sau Bước 3b), cho MỌI lớp (flood, auth-strict, auth-token, data, account,
    /// introspect). Không dùng một đoạn của cửa sổ trượt: khi burst dồn trong một đoạn, permit chỉ trở lại sau cả cửa sổ, nên giá trị một đoạn làm
    /// client làm đúng theo header nhận thêm nhiều 429 (đã thấy thật ở 3b: Retry-After 10 nhưng hạn mức đặt lại sau ~61 s). Giá trị bảo thủ: client
    /// đợi đúng số này thì chắc chắn qua.
    /// </summary>
    public static TimeSpan RetryAfter(RateLimitSettings s) => s.Window;

    /// <summary>Khóa IP đã qua trần do L1 tính. Không có (không thể xảy ra vì L1 chạy cho mọi request) thì dùng phân vùng tràn, không tạo mới.</summary>
    public static string ClientKey(HttpContext ctx) => GatewayItems.Client(ctx) ?? ClientPartitionRegistry.Overflow;

    private static RateLimitPartition<string> ByClient(HttpContext ctx, string prefix, int permit, RateLimitSettings s) =>
        RateLimitPartition.GetSlidingWindowLimiter(prefix + ":" + ClientKey(ctx), _ => Sliding(s, permit));

    /// <summary>API key → <c>keyId</c> (hạn mức developer); JWT → <c>sub</c> (hạn mức user, kể cả vai trò developer); ẩn danh → IP.</summary>
    private static RateLimitPartition<string> ByIdentity(HttpContext ctx, RateLimitSettings s)
    {
        if (GatewayItems.Principal(ctx) is { } apiKey && apiKey.StartsWith("apikey:", StringComparison.Ordinal))
        {
            return RateLimitPartition.GetSlidingWindowLimiter(apiKey, _ => Sliding(s, s.DataDeveloper));
        }

        if (UserId(ctx) is { } user)
        {
            return RateLimitPartition.GetSlidingWindowLimiter("user:" + user, _ => Sliding(s, s.DataUser));
        }

        return ByClient(ctx, "anon", s.DataAnonymous, s);
    }

    private static string? UserId(HttpContext ctx) =>
        ctx.User.Identity?.IsAuthenticated == true && ctx.User.FindFirst(GatewayClaims.Subject)?.Value is { } sub && Guid.TryParse(sub, out var id)
            ? id.ToString()
            : null;
}
