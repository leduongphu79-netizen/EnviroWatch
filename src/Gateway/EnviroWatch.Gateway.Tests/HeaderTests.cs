using System.Net;
using EnviroWatch.Gateway.Hosting;
using EnviroWatch.Gateway.Tests.Infrastructure;

namespace EnviroWatch.Gateway.Tests;

/// <summary>Header vào / ra (design §6, quyết định câu 10–11) và kiểm hình dạng credential (§8.4).</summary>
public class HeaderTests : IClassFixture<HeaderTests.Fixture>
{
    private readonly Fixture _f;

    public HeaderTests(Fixture f)
    {
        _f = f;
    }

    public sealed class Fixture : IDisposable
    {
        public GatewayFactory Factory { get; } = new();

        public void Dispose() => Factory.Dispose();
    }

    private static readonly string[] Spoofed =
    [
        "X-User-Id", "X-User-Role", "x-internal-key", "X-Internal-Caller", "X-Gateway-Verified", "X-Auth-User", "X-Forwarded-For",
        "X-Forwarded-Host", "X-Forwarded-Proto-Fake", "Forwarded", "X-Real-IP", "X-Client-IP", "X-Original-For", "X-Original-URL", "Cookie",
    ];

    [Theory]
    [InlineData("/api/identity/me")]
    [InlineData("/api/environmental/map")]
    public async Task Client_supplied_internal_and_forwarding_headers_never_reach_the_service(string path)
    {
        var request = HttpExtensions.Request(HttpMethod.Get, path, _f.Factory.Token("admin"));
        foreach (var h in Spoofed)
        {
            request.Headers.TryAddWithoutValidation(h, "spoofed-value");
        }

        Assert.Equal(HttpStatusCode.OK, (await _f.Factory.Client().SendAsync(request)).StatusCode);
        var sent = _f.Factory.Stub.Last;
        // YARP tự đặt X-Forwarded-For / X-Forwarded-Host từ IP / Host thật: tên còn, giá trị giả thì không (kiểm ngay dưới).
        foreach (var h in Spoofed.Where(h => h is not "X-Forwarded-For" and not "X-Forwarded-Host"))
        {
            Assert.False(sent.Has(h), $"{h} reached the service");
        }

        Assert.DoesNotContain(sent.Headers, kv => kv.Value.Any(v => v.Contains("spoofed-value", StringComparison.Ordinal)));
        Assert.Equal(GatewayFactory.DefaultRemoteIp, sent.Header("X-Forwarded-For"));
    }

    [Fact]
    public void Strip_rules_cover_prefixes_case_insensitively_and_keep_normal_headers()
    {
        Assert.True(HeaderSanitizerMiddleware.IsStripped("x-user-anything"));
        Assert.True(HeaderSanitizerMiddleware.IsStripped("X-INTERNAL-KEY"));
        Assert.True(HeaderSanitizerMiddleware.IsStripped("forwarded"));
        Assert.False(HeaderSanitizerMiddleware.IsStripped("Authorization"));
        Assert.False(HeaderSanitizerMiddleware.IsStripped("Content-Type"));
        Assert.False(HeaderSanitizerMiddleware.IsStripped("X-Request-Id"));
        Assert.False(HeaderSanitizerMiddleware.IsStripped("X-Api-Key"));
    }

    [Fact]
    public async Task Authorization_goes_to_identity_but_not_to_environmental()
    {
        var token = _f.Factory.Token();
        await _f.Factory.Client().Get("/api/identity/me", token);
        Assert.Equal("Bearer " + token, _f.Factory.Stub.Last.Header("Authorization"));

        await _f.Factory.Client().Get("/api/environmental/map", token);
        Assert.False(_f.Factory.Stub.Last.Has("Authorization"));
    }

    /// <summary>Notification tự kiểm JWT (cổng service gọi thẳng được ở dev), nên phải nhận token; hai chiều với ca Environmental ở trên.</summary>
    [Theory]
    [InlineData("GET", "/api/notifications")]
    [InlineData("GET", "/api/notifications/unread-count")]
    [InlineData("POST", "/api/notifications/read-all")]
    [InlineData("POST", "/api/notifications/0b1c2d3e-0000-4000-8000-000000000001/read")]
    public async Task Authorization_goes_to_notification(string method, string path)
    {
        var token = _f.Factory.Token();
        await _f.Factory.Client().Send(new HttpMethod(method), path, token);
        Assert.Equal("Bearer " + token, _f.Factory.Stub.Last.Header("Authorization"));
    }

    [Fact]
    public async Task Identity_headers_from_the_client_never_reach_notification()
    {
        var request = HttpExtensions.Request(HttpMethod.Get, "/api/notifications", _f.Factory.Token());
        request.Headers.TryAddWithoutValidation("X-User-Id", "0b1c2d3e-0000-4000-8000-000000000099");
        request.Headers.TryAddWithoutValidation("X-Auth-User", "someone");
        request.Headers.TryAddWithoutValidation("X-Gateway-User", "someone");

        await _f.Factory.Client().SendAsync(request);

        var sent = _f.Factory.Stub.Last;
        Assert.False(sent.Has("X-User-Id"));
        Assert.False(sent.Has("X-Auth-User"));
        Assert.False(sent.Has("X-Gateway-User"));
    }

    [Theory]
    [InlineData("abc-123_DEF.9", true)]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123", true)]
    [InlineData("01234567890123456789012345678901234567890123456789012345678901234", false)]
    [InlineData("has space", false)]
    [InlineData("semi;colon", false)]
    [InlineData("đ", false)]
    [InlineData("", false)]
    public async Task Request_id_is_kept_only_when_safe_otherwise_regenerated(string incoming, bool kept)
    {
        var request = HttpExtensions.Request(HttpMethod.Get, "/api/environmental/map");
        request.Headers.TryAddWithoutValidation("X-Request-Id", incoming);
        var response = await _f.Factory.Client().SendAsync(request);

        var returned = response.Headers.GetValues("X-Request-Id").Single();
        Assert.Equal(returned, _f.Factory.Stub.Last.Header("X-Request-Id"));
        if (kept)
        {
            Assert.Equal(incoming, returned);
        }
        else
        {
            Assert.Matches("^[0-9a-f]{32}$", returned);
        }
    }

    [Fact]
    public async Task Request_id_is_also_the_trace_id_of_gateway_problems()
    {
        var request = HttpExtensions.Request(HttpMethod.Get, "/nope");
        request.Headers.TryAddWithoutValidation("X-Request-Id", "trace-me-42");
        var response = await _f.Factory.Client().SendAsync(request);
        Assert.Contains("\"traceId\":\"trace-me-42\"", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Proxied_response_loses_server_and_internal_headers_and_gains_security_headers()
    {
        var response = await _f.Factory.Client().Get("/api/environmental/map");

        Assert.False(response.Headers.Contains("Server"));
        Assert.False(response.Headers.Contains("X-Powered-By"));
        Assert.False(response.Headers.Contains("X-Internal-Trace"));
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
    }

    /// <summary>Quyết định bổ sung §14: CSP chỉ cho route proxy API.</summary>
    [Theory]
    [InlineData("/health")]
    [InlineData("/")]
    [InlineData("/nope")]
    public async Task Csp_is_not_applied_outside_proxied_api_routes(string path)
    {
        var response = await _f.Factory.Client().Get(path);
        Assert.False(response.Headers.Contains("Content-Security-Policy"));
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task Gateway_problems_are_not_cacheable()
    {
        var response = await _f.Factory.Client().Get("/nope");
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    // ---------- hình dạng credential (§8.4) — Tầng 1: Tầng 2 tắt ----------

    private static readonly string FakeKey = "ewk_abcdefghijkl_" + new string('A', 43);

    [Fact]
    public async Task Bearer_and_api_key_together_are_400_and_not_forwarded()
    {
        var before = _f.Factory.Stub.Requests.Count;
        var response = await _f.Factory.Client().Send(HttpMethod.Get, "/api/environmental/map", _f.Factory.Token(), apiKey: FakeKey);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ambiguous-credentials", await response.ProblemCode());
        Assert.Equal(before, _f.Factory.Stub.Requests.Count);
    }

    [Fact]
    public async Task Two_api_key_headers_are_400()
    {
        var request = HttpExtensions.Request(HttpMethod.Get, "/api/environmental/map");
        request.Headers.TryAddWithoutValidation("X-Api-Key", [FakeKey, FakeKey]);
        var response = await _f.Factory.Client().SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid-credential-headers", await response.ProblemCode());
    }

    [Fact]
    public async Task Api_key_on_an_identity_route_is_401_credential_not_accepted()
    {
        var response = await _f.Factory.Client().Send(HttpMethod.Get, "/api/identity/alert-rules", apiKey: FakeKey);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("credential-not-accepted", await response.ProblemCode());
    }

    /// <summary>Quyết định câu 14/18: INTERNAL_API_KEY rỗng = Tầng 2 tắt → 503, không coi như ẩn danh, không chuyển tiếp.</summary>
    [Fact]
    public async Task Api_key_while_tier_2_is_disabled_is_503_and_not_forwarded()
    {
        var before = _f.Factory.Stub.Requests.Count;
        var response = await _f.Factory.Client().Send(HttpMethod.Get, "/api/environmental/map", apiKey: FakeKey);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("service-unavailable", await response.ProblemCode());
        Assert.Equal(before, _f.Factory.Stub.Requests.Count);
    }
}
