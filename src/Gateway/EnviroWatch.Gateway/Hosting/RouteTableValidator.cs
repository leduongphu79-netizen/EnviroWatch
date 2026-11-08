using EnviroWatch.Gateway.RateLimiting;
using EnviroWatch.Gateway.Security;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Configuration;

namespace EnviroWatch.Gateway.Hosting;

/// <summary>Chỉ là "neo" để kiểm bảng route bằng cơ chế <c>ValidateOnStart</c> (cùng chỗ với kiểm khóa ký).</summary>
public sealed class RouteTableCheck;

/// <summary>
/// Allowlist (design §1, quyết định câu 1) chỉ an toàn nếu không ai thêm được route "mở" do quên. Gateway TỪ CHỐI KHỞI ĐỘNG khi một route:
/// dùng catch-all; thiếu <c>Methods</c>; thiếu / sai <c>AuthorizationPolicy</c> hay <c>RateLimiterPolicy</c>; không ánh xạ vào <c>/api/v1/</c>
/// của service (endpoint nội bộ của Identity nằm NGOÀI <c>/api/v1</c>, Tầng 2); có đoạn <c>internal</c>; hoặc vi phạm bất biến §3 —
/// route cần đăng nhập phải trỏ tới cluster TỰ KIỂM JWT (<see cref="RouteFacts.SelfAuthenticatingClusters"/>), để Gateway không bao giờ là lớp kiểm duy nhất. Bất biến này
/// KHÔNG còn đảm bảo thu hồi tức thì: Notification không có <c>token_version</c> (notification-api-design §4.5, §6.3).
/// </summary>
public sealed class RouteTableValidator : IValidateOptions<RouteTableCheck>
{
    private readonly IProxyConfigProvider _provider;

    public RouteTableValidator(IProxyConfigProvider provider)
    {
        _provider = provider;
    }

    public ValidateOptionsResult Validate(string? name, RouteTableCheck options)
    {
        var config = _provider.GetConfig();
        var errors = Validate(config.Routes, config.Clusters);
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    public static IReadOnlyList<string> Validate(IReadOnlyList<RouteConfig> routes, IReadOnlyList<ClusterConfig> clusters)
    {
        var errors = new List<string>();
        if (routes.Count == 0)
        {
            errors.Add("ReverseProxy:Routes rỗng.");
        }

        var clusterIds = clusters.Select(c => c.ClusterId).ToHashSet(StringComparer.Ordinal);
        foreach (var route in routes)
        {
            var id = route.RouteId;
            var path = route.Match.Path ?? string.Empty;
            var facts = RouteFacts.From(route);

            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith('/'))
            {
                errors.Add($"Route '{id}': thiếu Match.Path.");
            }

            if (path.Contains('*'))
            {
                errors.Add($"Route '{id}': không được dùng catch-all (allowlist từng endpoint).");
            }

            if (Segments(path).Any(s => s.Equals("internal", StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"Route '{id}': đường công khai không được chứa đoạn 'internal'.");
            }

            if (route.Match.Methods is not { Count: > 0 } methods || methods.Any(string.IsNullOrWhiteSpace))
            {
                errors.Add($"Route '{id}': phải khai báo Match.Methods.");
            }

            if (!GatewayPolicies.All.Contains(route.AuthorizationPolicy, StringComparer.OrdinalIgnoreCase))
            {
                errors.Add($"Route '{id}': AuthorizationPolicy phải là một trong {string.Join(", ", GatewayPolicies.All)}.");
            }

            if (!GatewayRateLimitPolicies.All.Contains(route.RateLimiterPolicy, StringComparer.Ordinal))
            {
                errors.Add($"Route '{id}': RateLimiterPolicy phải là một trong {string.Join(", ", GatewayRateLimitPolicies.All)}.");
            }

            if (route.ClusterId is null || !clusterIds.Contains(route.ClusterId))
            {
                errors.Add($"Route '{id}': ClusterId không tồn tại.");
            }

            var pathPatterns = (route.Transforms ?? []).Where(t => t.ContainsKey("PathPattern")).Select(t => t["PathPattern"]).ToList();
            if (pathPatterns.Count != 1 || !pathPatterns[0].StartsWith("/api/v1/", StringComparison.Ordinal) || pathPatterns[0].Contains('*'))
            {
                errors.Add($"Route '{id}': phải có đúng một PathPattern dưới /api/v1/ (không catch-all).");
            }

            var anonymous = string.Equals(route.AuthorizationPolicy, GatewayPolicies.Anonymous, StringComparison.OrdinalIgnoreCase);
            if (!anonymous && (route.ClusterId is null || !RouteFacts.SelfAuthenticatingClusters.Contains(route.ClusterId)))
            {
                errors.Add($"Route '{id}': route cần đăng nhập phải trỏ tới cluster tự kiểm JWT ({string.Join(", ", RouteFacts.SelfAuthenticatingClusters)}), design §3.");
            }

            // Mọi dữ liệu của cluster này là dữ liệu cá nhân; route ẩn danh sẽ làm Gateway bỏ qua kiểm token ở lớp ngoài.
            if (anonymous && route.ClusterId == RouteFacts.NotificationCluster)
            {
                errors.Add($"Route '{id}': mọi route của {RouteFacts.NotificationCluster} phải cần đăng nhập.");
            }

            if (facts.AcceptsApiKey && (!anonymous || route.ClusterId != RouteFacts.EnvironmentalCluster
                                        || route.Match.Methods?.Any(m => !string.Equals(m, "GET", StringComparison.OrdinalIgnoreCase)) != false))
            {
                errors.Add($"Route '{id}': API key chỉ dùng cho GET ẩn danh của {RouteFacts.EnvironmentalCluster} (quyền 'read').");
            }

            if (facts.IgnoresAuthorizationHeader && !anonymous)
            {
                errors.Add($"Route '{id}': chỉ route ẩn danh mới được bỏ qua Authorization.");
            }
        }

        foreach (var cluster in clusters)
        {
            if (cluster.HttpRequest?.ActivityTimeout is not { } timeout || timeout <= TimeSpan.Zero || timeout > TimeSpan.FromSeconds(60))
            {
                errors.Add($"Cluster '{cluster.ClusterId}': phải đặt HttpRequest.ActivityTimeout trong khoảng (0, 60 s] (mặc định YARP 100 s).");
            }
        }

        return errors;
    }

    private static IEnumerable<string> Segments(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);
}
