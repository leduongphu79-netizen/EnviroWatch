using System.Threading.RateLimiting;
using EnviroWatch.Gateway.Hosting;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Gateway.RateLimiting;

/// <summary>
/// L1 — trần thô theo IP cho MỌI request (kể cả preflight, health, đường lạ), chạy TRƯỚC routing, xác thực, introspect và proxy (design §4.1).
/// Cũng là nơi DUY NHẤT tính khóa phân vùng IP (qua trần của <see cref="ClientPartitionRegistry"/>) cho các lớp sau.
/// </summary>
public sealed class FloodGuard : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public FloodGuard(IOptions<GatewayOptions> options)
    {
        var s = options.Value.RateLimiting;
        _limiter = PartitionedRateLimiter.Create<string, string>(key => RateLimitPartition.GetSlidingWindowLimiter(
            key, k => RateLimitSetup.Sliding(s, k == ClientPartitionRegistry.Overflow ? s.OverflowPermitLimit : s.Flood)));
    }

    public RateLimitLease Acquire(string clientKey) => _limiter.AttemptAcquire(clientKey);

    public void Dispose() => _limiter.Dispose();
}

public sealed class FloodGuardMiddleware
{
    private readonly RequestDelegate _next;

    public FloodGuardMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext ctx, FloodGuard guard, ClientPartitionRegistry registry, IOptions<GatewayOptions> options,
        ICorsService cors, ICorsPolicyProvider corsPolicies)
    {
        var client = registry.Resolve(ClientNetwork.PartitionKey(ctx.Connection.RemoteIpAddress));
        GatewayItems.SetClient(ctx, client);

        using var lease = guard.Acquire(client);
        if (lease.IsAcquired)
        {
            await _next(ctx);
            return;
        }

        GatewayItems.SetReason(ctx, "flood");

        // L1 chạy TRƯỚC middleware CORS (để preflight cũng bị đếm), nên tự gắn header CORS: Vue phải đọc được 429 và Retry-After.
        if (await corsPolicies.GetPolicyAsync(ctx, policyName: null) is { } policy)
        {
            cors.ApplyResult(cors.EvaluatePolicy(ctx, policy), ctx.Response);
        }

        await GatewayProblems.WriteAsync(ctx, GatewayProblem.TooManyRequests, RateLimitSetup.RetryAfter(lease, options.Value.RateLimiting));
    }
}
