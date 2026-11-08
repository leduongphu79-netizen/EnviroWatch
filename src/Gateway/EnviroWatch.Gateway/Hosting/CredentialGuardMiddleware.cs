using Microsoft.Extensions.Options;

namespace EnviroWatch.Gateway.Hosting;

/// <summary>
/// Kiểm HÌNH DẠNG thông tin xác thực trước khi xác thực (design §8.4, §1) — chỉ trên route proxy; đường lạ / health giữ nguyên hành vi (404 /
/// 200 giống nhau dù có credential hay không). Mọi nhánh ở đây đều KHÔNG gọi Identity, nên cũng là một lớp chống khuếch đại (§8.5).
/// </summary>
public sealed class CredentialGuardMiddleware
{
    public const string ApiKeyHeader = "X-Api-Key";

    private readonly RequestDelegate _next;

    public CredentialGuardMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext ctx, IOptions<GatewayOptions> options)
    {
        if (RouteFacts.For(ctx) is not { } route)
        {
            return _next(ctx);
        }

        // Biến route "." / ".." sẽ bị Uri của HttpClient rút gọn ở đường nội bộ (/api/v1/me/subscriptions/.. → /api/v1/me): không cho tới
        // đích một đường KHÁC đường đã khai báo. Trả 404 giống đường lạ.
        if (ctx.Request.RouteValues.Values.Any(v => v is string s && (s is "." or ".." || s.Contains('\\'))))
        {
            GatewayItems.SetReason(ctx, "dot-segment");
            return GatewayProblems.WriteAsync(ctx, GatewayProblem.NotFound);
        }

        var apiKeys = ctx.Request.Headers[ApiKeyHeader];
        var authorization = ctx.Request.Headers.Authorization;

        if (apiKeys.Count > 0 && authorization.Count > 0)
        {
            // Không có quy tắc ưu tiên nào an toàn hơn từ chối: client gửi cả hai là lỗi tích hợp.
            GatewayItems.SetReason(ctx, "both-credentials");
            return GatewayProblems.WriteAsync(ctx, GatewayProblem.AmbiguousCredentials);
        }

        if (apiKeys.Count > 1)
        {
            GatewayItems.SetReason(ctx, "multiple-api-keys");
            return GatewayProblems.WriteAsync(ctx, GatewayProblem.InvalidCredentialHeaders);
        }

        if (apiKeys.Count == 1)
        {
            if (!route.AcceptsApiKey)
            {
                GatewayItems.SetReason(ctx, "api-key-not-accepted");
                return GatewayProblems.WriteAsync(ctx, GatewayProblem.CredentialNotAccepted);
            }

            if (!options.Value.Introspection.Enabled)
            {
                // Quyết định câu 14/18: INTERNAL_API_KEY rỗng = Tầng 2 tắt → 503 (fail-closed), không lặng lẽ coi như ẩn danh.
                GatewayItems.SetReason(ctx, "api-keys-disabled");
                return GatewayProblems.WriteAsync(ctx, GatewayProblem.ServiceUnavailable);
            }
        }

        if (authorization.Count > 1 && !route.IgnoresAuthorizationHeader)
        {
            GatewayItems.SetReason(ctx, "multiple-authorization");
            ctx.Response.Headers.WWWAuthenticate = "Bearer";
            return GatewayProblems.WriteAsync(ctx, GatewayProblem.Unauthorized);
        }

        return _next(ctx);
    }
}

/// <summary>
/// Quyết định câu 4 (design §2.4): gửi kèm thông tin xác thực mà KHÔNG hợp lệ → 401 ở MỌI route proxy, kể cả route ẩn danh — không lặng lẽ hạ
/// xuống ẩn danh (developer có key bị thu hồi phải thấy lỗi; Vue có token hết hạn phải biết mà refresh). Ngoại lệ: route <c>/auth/*</c> bỏ qua
/// <c>Authorization</c> (refresh mang token hết hạn là ca bình thường).
/// </summary>
public sealed class AuthenticationResultGuardMiddleware
{
    private readonly RequestDelegate _next;

    public AuthenticationResultGuardMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext ctx)
    {
        if (RouteFacts.For(ctx) is { } route
            && ctx.User.Identity?.IsAuthenticated != true
            && ((ctx.Request.Headers.Authorization.Count > 0 && !route.IgnoresAuthorizationHeader)
                || ctx.Request.Headers.ContainsKey(CredentialGuardMiddleware.ApiKeyHeader)))
        {
            GatewayItems.SetReason(ctx, GatewayItems.Reason(ctx) ?? "credential-rejected");
            if (!ctx.Request.Headers.ContainsKey(CredentialGuardMiddleware.ApiKeyHeader))
            {
                ctx.Response.Headers.WWWAuthenticate = "Bearer";
                return GatewayProblems.WriteAsync(ctx, GatewayProblem.Unauthorized);
            }

            // Tầng 2: key hợp lệ hay không là việc của Identity; Identity không trả lời được thì 503 (fail-closed, KHÔNG phải 401: key có thể
            // vẫn hợp lệ, client nên thử lại chứ đừng xóa key). L2 cạn → 429.
            return GatewayItems.ApiKeyOutcome(ctx) switch
            {
                ApiKeys.IntrospectionOutcome.RateLimited => GatewayProblems.WriteAsync(ctx, GatewayProblem.TooManyRequests,
                    RateLimiting.RateLimitSetup.RetryAfter(ctx.RequestServices.GetRequiredService<IOptions<GatewayOptions>>().Value.RateLimiting)),
                ApiKeys.IntrospectionOutcome.Unavailable => GatewayProblems.WriteAsync(ctx, GatewayProblem.ServiceUnavailable, TimeSpan.FromSeconds(5)),
                _ => GatewayProblems.WriteAsync(ctx, GatewayProblem.InvalidApiKey),
            };
        }

        return _next(ctx);
    }
}
