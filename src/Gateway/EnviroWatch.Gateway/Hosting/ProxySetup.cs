using EnviroWatch.Gateway.Security;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Transforms;

namespace EnviroWatch.Gateway.Hosting;

/// <summary>Transform header của YARP (design §6.1, §6.3, quyết định câu 10).</summary>
public static class ProxyTransforms
{
    private static readonly string[] ResponseHeadersToRemove = ["Server", "X-Powered-By", "X-AspNet-Version"];

    public static IReverseProxyBuilder AddGatewayTransforms(this IReverseProxyBuilder builder) => builder.AddTransforms(context =>
    {
        var clusterId = context.Route.ClusterId;
        context.AddRequestTransform(transform =>
        {
            var headers = transform.ProxyRequest.Headers;

            // Service không cần API key; bỏ để bí mật không vào log của service.
            headers.Remove(CredentialGuardMiddleware.ApiKeyHeader);

            // Chỉ service tự kiểm JWT mới nhận token. Environmental công khai và không kiểm JWT: không gửi token tới nơi không dùng nó.
            if (clusterId is null || !RouteFacts.SelfAuthenticatingClusters.Contains(clusterId))
            {
                headers.Authorization = null;
            }

            return ValueTask.CompletedTask;
        });

        context.AddResponseTransform(transform =>
        {
            var headers = transform.HttpContext.Response.Headers;
            foreach (var name in ResponseHeadersToRemove)
            {
                headers.Remove(name);
            }

            foreach (var name in headers.Keys.Where(k => k.StartsWith("X-Internal-", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                headers.Remove(name);
            }

            return ValueTask.CompletedTask;
        });
    });

    /// <summary>
    /// YARP gặp lỗi thì đặt mã trạng thái nhưng để thân rỗng. Viết ProblemDetails với câu viết sẵn: KHÔNG tên host, cổng, IP nội bộ, tên
    /// exception hay stack trace (chi tiết chỉ ở log Warning của YARP). Lỗi 4xx/5xx DO SERVICE trả về thì chuyển nguyên (service đã viết sạch).
    /// </summary>
    public static async Task WriteForwarderErrorAsync(HttpContext ctx, Func<Task> next)
    {
        await next();

        if (ctx.GetForwarderErrorFeature() is not { } error || ctx.Response.HasStarted)
        {
            return;
        }

        GatewayItems.SetReason(ctx, "upstream:" + error.Error);
        var problem = error.Error switch
        {
            ForwarderError.RequestTimedOut => GatewayProblem.UpstreamTimeout,
            ForwarderError.NoAvailableDestinations => GatewayProblem.ServiceUnavailable,
            ForwarderError.RequestBodyClient when ctx.Response.StatusCode == StatusCodes.Status413PayloadTooLarge => GatewayProblem.PayloadTooLarge,
            ForwarderError.RequestBodyClient => GatewayProblem.InvalidRequest,
            ForwarderError.RequestCanceled => (GatewayProblem?)null,
            _ => GatewayProblem.UpstreamUnavailable,
        };

        if (problem is { } p)
        {
            await GatewayProblems.WriteAsync(ctx, p, p == GatewayProblem.ServiceUnavailable ? TimeSpan.FromSeconds(5) : null);
        }
    }
}
