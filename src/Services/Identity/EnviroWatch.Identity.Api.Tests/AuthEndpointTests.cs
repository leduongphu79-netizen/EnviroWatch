using System.Net;
using System.Text.Json;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Hosting;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>Đăng ký / đăng nhập / refresh / logout qua HTTP thật (pipeline Program.cs, môi trường Production).</summary>
public class AuthEndpointTests : IDisposable
{
    private readonly IdentityApiFactory _factory = new();
    private readonly ApiClient _api;

    public AuthEndpointTests()
    {
        _api = new ApiClient(_factory.CreateClient());
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Register_returns_201_with_profile_only()
    {
        var response = await _api.RegisterAsync("New.User@Identity-Test.TEST", displayName: "  Nguyễn Văn An ");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null(response.Headers.Location);

        var body = await ApiClient.JsonAsync(response);
        Assert.Equal("new.user@identity-test.test", body.GetProperty("email").GetString());
        Assert.Equal("Nguyễn Văn An", body.GetProperty("displayName").GetString());
        Assert.Equal("user", body.GetProperty("role").GetString());
        Assert.Equal(["id", "email", "displayName", "role", "createdAt"], body.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task Role_in_the_register_body_is_ignored()
    {
        var email = TestData.UniqueEmail();
        var response = await _api.PostJsonAsync("/api/v1/auth/register",
            new { email, password = TestData.Password, displayName = "Mallory", role = "admin", status = "active", tokenVersion = 99 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("user", (await ApiClient.JsonAsync(response)).GetProperty("role").GetString());

        var stored = await _factory.Store.FindByEmailAsync(email, default);
        Assert.Equal(Roles.User, stored!.Role);
        Assert.Equal(0, stored.TokenVersion);

        var token = (await ApiClient.JsonAsync(await _api.LoginAsync(email))).GetProperty("accessToken").GetString()!;
        Assert.Equal("user", TokenForge.ReadPayload(token)["role"].GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.GetAsync("/api/v1/admin/users", token)).StatusCode);
    }

    [Fact]
    public async Task Duplicate_email_in_another_case_is_409()
    {
        await _api.RegisterOkAsync("dup@identity-test.test");
        var again = await _api.RegisterAsync("  DUP@Identity-Test.Test ");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("email-taken", await ApiClient.ProblemCodeAsync(again));
    }

    [Fact]
    public async Task Concurrent_registrations_of_one_email_create_exactly_one_account()
    {
        var email = TestData.UniqueEmail("race");
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => _api.RegisterAsync(email)));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    public static TheoryData<object, string> BadRegistrations => new()
    {
        { new { email = "not-an-email", password = TestData.Password, displayName = "X" }, "invalid-email" },
        { new { email = "a b@identity-test.test", password = TestData.Password, displayName = "X" }, "invalid-email" },
        { new { password = TestData.Password, displayName = "X" }, "invalid-email" },
        { new { email = "ok1@identity-test.test", password = new string('k', 14) + "!", displayName = "X" }, "invalid-password" },
        { new { email = "ok2@identity-test.test", password = "fourteen chars", displayName = "X" }, "invalid-password" },
        { new { email = "ok3@identity-test.test", password = string.Concat(Enumerable.Range(0, 129).Select(i => (char)('a' + (i * 7 % 26)))), displayName = "X" }, "invalid-password" },
        { new { email = "ok4@identity-test.test", password = "passwordpassword", displayName = "X" }, "invalid-password" },
        { new { email = "averylonglocalpart@identity-test.test", password = "averylonglocalpart", displayName = "X" }, "invalid-password" },
        { new { email = "ok5@identity-test.test", password = TestData.Password }, "invalid-display-name" },
        { new { email = "ok6@identity-test.test", password = TestData.Password, displayName = "Line\r\nBreak" }, "invalid-display-name" },
    };

    [Theory]
    [MemberData(nameof(BadRegistrations))]
    public async Task Invalid_registrations_are_400_with_the_right_code(object body, string code)
    {
        var response = await _api.PostJsonAsync("/api/v1/auth/register", body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, await ApiClient.ProblemCodeAsync(response));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("{\"email\": 5, \"password\": \"x\"}")]
    public async Task Malformed_bodies_are_400_invalid_body(string raw)
    {
        var response = await _api.PostRawAsync("/api/v1/auth/register", raw);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid-body", await ApiClient.ProblemCodeAsync(response));
    }

    [Fact]
    public async Task Body_over_16_KB_is_rejected()
    {
        var response = await _api.PostJsonAsync("/api/v1/auth/register",
            new { email = "big@identity-test.test", password = TestData.Password, displayName = "X", padding = new string('p', 17 * 1024) });
        Assert.Equal("invalid-body", await ApiClient.ProblemCodeAsync(response));
    }

    [Fact]
    public async Task Unknown_email_and_wrong_password_return_byte_identical_bodies_except_trace_id()
    {
        await _api.RegisterOkAsync("exists@identity-test.test");

        var unknown = await _api.LoginAsync("missing@identity-test.test");
        var wrong = await _api.LoginAsync("exists@identity-test.test", TestData.OtherPassword);
        var malformed = await _api.LoginAsync("garbage", "x");

        foreach (var r in new[] { unknown, wrong, malformed })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
            Assert.Equal("application/problem+json", r.Content.Headers.ContentType?.MediaType);
        }

        var a = await WithoutTraceIdAsync(unknown);
        Assert.Equal(a, await WithoutTraceIdAsync(wrong));
        Assert.Equal(a, await WithoutTraceIdAsync(malformed));
        Assert.Contains("invalid-credentials", a);
    }

    [Fact]
    public async Task Successful_login_returns_a_minimal_access_token_and_a_refresh_token()
    {
        var email = TestData.UniqueEmail();
        await _api.RegisterOkAsync(email);
        var response = await _api.LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await ApiClient.JsonAsync(response);
        Assert.Equal("Bearer", body.GetProperty("tokenType").GetString());
        Assert.Equal(900, body.GetProperty("expiresIn").GetInt32());
        Assert.StartsWith("ewr_", body.GetProperty("refreshToken").GetString());

        var claims = TokenForge.ReadPayload(body.GetProperty("accessToken").GetString()!);
        Assert.Equal(["aud", "exp", "iat", "iss", "jti", "nbf", "role", "sub", "tv"], claims.Keys.Order());
        Assert.Equal(900, claims["exp"].GetInt64() - claims["iat"].GetInt64());
        Assert.Equal(TestData.Now.ToUnixTimeSeconds(), claims["iat"].GetInt64()); // TimeProvider của host, không phải giờ máy
        Assert.DoesNotContain(email, body.GetProperty("accessToken").GetString()!);
        Assert.DoesNotContain("$2", body.GetRawText());
    }

    [Fact]
    public async Task Sixth_attempt_is_429_with_retry_after_even_for_a_nonexistent_email()
    {
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await _api.LoginAsync("ghost@identity-test.test")).StatusCode);
        }

        var locked = await _api.LoginAsync("ghost@identity-test.test");
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.Equal("60", locked.Headers.GetValues("Retry-After").Single());
        Assert.Equal("too-many-attempts", await ApiClient.ProblemCodeAsync(locked));
    }

    [Fact]
    public async Task Disabled_account_with_correct_password_is_403()
    {
        var email = TestData.UniqueEmail();
        await _api.RegisterOkAsync(email);
        var user = await _factory.Store.FindByEmailAsync(email, default);
        await _factory.Store.SetStatusAsync(user!.Id, AccountStatus.Disabled, null, null, TestData.Now, default);

        var response = await _api.LoginAsync(email);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("account-disabled", await ApiClient.ProblemCodeAsync(response));
    }

    [Fact]
    public async Task Refresh_rotates_then_reuse_is_401_and_logout_is_always_204()
    {
        var (_, _, _, refresh) = await Accounts.UserAsync(_api);

        var rotated = await _api.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh });
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var next = (await ApiClient.JsonAsync(rotated)).GetProperty("refreshToken").GetString()!;

        var reuse = await _api.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh });
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
        Assert.Equal("invalid-refresh-token", await ApiClient.ProblemCodeAsync(reuse));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = next })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _api.PostJsonAsync("/api/v1/auth/logout", new { refreshToken = next })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _api.PostJsonAsync("/api/v1/auth/logout", new { refreshToken = "ewr_nope" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _api.PostRawAsync("/api/v1/auth/logout", "{")).StatusCode);
    }

    [Fact]
    public async Task Reusing_a_rotated_refresh_token_kills_access_tokens_immediately()
    {
        var (_, _, firstAccess, refresh) = await Accounts.UserAsync(_api);
        var rotated = await ApiClient.JsonAsync(await _api.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh }));
        var currentAccess = rotated.GetProperty("accessToken").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await _api.GetAsync("/api/v1/me", currentAccess)).StatusCode);

        // Trình lại refresh token CŨ (kịch bản bị đánh cắp) → cả access token đang giữ lẫn token cấp lúc đăng nhập bị 401 ngay,
        // KHÔNG chờ hết hạn (đồng hồ không tiến).
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.GetAsync("/api/v1/me", currentAccess)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.GetAsync("/api/v1/me", firstAccess)).StatusCode);
    }

    [Fact]
    public async Task Logout_keeps_the_access_token_alive_until_expiry_by_design()
    {
        // Đánh đổi có chủ đích (design §6.4): logout chỉ thu hồi refresh token; access token sống tối đa một vòng đời.
        var (_, _, access, refresh) = await Accounts.UserAsync(_api);
        Assert.Equal(HttpStatusCode.NoContent, (await _api.PostJsonAsync("/api/v1/auth/logout", new { refreshToken = refresh })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _api.GetAsync("/api/v1/me", access)).StatusCode);
    }

    [Fact]
    public async Task Token_responses_forbid_caching()
    {
        var email = TestData.UniqueEmail();
        var register = await _api.RegisterAsync(email);
        var login = await _api.LoginAsync(email);
        AssertNoStore(login);

        var refreshToken = (await ApiClient.JsonAsync(login)).GetProperty("refreshToken").GetString()!;
        var refresh = await _api.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken });
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        AssertNoStore(refresh);

        // Đăng ký không trả token (chỉ hồ sơ) nên không cần; ghi lại để ai thêm token vào đăng ký thì nhớ thêm header.
        Assert.False((await ApiClient.JsonAsync(register)).TryGetProperty("accessToken", out _));
    }

    private static void AssertNoStore(HttpResponseMessage response)
    {
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("no-cache", string.Join(",", response.Headers.GetValues("Pragma")));
    }

    [Fact]
    public async Task Password_hashing_endpoints_carry_the_concurrency_limiter()
    {
        // Không thể dựng 21 yêu cầu đồng thời một cách tất định trên TestServer; kiểm metadata thay vì đo.
        var endpoints = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        foreach (var path in new[] { "/api/v1/auth/register", "/api/v1/auth/login", "/api/v1/me/password" })
        {
            var endpoint = endpoints.Single(e => "/" + e.RoutePattern.RawText!.TrimStart('/') == path);
            Assert.Equal(IdentityPolicies.PasswordHashing, endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName);
        }
    }

    [Fact]
    public async Task Alert_rules_are_public_and_list_the_11_rules()
    {
        var response = await _api.GetAsync("/api/v1/alert-rules");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rules = (await ApiClient.JsonAsync(response)).EnumerateArray().ToList();
        Assert.Equal(11, rules.Count);
        var aqi = rules[0];
        Assert.Equal("aqi-unhealthy", aqi.GetProperty("code").GetString());
        Assert.Equal("single", aqi.GetProperty("kind").GetString());
        Assert.Equal(151, aqi.GetProperty("conditions")[0].GetProperty("threshold").GetDouble());
    }

    private static async Task<string> WithoutTraceIdAsync(HttpResponseMessage response)
    {
        var json = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(await response.Content.ReadAsStringAsync())!;
        json.Remove("traceId");
        return JsonSerializer.Serialize(json);
    }
}
