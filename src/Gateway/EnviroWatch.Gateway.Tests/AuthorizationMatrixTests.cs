using System.Net;
using EnviroWatch.Gateway.Tests.Infrastructure;

namespace EnviroWatch.Gateway.Tests;

/// <summary>Ma trận vai trò × nhóm route (design §1, câu 2 và 4).</summary>
public class AuthorizationMatrixTests : IClassFixture<AuthorizationMatrixTests.Fixture>
{
    private readonly Fixture _f;

    public AuthorizationMatrixTests(Fixture f)
    {
        _f = f;
    }

    public sealed class Fixture : IDisposable
    {
        public GatewayFactory Factory { get; } = new();

        public void Dispose() => Factory.Dispose();
    }

    /// <summary>Một đại diện mỗi nhóm; kỳ vọng cho (ẩn danh, user, developer, admin).</summary>
    public static TheoryData<string, string, int, int, int, int> Matrix => new()
    {
        { "GET", "/api/environmental/map", 200, 200, 200, 200 },
        { "GET", "/api/environmental/regions/hanoi/history?metric=aqi", 200, 200, 200, 200 },
        { "GET", "/api/identity/alert-rules", 200, 200, 200, 200 },
        { "POST", "/api/identity/auth/login", 200, 200, 200, 200 },
        { "GET", "/api/identity/me", 401, 200, 200, 200 },
        { "PUT", "/api/identity/me/subscriptions/hanoi", 401, 200, 200, 200 },
        { "POST", "/api/identity/me/password", 401, 200, 200, 200 },
        { "GET", "/api/identity/me/api-keys", 401, 403, 200, 200 },
        { "DELETE", "/api/identity/me/api-keys/0b1c2d3e-0000-4000-8000-000000000001", 401, 403, 200, 200 },
        { "GET", "/api/identity/admin/users", 401, 403, 403, 200 },
        { "POST", "/api/identity/admin/users/0b1c2d3e-0000-4000-8000-000000000002/disable", 401, 403, 403, 200 },
        { "PUT", "/api/identity/admin/users/0b1c2d3e-0000-4000-8000-000000000002/role", 401, 403, 403, 200 },
        { "GET", "/api/notifications", 401, 200, 200, 200 },
        { "GET", "/api/notifications/unread-count", 401, 200, 200, 200 },
        { "POST", "/api/notifications/read-all", 401, 200, 200, 200 },
        { "POST", "/api/notifications/0b1c2d3e-0000-4000-8000-000000000003/read", 401, 200, 200, 200 },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Each_role_gets_exactly_the_expected_status(string method, string path, int anonymous, int user, int developer, int admin)
    {
        var client = _f.Factory.Client();
        var expected = new[] { (null as string, anonymous), ("user", user), ("developer", developer), ("admin", admin) };
        foreach (var (role, status) in expected)
        {
            var before = _f.Factory.Stub.Requests.Count;
            var response = await client.Send(new HttpMethod(method), path, role is null ? null : _f.Factory.Token(role));
            Assert.True(status == (int)response.StatusCode, $"{role ?? "anonymous"} {method} {path}: expected {status}, got {(int)response.StatusCode}");
            Assert.Equal(status == 200 ? before + 1 : before, _f.Factory.Stub.Requests.Count);
            if (status == 403)
            {
                Assert.Equal("forbidden", await response.ProblemCode());
            }
        }
    }

    /// <summary>Câu 4: credential sai trên route ẩn danh → 401, không lặng lẽ hạ xuống ẩn danh.</summary>
    [Theory]
    [InlineData("/api/environmental/map")]
    [InlineData("/api/identity/alert-rules")]
    public async Task Invalid_token_on_an_anonymous_route_is_401(string path)
    {
        var expired = TokenForge.Sign(_f.Factory.SigningKey, TokenForge.Claims(), TestData.Now.AddHours(-1));
        var before = _f.Factory.Stub.Requests.Count;
        var response = await _f.Factory.Client().Get(path, expired);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(before, _f.Factory.Stub.Requests.Count);
    }

    /// <summary>Các route /auth/* bỏ qua Authorization: Vue refresh với token đã hết hạn là ca bình thường.</summary>
    [Theory]
    [InlineData("/api/identity/auth/refresh")]
    [InlineData("/api/identity/auth/logout")]
    [InlineData("/api/identity/auth/login")]
    [InlineData("/api/identity/auth/register")]
    public async Task Auth_routes_ignore_an_expired_bearer_token(string path)
    {
        var expired = TokenForge.Sign(_f.Factory.SigningKey, TokenForge.Claims(), TestData.Now.AddHours(-1));
        var response = await _f.Factory.Client().Send(HttpMethod.Post, path, expired);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/notifications")]
    [InlineData("GET", "/api/notifications/unread-count")]
    [InlineData("POST", "/api/notifications/read-all")]
    [InlineData("POST", "/api/notifications/0b1c2d3e-0000-4000-8000-000000000003/read")]
    public async Task Notification_routes_refuse_bad_tokens_and_api_keys_without_forwarding(string method, string path)
    {
        var client = _f.Factory.Client();
        var http = new HttpMethod(method);
        var expired = TokenForge.Sign(_f.Factory.SigningKey, TokenForge.Claims(), TestData.Now.AddHours(-1));
        var forged = TokenForge.Sign(TestData.NewSigningKey(), TokenForge.Claims(), TestData.Now);
        var before = _f.Factory.Stub.Requests.Count;

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Send(http, path, expired)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Send(http, path, forged)).StatusCode);

        var withKey = await client.Send(http, path, apiKey: "ewk_aaaaaaaaaaaa_" + new string('b', 43));
        Assert.Equal(HttpStatusCode.Unauthorized, withKey.StatusCode);
        Assert.Equal("credential-not-accepted", await withKey.ProblemCode());

        Assert.Equal(before, _f.Factory.Stub.Requests.Count);
    }

    [Theory]
    [InlineData("DELETE", "/api/notifications")]
    [InlineData("POST", "/api/notifications")]
    [InlineData("POST", "/api/notifications/unread-count")]
    [InlineData("GET", "/api/notifications/read-all")]
    [InlineData("GET", "/api/notifications/0b1c2d3e-0000-4000-8000-000000000003/read")]
    [InlineData("GET", "/api/notifications/0b1c2d3e-0000-4000-8000-000000000003")]
    [InlineData("GET", "/api/notifications/health")]
    [InlineData("GET", "/api/notifications/internal/anything")]
    [InlineData("POST", "/api/notifications/a/b/read")]
    public async Task Undeclared_notification_paths_and_methods_are_404_without_forwarding(string method, string path)
    {
        var before = _f.Factory.Stub.Requests.Count;
        var response = await _f.Factory.Client().Send(new HttpMethod(method), path, _f.Factory.Token());
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(before, _f.Factory.Stub.Requests.Count);
    }

    [Theory]
    [InlineData("GET", "/api/notifications?limit=2&cursor=abc&unread=true", "/api/v1/notifications?limit=2&cursor=abc&unread=true")]
    [InlineData("GET", "/api/notifications/unread-count", "/api/v1/notifications/unread-count")]
    [InlineData("POST", "/api/notifications/read-all", "/api/v1/notifications/read-all")]
    [InlineData("POST", "/api/notifications/0b1c2d3e-0000-4000-8000-000000000003/read", "/api/v1/notifications/0b1c2d3e-0000-4000-8000-000000000003/read")]
    public async Task Notification_routes_reach_the_internal_path(string method, string path, string expected)
    {
        await _f.Factory.Client().Send(new HttpMethod(method), path, _f.Factory.Token());
        Assert.Equal(expected, _f.Factory.Stub.Last.PathAndQuery);
    }

    /// <summary>Gateway lọc vai trò bằng claim; Identity kiểm lại bằng DB (bất biến §3). Token user không mở được route developer.</summary>
    [Fact]
    public async Task Api_keys_are_never_accepted_on_identity_routes_even_for_admins()
    {
        var response = await _f.Factory.Client().Send(HttpMethod.Get, "/api/identity/me/api-keys", apiKey: "ewk_aaaaaaaaaaaa_" + new string('b', 43));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("credential-not-accepted", await response.ProblemCode());
    }
}
