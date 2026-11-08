using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Model;

namespace EnviroWatch.Gateway.Hosting;

/// <summary>
/// Những gì Gateway cần biết về route YARP đã khớp, đọc từ <c>Metadata</c> của route trong <c>appsettings.json</c>. <c>null</c> = request
/// không khớp route proxy nào (health, <c>/</c>, đường lạ → fallback 404).
/// </summary>
public sealed record RouteFacts(string RouteId, string ClusterId, string AuthorizationPolicy, bool AcceptsApiKey, bool IgnoresAuthorizationHeader)
{
    public const string IdentityCluster = "identity-cluster";
    public const string EnvironmentalCluster = "environmental-cluster";
    public const string NotificationCluster = "notification-cluster";

    /// <summary>
    /// Cluster mà service TỰ kiểm JWT (cùng tham số, có test đối chiếu) và không tin header danh tính: route cần đăng nhập chỉ được trỏ tới đây, và chỉ tới đây <c>Authorization</c>
    /// mới được chuyển tiếp (design §3, notification-api-design §6.3). Hằng trong mã, không phải cấu hình: thêm cluster phải sửa mã + test, ai sửa <c>appsettings.json</c> không làm yếu được bất biến.
    /// </summary>
    public static IReadOnlySet<string> SelfAuthenticatingClusters { get; } = new HashSet<string>(StringComparer.Ordinal) { IdentityCluster, NotificationCluster };

    /// <summary>Route chấp nhận <c>X-Api-Key</c> (chỉ dữ liệu Environmental, design §1).</summary>
    public const string ApiKeyMetadata = "Gateway.ApiKey";

    /// <summary>Route bỏ qua <c>Authorization</c> khi xác thực (các <c>/auth/*</c>: refresh mang token hết hạn là ca bình thường, §2.4).</summary>
    public const string AuthorizationHeaderMetadata = "Gateway.AuthorizationHeader";

    public const string Allowed = "allowed";
    public const string Ignored = "ignored";

    public static RouteFacts? For(HttpContext ctx)
    {
        var route = ctx.GetEndpoint()?.Metadata.GetMetadata<RouteModel>();
        return route is null ? null : From(route.Config);
    }

    public static RouteFacts From(RouteConfig config) => new(
        config.RouteId,
        config.ClusterId ?? string.Empty,
        config.AuthorizationPolicy ?? string.Empty,
        HasMetadata(config, ApiKeyMetadata, Allowed),
        HasMetadata(config, AuthorizationHeaderMetadata, Ignored));

    private static bool HasMetadata(RouteConfig config, string key, string value) =>
        config.Metadata is not null && config.Metadata.TryGetValue(key, out var v) && string.Equals(v, value, StringComparison.Ordinal);
}
