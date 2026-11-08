using System.Net;
using Microsoft.AspNetCore.Http;
using EnviroWatch.Gateway.Hosting;
using EnviroWatch.Gateway.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Yarp.ReverseProxy.Configuration;

namespace EnviroWatch.Gateway.Tests;

/// <summary>Allowlist (design §1, quyết định câu 1): đúng đích, đúng method; mọi thứ khác 404 giống hệt nhau và KHÔNG tới đích.</summary>
public class RouteTableTests : IClassFixture<RouteTableTests.Fixture>
{
    private readonly Fixture _f;

    public RouteTableTests(Fixture f)
    {
        _f = f;
    }

    public sealed class Fixture : IDisposable
    {
        public GatewayFactory Factory { get; } = new();

        public string Admin { get; }

        public Fixture()
        {
            Admin = Factory.Token("admin");
        }

        public void Dispose() => Factory.Dispose();
    }

    /// <summary>(method, đường công khai, đường nội bộ kỳ vọng). Token admin thỏa mọi policy.</summary>
    public static TheoryData<string, string, string> Allowed => new()
    {
        { "GET", "/api/environmental/regions", "/api/v1/regions" },
        { "GET", "/api/environmental/metrics", "/api/v1/metrics" },
        { "GET", "/api/environmental/regions/hanoi/current", "/api/v1/regions/hanoi/current" },
        { "GET", "/api/environmental/regions/hanoi/history?metric=pm25&hours=24", "/api/v1/regions/hanoi/history?metric=pm25&hours=24" },
        { "GET", "/api/environmental/map", "/api/v1/map" },
        { "GET", "/api/environmental/fires", "/api/v1/fires" },
        { "POST", "/api/identity/auth/register", "/api/v1/auth/register" },
        { "POST", "/api/identity/auth/login", "/api/v1/auth/login" },
        { "POST", "/api/identity/auth/refresh", "/api/v1/auth/refresh" },
        { "POST", "/api/identity/auth/logout", "/api/v1/auth/logout" },
        { "GET", "/api/identity/alert-rules", "/api/v1/alert-rules" },
        { "GET", "/api/identity/me", "/api/v1/me" },
        { "PATCH", "/api/identity/me", "/api/v1/me" },
        { "POST", "/api/identity/me/password", "/api/v1/me/password" },
        { "GET", "/api/identity/me/subscriptions", "/api/v1/me/subscriptions" },
        { "PUT", "/api/identity/me/subscriptions/hcmc", "/api/v1/me/subscriptions/hcmc" },
        { "DELETE", "/api/identity/me/subscriptions/hcmc", "/api/v1/me/subscriptions/hcmc" },
        { "GET", "/api/identity/me/api-keys", "/api/v1/me/api-keys" },
        { "POST", "/api/identity/me/api-keys", "/api/v1/me/api-keys" },
        { "DELETE", "/api/identity/me/api-keys/0b1c2d3e-0000-4000-8000-000000000001", "/api/v1/me/api-keys/0b1c2d3e-0000-4000-8000-000000000001" },
        { "GET", "/api/identity/admin/users?page=2&pageSize=10", "/api/v1/admin/users?page=2&pageSize=10" },
        { "POST", "/api/identity/admin/users/0b1c2d3e-0000-4000-8000-000000000002/disable", "/api/v1/admin/users/0b1c2d3e-0000-4000-8000-000000000002/disable" },
        { "POST", "/api/identity/admin/users/0b1c2d3e-0000-4000-8000-000000000002/enable", "/api/v1/admin/users/0b1c2d3e-0000-4000-8000-000000000002/enable" },
        { "PUT", "/api/identity/admin/users/0b1c2d3e-0000-4000-8000-000000000002/role", "/api/v1/admin/users/0b1c2d3e-0000-4000-8000-000000000002/role" },
    };

    [Theory]
    [MemberData(nameof(Allowed))]
    public async Task Declared_endpoint_reaches_the_right_internal_path(string method, string publicPath, string internalPath)
    {
        var before = _f.Factory.Stub.Requests.Count;
        var response = await _f.Factory.Client().Send(new HttpMethod(method), publicPath, _f.Admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = _f.Factory.Stub.Requests.Skip(before).Single();
        Assert.Equal(method, sent.Method);
        Assert.Equal(internalPath, sent.PathAndQuery);
        Assert.Equal(publicPath.StartsWith("/api/identity", StringComparison.Ordinal) ? "identity-api:8080" : "environmental-api:8080", sent.Authority);
    }

    /// <summary>Đường lạ, đường nội bộ, health của service, method sai, biến thể vượt thư mục: cùng 404, thân giống hệt, đích không nhận gì.</summary>
    public static TheoryData<string, string> Refused => new()
    {
        { "GET", "/api/identity/internal/api-keys/introspect" },
        { "POST", "/api/identity/internal/api-keys/introspect" },
        { "POST", "/internal/api-keys/introspect" },
        { "GET", "/api/identity/health" },
        { "GET", "/api/environmental/health" },
        { "GET", "/api/identity/api/v1/me" },
        { "GET", "/api/environmental/api/v1/regions" },
        { "GET", "/api/identity" },
        { "GET", "/api/identity/" },
        { "GET", "/api/identity/me/subscriptions/hanoi/extra" },
        { "GET", "/api/identity/me/api-keys/x/y" },
        { "GET", "/api/environmental/regions/hanoi" },
        { "GET", "/api/environmental/regions/hanoi/current/x" },
        { "GET", "/api/other/x" },
        { "GET", "/favicon.ico" },
        { "GET", "/api/identity/me/..%2F..%2Finternal" },
        { "GET", "/api/identity/me/%2e%2e/internal" },
        { "PUT", "/api/identity/me/subscriptions/%2e%2e" },
        { "PUT", "/api/identity/me/subscriptions/." },
        { "GET", "/api/environmental/regions/%2e%2e/current" },
        { "POST", "/api/environmental/regions" },
        { "DELETE", "/api/environmental/map" },
        { "GET", "/api/identity/auth/login" },
        { "PUT", "/api/identity/auth/register" },
        { "DELETE", "/api/identity/me" },
        { "POST", "/api/identity/admin/users" },
        { "GET", "/api/identity/admin/users/0b1c2d3e-0000-4000-8000-000000000002/role" },
        { "TRACE", "/api/environmental/regions" },
        { "OPTIONS", "/api/environmental/regions" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task Undeclared_request_is_404_identical_and_never_forwarded(string method, string path)
    {
        var client = _f.Factory.Client();
        var reference = await client.Send(HttpMethod.Get, "/definitely/not/a/route", _f.Admin);
        var before = _f.Factory.Stub.Requests.Count;

        var response = await client.Send(new HttpMethod(method), path, _f.Admin);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(await reference.BodyWithoutTraceId(), await response.BodyWithoutTraceId());
        Assert.Equal(before, _f.Factory.Stub.Requests.Count);
    }

    /// <summary>
    /// HttpClient tự rút gọn "." / ".." TRƯỚC khi gửi, nên các ca trên không bao giờ đưa được biến route ".." tới Gateway. Gửi đường THÔ qua
    /// TestServer: không có chặn riêng thì /me/subscriptions/.. sẽ tới đích thành /api/v1/me (một endpoint KHÁC đường đã khai báo).
    /// </summary>
    [Theory]
    [InlineData("PUT", "/api/identity/me/subscriptions/..")]
    [InlineData("DELETE", "/api/identity/me/subscriptions/.")]
    [InlineData("POST", "/api/identity/admin/users/../role")]
    [InlineData("GET", "/api/environmental/regions/../current")]
    [InlineData("DELETE", "/api/identity/me/api-keys/..")]
    public async Task Raw_dot_segment_route_values_are_404_and_never_forwarded(string method, string rawPath)
    {
        var before = _f.Factory.Stub.Requests.Count;
        var ctx = await _f.Factory.Server.SendAsync(c =>
        {
            c.Request.Method = method;
            c.Request.Path = rawPath;
            c.Request.Headers.Authorization = "Bearer " + _f.Admin;
        });

        Assert.Equal(StatusCodes.Status404NotFound, ctx.Response.StatusCode);
        Assert.Equal(before, _f.Factory.Stub.Requests.Count);
    }

    [Fact]
    public async Task Unknown_paths_are_404_even_with_bad_or_mixed_credentials()
    {
        var client = _f.Factory.Client();
        var withJunk = HttpExtensions.Request(HttpMethod.Get, "/api/identity/internal/api-keys/introspect", token: "junk", apiKey: "ewk_junk");
        var response = await client.SendAsync(withJunk);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Gateway_own_endpoints_answer_without_forwarding()
    {
        var client = _f.Factory.Client();
        var before = _f.Factory.Stub.Requests.Count;
        Assert.Equal(HttpStatusCode.OK, (await client.Get("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.Get("/")).StatusCode);
        Assert.Equal(before, _f.Factory.Stub.Requests.Count);
    }

    // ---------- bảng route trong appsettings.json THẬT ----------

    private static (IReadOnlyList<RouteConfig> Routes, IReadOnlyList<ClusterConfig> Clusters) RealConfig()
    {
        var config = new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory).AddJsonFile("appsettings.json").Build();
        var section = config.GetSection("ReverseProxy");
        var routes = section.GetSection("Routes").GetChildren().Select(r =>
        {
            var match = r.GetSection("Match");
            return new RouteConfig
            {
                RouteId = r.Key,
                ClusterId = r["ClusterId"],
                AuthorizationPolicy = r["AuthorizationPolicy"],
                RateLimiterPolicy = r["RateLimiterPolicy"],
                Match = new RouteMatch { Path = match["Path"], Methods = match.GetSection("Methods").Get<string[]>() },
                Metadata = r.GetSection("Metadata").GetChildren().ToDictionary(m => m.Key, m => m.Value!),
                Transforms = r.GetSection("Transforms").GetChildren().Select(t => (IReadOnlyDictionary<string, string>)t.GetChildren().ToDictionary(x => x.Key, x => x.Value!)).ToList(),
            };
        }).ToList();
        var clusters = section.GetSection("Clusters").GetChildren().Select(c => new ClusterConfig
        {
            ClusterId = c.Key,
            HttpRequest = new Yarp.ReverseProxy.Forwarder.ForwarderRequestConfig { ActivityTimeout = c.GetSection("HttpRequest").GetValue<TimeSpan?>("ActivityTimeout") },
        }).ToList();
        return (routes, clusters);
    }

    [Fact]
    public void Real_route_table_passes_the_startup_rules_and_has_exactly_the_documented_routes()
    {
        var (routes, clusters) = RealConfig();
        Assert.Empty(RouteTableValidator.Validate(routes, clusters));
        Assert.Equal(25, routes.Count);
        Assert.Equal(6, routes.Count(r => RouteFacts.From(r).AcceptsApiKey));
        Assert.Equal(4, routes.Count(r => RouteFacts.From(r).IgnoresAuthorizationHeader));
    }

    /// <summary>Bất biến design §3: route cần đăng nhập ⇒ cluster tự kiểm JWT. Gateway không bao giờ là lớp kiểm duy nhất.</summary>
    [Fact]
    public void Every_route_that_needs_a_login_targets_a_cluster_that_verifies_the_token_itself()
    {
        var (routes, _) = RealConfig();
        Assert.All(routes.Where(r => r.AuthorizationPolicy != "anonymous"), r => Assert.Contains(r.ClusterId!, RouteFacts.SelfAuthenticatingClusters));
    }

    [Fact]
    public void Self_authenticating_clusters_are_exactly_identity_and_notification()
    {
        Assert.Equal(
            new[] { "identity-cluster", "notification-cluster" },
            RouteFacts.SelfAuthenticatingClusters.Order(StringComparer.Ordinal));
    }

    /// <summary>Nói rõ route nào tới cluster nào: chuyển nhầm một route sang service khác thì đỏ.</summary>
    [Fact]
    public void Route_families_go_to_their_own_cluster()
    {
        var (routes, _) = RealConfig();
        Assert.All(routes, r =>
        {
            var expected = r.RouteId.Split('-')[0] switch
            {
                "env" => RouteFacts.EnvironmentalCluster,
                "id" => RouteFacts.IdentityCluster,
                "notif" => RouteFacts.NotificationCluster,
                _ => throw new InvalidOperationException(r.RouteId),
            };
            Assert.Equal(expected, r.ClusterId);
        });
        Assert.Equal(4, routes.Count(r => r.ClusterId == RouteFacts.NotificationCluster));
    }

    public static TheoryData<string, string, string, string> NotificationRoutes => new()
    {
        { "notif-list", "GET", "/api/notifications", "/api/v1/notifications" },
        { "notif-unread-count", "GET", "/api/notifications/unread-count", "/api/v1/notifications/unread-count" },
        { "notif-read", "POST", "/api/notifications/{id}/read", "/api/v1/notifications/{id}/read" },
        { "notif-read-all", "POST", "/api/notifications/read-all", "/api/v1/notifications/read-all" },
    };

    [Theory]
    [MemberData(nameof(NotificationRoutes))]
    public void Notification_routes_are_declared_exactly(string id, string method, string path, string pattern)
    {
        var (routes, _) = RealConfig();
        var route = routes.Single(r => r.RouteId == id);
        Assert.Equal(new[] { method }, route.Match.Methods);
        Assert.Equal(path, route.Match.Path);
        Assert.Equal(pattern, route.Transforms!.Single()["PathPattern"]);
        Assert.Equal("gateway-user", route.AuthorizationPolicy);
        Assert.Equal("account", route.RateLimiterPolicy);
        Assert.False(RouteFacts.From(route).AcceptsApiKey);
        Assert.False(RouteFacts.From(route).IgnoresAuthorizationHeader);
    }

    public static TheoryData<string, Func<RouteConfig, RouteConfig>> BrokenNotificationRoutes => new()
    {
        { "phải cần đăng nhập", r => r with { AuthorizationPolicy = "anonymous" } },
        { "API key", r => r with { AuthorizationPolicy = "anonymous", Metadata = new Dictionary<string, string> { [RouteFacts.ApiKeyMetadata] = RouteFacts.Allowed } } },
        { "API key", r => r with { Metadata = new Dictionary<string, string> { [RouteFacts.ApiKeyMetadata] = RouteFacts.Allowed } } },
        { "bỏ qua Authorization", r => r with { Metadata = new Dictionary<string, string> { [RouteFacts.AuthorizationHeaderMetadata] = RouteFacts.Ignored } } },
    };

    [Theory]
    [MemberData(nameof(BrokenNotificationRoutes))]
    public void A_notification_route_that_opens_up_refuses_startup(string expectedInMessage, Func<RouteConfig, RouteConfig> breakIt)
    {
        var (routes, clusters) = RealConfig();
        var broken = routes.Select(r => r.RouteId == "notif-list" ? breakIt(r) : r).ToList();

        var errors = RouteTableValidator.Validate(broken, clusters);

        Assert.Contains(errors, e => e.Contains("notif-list", StringComparison.Ordinal) && e.Contains(expectedInMessage, StringComparison.Ordinal));
    }

    [Fact]
    public void A_login_route_pointed_at_a_cluster_outside_the_set_refuses_startup()
    {
        var (routes, clusters) = RealConfig();
        var broken = routes.Select(r => r.RouteId == "notif-list" ? r with { ClusterId = RouteFacts.EnvironmentalCluster } : r).ToList();

        Assert.Contains(RouteTableValidator.Validate(broken, clusters), e => e.Contains("notif-list", StringComparison.Ordinal) && e.Contains("tự kiểm JWT", StringComparison.Ordinal));
    }

    public static TheoryData<string, Func<RouteConfig, RouteConfig>> BrokenRoutes => new()
    {
        { "catch-all", r => r with { Match = r.Match with { Path = "/api/environmental/{**catch-all}" } } },
        { "Match.Methods", r => r with { Match = r.Match with { Methods = null } } },
        { "AuthorizationPolicy", r => r with { AuthorizationPolicy = null } },
        { "AuthorizationPolicy", r => r with { AuthorizationPolicy = "default" } },
        { "RateLimiterPolicy", r => r with { RateLimiterPolicy = null } },
        { "RateLimiterPolicy", r => r with { RateLimiterPolicy = "disable" } },
        { "tự kiểm JWT", r => r with { AuthorizationPolicy = "gateway-user" } },
        { "PathPattern", r => r with { Transforms = [new Dictionary<string, string> { ["PathPattern"] = "/internal/api-keys/introspect" }] } },
        { "PathPattern", r => r with { Transforms = [] } },
        { "internal", r => r with { Match = r.Match with { Path = "/api/environmental/internal/regions" } } },
        { "ClusterId", r => r with { ClusterId = "nowhere" } },
    };

    [Theory]
    [MemberData(nameof(BrokenRoutes))]
    public void A_route_that_breaks_the_allowlist_rules_refuses_startup(string expectedInMessage, Func<RouteConfig, RouteConfig> breakIt)
    {
        var (routes, clusters) = RealConfig();
        var broken = routes.Select(r => r.RouteId == "env-regions" ? breakIt(r) : r).ToList();

        var errors = RouteTableValidator.Validate(broken, clusters);

        Assert.Contains(errors, e => e.Contains("env-regions", StringComparison.Ordinal) && e.Contains(expectedInMessage, StringComparison.Ordinal));
    }

    [Fact]
    public void Api_key_on_an_identity_route_or_a_missing_cluster_timeout_refuses_startup()
    {
        var (routes, clusters) = RealConfig();
        var apiKeyOnIdentity = routes.Select(r => r.RouteId == "id-alert-rules"
            ? r with { Metadata = new Dictionary<string, string> { [RouteFacts.ApiKeyMetadata] = RouteFacts.Allowed } }
            : r).ToList();
        Assert.Contains(RouteTableValidator.Validate(apiKeyOnIdentity, clusters), e => e.Contains("id-alert-rules", StringComparison.Ordinal));

        var noTimeout = clusters.Select(c => c with { HttpRequest = null }).ToList();
        Assert.Equal(3, RouteTableValidator.Validate(routes, noTimeout).Count(e => e.Contains("ActivityTimeout", StringComparison.Ordinal)));
    }
}
