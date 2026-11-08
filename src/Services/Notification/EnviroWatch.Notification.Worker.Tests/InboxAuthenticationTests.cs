using System.Net;
using System.Net.Http.Headers;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Pipeline xác thực thật qua HTTP (design §4.4, §5.2).</summary>
[Collection("inbox-api")]
public sealed class InboxAuthenticationTests
{
    private const string Path = "/api/v1/notifications/unread-count";

    private readonly InboxApiFixture _f;

    public InboxAuthenticationTests(InboxApiFixture f)
    {
        _f = f;
        _f.Time.Set(TestData.Now);
    }

    private async Task AssertUnauthorized(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).ToString());
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("unauthorized", await response.ProblemCode());
    }

    [Theory]
    [InlineData("user")]
    [InlineData("developer")]
    [InlineData("admin")]
    public async Task Every_role_reads_its_own_notifications(string role)
    {
        var response = await _f.Get(Path, _f.Token(role: role));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task No_token_is_401() => await AssertUnauthorized(await _f.Get(Path));

    public static TheoryData<string, Func<InboxApiFixture, string>> BadTokens => new()
    {
        { "garbage", _ => "not.a.token" },
        { "unsigned", f => TokenForge.Unsigned(TokenForge.Claims()) },
        { "other key", f => TokenForge.Sign(TokenForge.NewSigningKey(), TokenForge.Claims(), f.Time.GetUtcNow()) },
        { "other issuer", f => TokenForge.Sign(f.SigningKey, TokenForge.Claims(), f.Time.GetUtcNow(), issuer: "someone-else") },
        { "other audience", f => TokenForge.Sign(f.SigningKey, TokenForge.Claims(), f.Time.GetUtcNow(), audience: "someone-else") },
        { "HS512 same key", f => TokenForge.Sign(f.SigningKey, TokenForge.Claims(), f.Time.GetUtcNow(), algorithm: SecurityAlgorithms.HmacSha512) },
        { "rs256 header", f => TokenForge.WithHeader(f.Token(), """{"alg":"RS256","typ":"JWT"}""") },
        { "edited payload", f => TokenForge.ReplacePayload(f.Token(), p => p["role"] = System.Text.Json.JsonSerializer.SerializeToElement("admin")) },
        { "no expiry", f => TokenForge.Sign(f.SigningKey, TokenForge.Claims(), f.Time.GetUtcNow(), includeExpiry: false) },
        { "expired", f => TokenForge.Sign(f.SigningKey, TokenForge.Claims(), f.Time.GetUtcNow().AddHours(-1)) },
        { "not yet valid", f => TokenForge.Sign(f.SigningKey, TokenForge.Claims(), f.Time.GetUtcNow(), notBefore: f.Time.GetUtcNow().AddHours(1)) },
        { "wrong typ", f => TokenForge.Sign(f.SigningKey, TokenForge.Claims(), f.Time.GetUtcNow(), tokenType: "at+jwt") },
        { "sub not a guid", f => TokenForge.Sign(f.SigningKey, new Dictionary<string, object> { ["sub"] = "abc", ["role"] = "user" }, f.Time.GetUtcNow()) },
        { "empty guid sub", f => TokenForge.Sign(f.SigningKey, new Dictionary<string, object> { ["sub"] = Guid.Empty.ToString(), ["role"] = "user" }, f.Time.GetUtcNow()) },
        { "no sub", f => TokenForge.Sign(f.SigningKey, new Dictionary<string, object> { ["role"] = "user" }, f.Time.GetUtcNow()) },
        { "no role", f => TokenForge.Sign(f.SigningKey, new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString() }, f.Time.GetUtcNow()) },
        { "unknown role", f => TokenForge.Sign(f.SigningKey, new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["role"] = "root" }, f.Time.GetUtcNow()) },
    };

    [Theory]
    [MemberData(nameof(BadTokens))]
    public async Task Every_bad_token_gets_the_same_401(string name, Func<InboxApiFixture, string> token)
    {
        Assert.NotEmpty(name);
        var response = await _f.Get(Path, token(_f));
        await AssertUnauthorized(response);

        var baseline = await (await _f.Get(Path)).BodyWithoutTraceId();
        Assert.Equal(baseline, await response.BodyWithoutTraceId());
    }

    [Fact]
    public async Task Basic_scheme_is_401()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", "dXNlcjpwYXNz");
        await AssertUnauthorized(await _f.Client.SendAsync(request));
    }

    [Fact]
    public async Task Empty_bearer_is_401()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer ");
        await AssertUnauthorized(await _f.Client.SendAsync(request));
    }

    [Fact]
    public async Task Two_authorization_headers_are_401_even_if_one_is_good()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.TryAddWithoutValidation("Authorization", ["Bearer " + _f.Token(), "Bearer " + _f.Token()]);
        await AssertUnauthorized(await _f.Client.SendAsync(request));
    }

    [Fact]
    public async Task Expiry_follows_the_host_clock_and_the_30_second_skew()
    {
        var token = _f.Token(lifetime: TimeSpan.FromMinutes(15));

        _f.Time.Set(TestData.Now.AddMinutes(15).AddSeconds(29));
        Assert.Equal(HttpStatusCode.OK, (await _f.Get(Path, token)).StatusCode);

        _f.Time.Set(TestData.Now.AddMinutes(15).AddSeconds(30));
        await AssertUnauthorized(await _f.Get(Path, token));
    }

    /// <summary>Không có header danh tính nào được tin (design §4): cổng service có thể bị gọi thẳng ở dev.</summary>
    [Theory]
    [InlineData("X-User-Id")]
    [InlineData("X-Auth-User")]
    [InlineData("X-Forwarded-User")]
    [InlineData("X-Gateway-User")]
    public async Task An_identity_header_without_a_token_is_still_401(string header)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.TryAddWithoutValidation(header, Guid.NewGuid().ToString());
        await AssertUnauthorized(await _f.Client.SendAsync(request));
    }

    [Fact]
    public void Every_endpoint_under_api_v1_requires_authorization()
    {
        var endpoints = ApiEndpoints().ToList();
        Assert.Equal(4, endpoints.Count);
        Assert.All(endpoints, e => Assert.NotEmpty(e.Metadata.GetOrderedMetadata<IAuthorizeData>()));
    }

    /// <summary>Không liệt kê tay: endpoint mới mà quên bảo vệ thì ca này đỏ.</summary>
    [Fact]
    public async Task Every_endpoint_under_api_v1_answers_401_without_a_token()
    {
        foreach (var endpoint in ApiEndpoints())
        {
            var path = endpoint.RoutePattern.RawText!.Replace("{id}", Guid.NewGuid().ToString(), StringComparison.Ordinal);
            var method = new HttpMethod(endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.Single());
            await AssertUnauthorized(await _f.Send(method, path));
        }
    }

    [Fact]
    public async Task Health_and_root_stay_anonymous()
    {
        Assert.Equal(HttpStatusCode.OK, (await _f.Get("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _f.Get("/")).StatusCode);
    }

    [Fact]
    public async Task Server_header_is_absent_and_unauthorized_responses_are_not_cacheable()
    {
        var response = await _f.Get(Path);
        Assert.False(response.Headers.Contains("Server"));
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    private IEnumerable<RouteEndpoint> ApiEndpoints() =>
        _f.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1", StringComparison.Ordinal));
}
