using System.Net;
using EnviroWatch.Gateway.Tests.Infrastructure;

namespace EnviroWatch.Gateway.Tests;

/// <summary>CORS (design §5, quyết định câu 9): origin từ cấu hình, không credentials, không X-Api-Key từ trình duyệt.</summary>
public class CorsTests : IClassFixture<CorsTests.Fixture>
{
    private readonly Fixture _f;

    public CorsTests(Fixture f)
    {
        _f = f;
    }

    public sealed class Fixture : IDisposable
    {
        public GatewayFactory Factory { get; } = new();

        public void Dispose() => Factory.Dispose();
    }

    private static HttpRequestMessage Preflight(string path, string origin, string method = "POST", string headers = "authorization,content-type")
    {
        var r = new HttpRequestMessage(HttpMethod.Options, path);
        r.Headers.TryAddWithoutValidation("Origin", origin);
        r.Headers.TryAddWithoutValidation("Access-Control-Request-Method", method);
        r.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", headers);
        return r;
    }

    private static string? Header(HttpResponseMessage r, string name) =>
        r.Headers.TryGetValues(name, out var v) ? string.Join(",", v) : null;

    [Fact]
    public async Task Preflight_from_the_dev_origin_is_answered_by_the_gateway_without_credentials()
    {
        var before = _f.Factory.Stub.Requests.Count;
        var response = await _f.Factory.Client().SendAsync(Preflight("/api/identity/auth/login", TestData.DevOrigin));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(TestData.DevOrigin, Header(response, "Access-Control-Allow-Origin"));
        Assert.Contains("POST", Header(response, "Access-Control-Allow-Methods")!);
        Assert.Contains("authorization", Header(response, "Access-Control-Allow-Headers")!, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Header(response, "Access-Control-Allow-Credentials"));
        Assert.Equal("600", Header(response, "Access-Control-Max-Age"));
        Assert.Equal(before, _f.Factory.Stub.Requests.Count);
    }

    [Theory]
    [InlineData("http://evil.example")]
    [InlineData("http://localhost:5174")]
    [InlineData("https://localhost:5173")]
    [InlineData("null")]
    public async Task Unknown_origin_gets_no_cors_headers(string origin)
    {
        var preflight = await _f.Factory.Client().SendAsync(Preflight("/api/environmental/map", origin, "GET", "content-type"));
        Assert.Null(Header(preflight, "Access-Control-Allow-Origin"));

        var request = HttpExtensions.Request(HttpMethod.Get, "/api/environmental/map");
        request.Headers.TryAddWithoutValidation("Origin", origin);
        var actual = await _f.Factory.Client().SendAsync(request);
        Assert.Null(Header(actual, "Access-Control-Allow-Origin"));
        Assert.DoesNotContain("*", Header(actual, "Access-Control-Allow-Origin") ?? string.Empty);
    }

    [Fact]
    public async Task Browser_may_not_send_an_api_key()
    {
        var response = await _f.Factory.Client().SendAsync(Preflight("/api/environmental/map", TestData.DevOrigin, "GET", "x-api-key"));
        Assert.DoesNotContain("x-api-key", Header(response, "Access-Control-Allow-Headers") ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Actual_response_exposes_retry_after_and_request_id_to_the_browser()
    {
        var request = HttpExtensions.Request(HttpMethod.Get, "/api/environmental/map");
        request.Headers.TryAddWithoutValidation("Origin", TestData.DevOrigin);
        var response = await _f.Factory.Client().SendAsync(request);

        Assert.Equal(TestData.DevOrigin, Header(response, "Access-Control-Allow-Origin"));
        var exposed = Header(response, "Access-Control-Expose-Headers")!;
        Assert.Contains("Retry-After", exposed, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("X-Request-Id", exposed, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Error_responses_still_carry_cors_headers_so_vue_can_read_them()
    {
        var unauthorized = HttpExtensions.Request(HttpMethod.Get, "/api/identity/me");
        unauthorized.Headers.TryAddWithoutValidation("Origin", TestData.DevOrigin);
        var r401 = await _f.Factory.Client().SendAsync(unauthorized);
        Assert.Equal(HttpStatusCode.Unauthorized, r401.StatusCode);
        Assert.Equal(TestData.DevOrigin, Header(r401, "Access-Control-Allow-Origin"));

        using var limited = new GatewayFactory(new Dictionary<string, string?> { ["Gateway:RateLimiting:DataAnonymous"] = "1" });
        HttpRequestMessage Get()
        {
            var r = HttpExtensions.Request(HttpMethod.Get, "/api/environmental/map");
            r.Headers.TryAddWithoutValidation("Origin", TestData.DevOrigin);
            return r;
        }

        await limited.Client().SendAsync(Get());
        var r429 = await limited.Client().SendAsync(Get());
        Assert.Equal(HttpStatusCode.TooManyRequests, r429.StatusCode);
        Assert.Equal(TestData.DevOrigin, Header(r429, "Access-Control-Allow-Origin"));
    }

    /// <summary>Preflight bị đếm vào L1 (design §5), và 429 của L1 vẫn có header CORS.</summary>
    [Fact]
    public async Task Preflight_counts_against_the_flood_limit_and_its_429_has_cors_headers()
    {
        using var f = new GatewayFactory(new[] { "DataAnonymous", "DataUser", "DataDeveloper", "AuthStrict", "AuthToken", "Account", "Introspect" }
            .ToDictionary(k => "Gateway:RateLimiting:" + k, _ => (string?)"1")
            .Append(new KeyValuePair<string, string?>("Gateway:RateLimiting:Flood", "2"))
            .ToDictionary());
        var client = f.Client();
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(Preflight("/api/environmental/map", TestData.DevOrigin))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(Preflight("/api/environmental/map", TestData.DevOrigin))).StatusCode);

        var blocked = await client.SendAsync(Preflight("/api/environmental/map", TestData.DevOrigin));
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal(TestData.DevOrigin, Header(blocked, "Access-Control-Allow-Origin"));
        Assert.NotNull(Header(blocked, "Retry-After"));
    }

    // ---------- Vary: Origin tường minh (framework không tự thêm khi chỉ có một origin) ----------

    private static void AssertVaryOriginOnce(HttpResponseMessage response)
    {
        var vary = response.Headers.Vary.SelectMany(v => v.Split(',', StringSplitOptions.TrimEntries)).ToList();
        Assert.Single(vary, v => string.Equals(v, "Origin", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("/api/environmental/map", TestData.DevOrigin)]
    [InlineData("/api/environmental/map", "http://evil.example")]
    [InlineData("/api/environmental/map", null)]
    [InlineData("/api/identity/me", TestData.DevOrigin)]   // 401 của Gateway
    [InlineData("/api/identity/me", null)]
    [InlineData("/nope", "http://evil.example")]           // 404 của Gateway
    [InlineData("/health", null)]
    public async Task Every_response_varies_on_origin_whatever_the_origin(string path, string? origin)
    {
        var request = HttpExtensions.Request(HttpMethod.Get, path);
        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        AssertVaryOriginOnce(await _f.Factory.Client().SendAsync(request));
    }

    [Theory]
    [InlineData(TestData.DevOrigin)]
    [InlineData("http://evil.example")]
    public async Task Preflight_varies_on_origin(string origin) =>
        AssertVaryOriginOnce(await _f.Factory.Client().SendAsync(Preflight("/api/environmental/map", origin, "GET", "content-type")));

    [Fact]
    public async Task Vary_from_the_service_is_kept_and_origin_is_added_once()
    {
        using var f = new GatewayFactory();
        f.Stub.Respond = (_, _) =>
        {
            var r = StubDestination.DefaultResponse();
            r.Headers.Vary.Add("Accept-Encoding");
            return Task.FromResult(r);
        };
        var request = HttpExtensions.Request(HttpMethod.Get, "/api/environmental/map");
        request.Headers.TryAddWithoutValidation("Origin", TestData.DevOrigin);
        var response = await f.Client().SendAsync(request);

        AssertVaryOriginOnce(response);
        Assert.Contains("Accept-Encoding", response.Headers.Vary);
    }

    [Fact]
    public async Task Flood_429_varies_on_origin()
    {
        using var f = new GatewayFactory(new[] { "DataAnonymous", "DataUser", "DataDeveloper", "AuthStrict", "AuthToken", "Account", "Introspect" }
            .ToDictionary(k => "Gateway:RateLimiting:" + k, _ => (string?)"1")
            .Append(new KeyValuePair<string, string?>("Gateway:RateLimiting:Flood", "2"))
            .ToDictionary());
        var client = f.Client();
        await client.Get("/health");
        await client.Get("/health");
        var blocked = await client.Get("/health");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        AssertVaryOriginOnce(blocked);
    }

    [Fact]
    public async Task Production_default_allows_no_origin()
    {
        using var f = new GatewayFactory(new Dictionary<string, string?> { ["Gateway:Cors:AllowedOrigins:0"] = null });
        var response = await f.Client().SendAsync(Preflight("/api/environmental/map", TestData.DevOrigin, "GET", "content-type"));
        Assert.Null(Header(response, "Access-Control-Allow-Origin"));
    }
}
