using System.Net;
using System.Text.Json;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using Microsoft.IdentityModel.Tokens;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>
/// Tấn công token qua HTTP thật. Mỗi ca giả mạo có ca ĐỐI CHỨNG dùng đúng khóa / đúng tham số được 200, để chứng minh token giả
/// bị từ chối vì đúng lý do được thử chứ không vì token làm hỏng ở chỗ khác.
/// </summary>
public class JwtValidationTests : IDisposable
{
    private readonly IdentityApiFactory _factory = new();
    private readonly ApiClient _api;

    public JwtValidationTests()
    {
        _api = new ApiClient(_factory.CreateClient());
    }

    public void Dispose() => _factory.Dispose();

    private async Task<HttpStatusCode> MeAsync(string? token) => (await _api.GetAsync("/api/v1/me", token)).StatusCode;

    private static Dictionary<string, object> Claims(Guid userId, string role = "user", int tv = 0) =>
        new() { ["sub"] = userId.ToString(), ["role"] = role, ["tv"] = tv, ["jti"] = Guid.NewGuid().ToString() };

    [Fact]
    public async Task Control_a_token_forged_with_the_real_key_and_parameters_is_accepted()
    {
        var (id, _, _, _) = await Accounts.UserAsync(_api);
        var token = TokenForge.Sign(_factory.SigningKey, Claims(id), TestData.Now, TimeSpan.FromMinutes(15));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(token));
    }

    [Fact]
    public async Task Missing_or_garbage_token_is_401_problem_with_bearer_challenge()
    {
        var none = await _api.GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        Assert.Equal("unauthorized", await ApiClient.ProblemCodeAsync(none));
        Assert.Equal("Bearer", none.Headers.WwwAuthenticate.Single().ToString());

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync("garbage"));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync("a.b.c"));
    }

    [Fact]
    public async Task Expired_token_is_rejected_using_the_controllable_clock()
    {
        var (_, _, token, _) = await Accounts.UserAsync(_api);
        Assert.Equal(HttpStatusCode.OK, await MeAsync(token));

        // exp = +15 phút, ClockSkew = 30 s: còn hiệu lực ở +15:29, hết ở +15:30.
        _factory.Time.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(29));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(token));

        _factory.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(token));
    }

    [Fact]
    public async Task Token_not_yet_valid_is_rejected()
    {
        var (id, _, _, _) = await Accounts.UserAsync(_api);
        var future = TokenForge.Sign(_factory.SigningKey, Claims(id), TestData.Now.AddMinutes(5), TimeSpan.FromMinutes(15));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(future));
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        var (id, _, _, _) = await Accounts.UserAsync(_api);
        var forged = TokenForge.Sign(TestData.NewSigningKey(), Claims(id), TestData.Now, TimeSpan.FromMinutes(15));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(forged));
    }

    [Theory]
    [InlineData("someone-else", "envirowatch-clients")]
    [InlineData("envirowatch", "another-audience")]
    [InlineData("", "envirowatch-clients")]
    public async Task Wrong_issuer_or_audience_is_rejected(string issuer, string audience)
    {
        var (id, _, _, _) = await Accounts.UserAsync(_api);
        var forged = TokenForge.Sign(_factory.SigningKey, Claims(id), TestData.Now, TimeSpan.FromMinutes(15), issuer, audience);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(forged));
    }

    [Fact]
    public async Task Alg_none_is_rejected()
    {
        var (id, _, _, _) = await Accounts.UserAsync(_api);
        var claims = Claims(id);
        claims["iss"] = "envirowatch";
        claims["aud"] = "envirowatch-clients";
        claims["iat"] = TestData.Now.ToUnixTimeSeconds();
        claims["nbf"] = TestData.Now.ToUnixTimeSeconds();
        claims["exp"] = TestData.Now.AddMinutes(15).ToUnixTimeSeconds();
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(TokenForge.Unsigned(claims)));
    }

    [Fact]
    public async Task Other_hmac_algorithm_with_the_same_key_is_rejected()
    {
        var (id, _, _, _) = await Accounts.UserAsync(_api);
        var hs384 = TokenForge.Sign(_factory.SigningKey, Claims(id), TestData.Now, TimeSpan.FromMinutes(15), algorithm: SecurityAlgorithms.HmacSha384);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(hs384));
    }

    [Fact]
    public async Task Token_without_exp_is_rejected()
    {
        var (id, _, _, _) = await Accounts.UserAsync(_api);
        var noExp = TokenForge.Sign(_factory.SigningKey, Claims(id), TestData.Now, TimeSpan.Zero, includeExpiry: false);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(noExp));
    }

    [Fact]
    public async Task Editing_the_role_claim_while_keeping_the_signature_is_rejected()
    {
        var (_, _, token, _) = await Accounts.UserAsync(_api);
        var tampered = TokenForge.ReplacePayload(token, payload =>
        {
            var copy = payload.ToDictionary(kv => kv.Key, kv => (object)kv.Value);
            copy["role"] = "admin";
            return copy;
        });

        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.GetAsync("/api/v1/admin/users", tampered)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(tampered));
    }

    [Fact]
    public async Task Validly_signed_admin_claim_for_a_plain_user_still_cannot_reach_admin_endpoints()
    {
        // Phòng thủ nhiều lớp: kể cả khi khóa bị lộ và ai đó ký role=admin, /admin dùng vai trò trong DB.
        var (id, _, _, _) = await Accounts.UserAsync(_api);
        var forged = TokenForge.Sign(_factory.SigningKey, Claims(id, role: "admin"), TestData.Now, TimeSpan.FromMinutes(15));
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.GetAsync("/api/v1/admin/users", forged)).StatusCode);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Token_missing_sub_or_tv_is_rejected(bool includeSub, bool includeTv)
    {
        var (id, _, _, _) = await Accounts.UserAsync(_api);
        var claims = Claims(id);
        if (!includeSub)
        {
            claims.Remove("sub");
        }

        if (!includeTv)
        {
            claims.Remove("tv");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(TokenForge.Sign(_factory.SigningKey, claims, TestData.Now, TimeSpan.FromMinutes(15))));
    }

    [Fact]
    public async Task Token_for_a_user_that_does_not_exist_is_rejected()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(TokenForge.Sign(_factory.SigningKey, Claims(Guid.NewGuid()), TestData.Now, TimeSpan.FromMinutes(15))));
    }

    [Fact]
    public async Task Old_token_version_after_password_change_is_rejected_immediately()
    {
        var (_, _, token, _) = await Accounts.UserAsync(_api);
        var change = await _api.PostJsonAsync("/api/v1/me/password", new { currentPassword = TestData.Password, newPassword = TestData.OtherPassword }, token);
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(token));
    }

    [Fact]
    public async Task Token_of_a_disabled_user_is_rejected_immediately()
    {
        var (id, _, token, _) = await Accounts.UserAsync(_api);
        await _factory.Store.SetStatusAsync(id, AccountStatus.Disabled, null, null, TestData.Now, default);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(token));
    }

    [Fact]
    public async Task Me_returns_the_profile_without_internal_fields()
    {
        var (id, email, token, _) = await Accounts.UserAsync(_api);
        var me = await ApiClient.JsonAsync(await _api.GetAsync("/api/v1/me", token));
        Assert.Equal(id, me.GetProperty("id").GetGuid());
        Assert.Equal(email, me.GetProperty("email").GetString());
        Assert.Equal(["id", "email", "displayName", "role", "createdAt"], me.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task Patch_me_changes_only_the_display_name()
    {
        var (id, _, token, _) = await Accounts.UserAsync(_api);
        var response = await _api.PatchJsonAsync("/api/v1/me", new { displayName = "Renamed", role = "admin", email = "other@x.test" }, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var stored = await _factory.Store.FindByIdAsync(id, default);
        Assert.Equal("Renamed", stored!.DisplayName);
        Assert.Equal(Roles.User, stored.Role);
        Assert.EndsWith(TestData.Domain, stored.Email);
        Assert.Equal(2, stored.Version); // tên hiển thị là dữ liệu của snapshot Phase 2

        var invalid = await _api.PatchJsonAsync("/api/v1/me", new { displayName = "" }, token);
        Assert.Equal("invalid-display-name", await ApiClient.ProblemCodeAsync(invalid));
    }

    [Fact]
    public async Task Change_password_errors_use_problem_codes()
    {
        var (_, _, token, _) = await Accounts.UserAsync(_api);
        var wrong = await _api.PostJsonAsync("/api/v1/me/password", new { currentPassword = "not my password!!", newPassword = TestData.OtherPassword }, token);
        Assert.Equal("invalid-current-password", await ApiClient.ProblemCodeAsync(wrong));

        var weak = await _api.PostJsonAsync("/api/v1/me/password", new { currentPassword = TestData.Password, newPassword = "short" }, token);
        Assert.Equal("invalid-password", await ApiClient.ProblemCodeAsync(weak));
    }

    [Fact]
    public void Token_payload_helper_reads_json()
    {
        // Bảo đảm TokenForge.ReplacePayload giữ kiểu số của claim (exp/iat), nếu không ca "sửa role" đỏ vì lý do khác.
        var token = TokenForge.Sign(TestData.NewSigningKey(), Claims(Guid.NewGuid()), TestData.Now, TimeSpan.FromMinutes(1));
        var payload = TokenForge.ReadPayload(token);
        Assert.Equal(JsonValueKind.Number, payload["exp"].ValueKind);
    }
}
