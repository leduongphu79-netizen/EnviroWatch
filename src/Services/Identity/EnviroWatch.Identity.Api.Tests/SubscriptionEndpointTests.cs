using System.Net;
using EnviroWatch.Identity.Api.Domain.Rules;
using EnviroWatch.Identity.Api.Tests.Infrastructure;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>Subscription qua HTTP + chống IDOR bằng hai tài khoản thật.</summary>
public class SubscriptionEndpointTests : IDisposable
{
    private readonly IdentityApiFactory _factory = new();
    private readonly ApiClient _api;

    public SubscriptionEndpointTests()
    {
        _api = new ApiClient(_factory.CreateClient());
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Proposal_flow_hcmc_unhealthy_threshold_is_stored_as_rule_guids()
    {
        var (id, _, token, _) = await Accounts.UserAsync(_api);
        var response = await _api.PutJsonAsync("/api/v1/me/subscriptions/hcmc",
            new { minSeverity = "warning", rules = new[] { "aqi-very-unhealthy", "aqi-unhealthy" } }, token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var body = await ApiClient.JsonAsync(response);
        Assert.Equal("hcmc", body.GetProperty("region").GetProperty("slug").GetString());
        Assert.Equal(["aqi-unhealthy", "aqi-very-unhealthy"], body.GetProperty("rules").EnumerateArray().Select(r => r.GetProperty("code").GetString()));
        Assert.True(body.GetProperty("enabled").GetBoolean());

        var stored = (await _factory.Store.ListAsync(id, default)).Single();
        Assert.Equal([AlertRuleCatalog.FindByCode("aqi-unhealthy")!.Id, AlertRuleCatalog.FindByCode("aqi-very-unhealthy")!.Id], stored.RuleIds);
        Assert.Equal(Guid.Parse("b0000001-0000-4000-8000-000000000002"), stored.RegionId);
    }

    [Fact]
    public async Task Put_creates_then_updates_and_null_rules_means_all()
    {
        var (_, _, token, _) = await Accounts.UserAsync(_api);
        Assert.Equal(HttpStatusCode.Created, (await _api.PutJsonAsync("/api/v1/me/subscriptions/hanoi", new { }, token)).StatusCode);

        var update = await _api.PutJsonAsync("/api/v1/me/subscriptions/b0000001-0000-4000-8000-000000000001",
            new { minSeverity = "critical", rules = (string[]?)null, enabled = false }, token);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var list = await ApiClient.JsonAsync(await _api.GetAsync("/api/v1/me/subscriptions", token));
        var only = Assert.Single(list.EnumerateArray());
        Assert.Equal("critical", only.GetProperty("minSeverity").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, only.GetProperty("rules").ValueKind);
        Assert.False(only.GetProperty("enabled").GetBoolean());
    }

    public static TheoryData<string, object, HttpStatusCode, string> BadSubscriptions => new()
    {
        { "HANOI", new { }, HttpStatusCode.BadRequest, "invalid-region" },
        { "atlantis", new { }, HttpStatusCode.NotFound, "region-not-found" },
        { "b0000001-0000-4000-8000-000000000099", new { }, HttpStatusCode.NotFound, "region-not-found" },
        { "hanoi", new { minSeverity = "info" }, HttpStatusCode.BadRequest, "invalid-severity" },
        { "hanoi", new { rules = Array.Empty<string>() }, HttpStatusCode.BadRequest, "invalid-rules" },
        { "hanoi", new { rules = new[] { "no-such-rule" } }, HttpStatusCode.BadRequest, "invalid-rules" },
        { "hanoi", new { minSeverity = "critical", rules = new[] { "aqi-unhealthy" } }, HttpStatusCode.BadRequest, "ineffective-subscription" },
        { "hanoi", new { rules = "aqi-unhealthy" }, HttpStatusCode.BadRequest, "invalid-body" },
        { "hanoi", new { enabled = "yes" }, HttpStatusCode.BadRequest, "invalid-body" },
    };

    [Theory]
    [MemberData(nameof(BadSubscriptions))]
    public async Task Invalid_subscriptions_are_rejected(string region, object body, HttpStatusCode status, string code)
    {
        var (id, _, token, _) = await Accounts.UserAsync(_api);
        var response = await _api.PutJsonAsync($"/api/v1/me/subscriptions/{region}", body, token);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, await ApiClient.ProblemCodeAsync(response));
        Assert.Empty(await _factory.Store.ListAsync(id, default));
    }

    [Fact]
    public async Task Eleventh_region_is_409_but_updating_one_of_ten_still_works()
    {
        var (_, _, token, _) = await Accounts.UserAsync(_api);
        var slugs = new[] { "hanoi", "hcmc", "danang", "haiphong", "cantho", "hue", "nhatrang", "dalat", "halong", "vungtau" };
        foreach (var slug in slugs)
        {
            Assert.Equal(HttpStatusCode.Created, (await _api.PutJsonAsync($"/api/v1/me/subscriptions/{slug}", new { }, token)).StatusCode);
        }

        var eleventh = await _api.PutJsonAsync("/api/v1/me/subscriptions/bangkok", new { }, token);
        Assert.Equal(HttpStatusCode.Conflict, eleventh.StatusCode);
        Assert.Equal("subscription-limit-reached", await ApiClient.ProblemCodeAsync(eleventh));

        Assert.Equal(HttpStatusCode.OK, (await _api.PutJsonAsync("/api/v1/me/subscriptions/hue", new { enabled = false }, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _api.DeleteAsync("/api/v1/me/subscriptions/hue", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _api.PutJsonAsync("/api/v1/me/subscriptions/bangkok", new { }, token)).StatusCode);
    }

    [Fact]
    public async Task Delete_missing_subscription_is_404()
    {
        var (_, _, token, _) = await Accounts.UserAsync(_api);
        var response = await _api.DeleteAsync("/api/v1/me/subscriptions/hanoi", token);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("subscription-not-found", await ApiClient.ProblemCodeAsync(response));
    }

    [Fact]
    public async Task User_B_cannot_read_change_or_delete_the_subscription_of_user_A()
    {
        var a = await Accounts.UserAsync(_api, "alice");
        var b = await Accounts.UserAsync(_api, "bob");
        Assert.Equal(HttpStatusCode.Created,
            (await _api.PutJsonAsync("/api/v1/me/subscriptions/hanoi", new { minSeverity = "warning", rules = new[] { "aqi-unhealthy" } }, a.Token)).StatusCode);
        var before = (await _factory.Store.ListAsync(a.Id, default)).Single();

        // B không thấy.
        Assert.Empty((await ApiClient.JsonAsync(await _api.GetAsync("/api/v1/me/subscriptions", b.Token))).EnumerateArray());

        // B xóa "hanoi" → 404 (B không có), của A còn nguyên.
        Assert.Equal(HttpStatusCode.NotFound, (await _api.DeleteAsync("/api/v1/me/subscriptions/hanoi", b.Token)).StatusCode);

        // B PUT "hanoi" → tạo subscription CỦA B, không đụng của A.
        Assert.Equal(HttpStatusCode.Created,
            (await _api.PutJsonAsync("/api/v1/me/subscriptions/hanoi", new { minSeverity = "critical", rules = (string[]?)null, enabled = false }, b.Token)).StatusCode);

        var after = (await _factory.Store.ListAsync(a.Id, default)).Single();
        Assert.Equal(before, after);
        Assert.Equal(b.Id, (await _factory.Store.ListAsync(b.Id, default)).Single().UserId);

        // Không có đường nào nêu user id của người khác: thử nhét userId vào thân và query string.
        await _api.PutJsonAsync($"/api/v1/me/subscriptions/hcmc?userId={a.Id}", new { userId = a.Id }, b.Token);
        Assert.Single(await _factory.Store.ListAsync(a.Id, default));
    }

    [Fact]
    public async Task Subscription_endpoints_require_a_token()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.GetAsync("/api/v1/me/subscriptions")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.PutJsonAsync("/api/v1/me/subscriptions/hanoi", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.DeleteAsync("/api/v1/me/subscriptions/hanoi")).StatusCode);
    }
}
