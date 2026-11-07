using System.Net;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Tests.Infrastructure;

namespace EnviroWatch.Identity.Api.Tests;

public class AdminEndpointTests : IDisposable
{
    private readonly IdentityApiFactory _factory = new();
    private readonly ApiClient _api;

    public AdminEndpointTests()
    {
        _api = new ApiClient(_factory.CreateClient());
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Plain_user_gets_403_problem_on_admin_endpoints()
    {
        var (_, _, token, _) = await Accounts.UserAsync(_api);
        var response = await _api.GetAsync("/api/v1/admin/users", token);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("forbidden", await ApiClient.ProblemCodeAsync(response));
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.PostJsonAsync($"/api/v1/admin/users/{Guid.NewGuid()}/disable", new { }, token)).StatusCode);
    }

    [Fact]
    public async Task Admin_lists_users_with_paging_and_filters()
    {
        var admin = await Accounts.AdminAsync(_factory, _api);
        for (var i = 0; i < 3; i++)
        {
            await Accounts.UserAsync(_api);
        }

        var page = await ApiClient.JsonAsync(await _api.GetAsync("/api/v1/admin/users?page=1&pageSize=2&role=user", admin.Token));
        Assert.Equal(3, page.GetProperty("total").GetInt64());
        Assert.Equal(2, page.GetProperty("items").GetArrayLength());
        Assert.DoesNotContain("$2", page.GetRawText());
        Assert.DoesNotContain("passwordHash", page.GetRawText());

        var admins = await ApiClient.JsonAsync(await _api.GetAsync("/api/v1/admin/users?role=admin", admin.Token));
        Assert.Equal(admin.Email, admins.GetProperty("items")[0].GetProperty("email").GetString());
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=abc")]
    [InlineData("pageSize=101")]
    [InlineData("pageSize=0")]
    [InlineData("role=Admin")]
    [InlineData("status=banned")]
    [InlineData("page=1&page=2")]
    public async Task Invalid_admin_queries_are_400(string query)
    {
        var admin = await Accounts.AdminAsync(_factory, _api);
        var response = await _api.GetAsync($"/api/v1/admin/users?{query}", admin.Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid-query", await ApiClient.ProblemCodeAsync(response));
    }

    [Fact]
    public async Task Disabling_a_user_cuts_access_refresh_and_login_and_enabling_restores_login()
    {
        var admin = await Accounts.AdminAsync(_factory, _api);
        var victim = await Accounts.UserAsync(_api);

        var disable = await _api.PostJsonAsync($"/api/v1/admin/users/{victim.Id}/disable", new { reason = "spam reports" }, admin.Token);
        Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        var body = await ApiClient.JsonAsync(disable);
        Assert.Equal("disabled", body.GetProperty("status").GetString());
        Assert.Equal(admin.Id, body.GetProperty("disabledBy").GetGuid());

        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.GetAsync("/api/v1/me", victim.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = victim.Refresh })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.LoginAsync(victim.Email)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await _api.PostJsonAsync($"/api/v1/admin/users/{victim.Id}/enable", new { }, admin.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _api.LoginAsync(victim.Email)).StatusCode);
    }

    [Fact]
    public async Task Disable_without_body_is_allowed()
    {
        var admin = await Accounts.AdminAsync(_factory, _api);
        var victim = await Accounts.UserAsync(_api);
        var response = await SendAuthorizedEmptyPostAsync($"/api/v1/admin/users/{victim.Id}/disable", admin.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null((await _factory.Store.FindByIdAsync(victim.Id, default))!.DisabledReason);
    }

    [Fact]
    public async Task Admin_cannot_disable_self_or_another_admin()
    {
        var admin = await Accounts.AdminAsync(_factory, _api);
        var other = await Accounts.AdminAsync(_factory, _api);

        var self = await _api.PostJsonAsync($"/api/v1/admin/users/{admin.Id}/disable", new { }, admin.Token);
        Assert.Equal("cannot-modify-self", await ApiClient.ProblemCodeAsync(self));

        var peer = await _api.PostJsonAsync($"/api/v1/admin/users/{other.Id}/disable", new { }, admin.Token);
        Assert.Equal("cannot-modify-admin", await ApiClient.ProblemCodeAsync(peer));
        Assert.Equal(AccountStatus.Active, (await _factory.Store.FindByIdAsync(other.Id, default))!.Status);
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Unknown_user_is_404(string id)
    {
        var admin = await Accounts.AdminAsync(_factory, _api);
        var response = await _api.PostJsonAsync($"/api/v1/admin/users/{id}/disable", new { }, admin.Token);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("user-not-found", await ApiClient.ProblemCodeAsync(response));
    }

    [Fact]
    public async Task Disable_reason_must_be_clean_and_short()
    {
        var admin = await Accounts.AdminAsync(_factory, _api);
        var victim = await Accounts.UserAsync(_api);
        var response = await _api.PostJsonAsync($"/api/v1/admin/users/{victim.Id}/disable", new { reason = new string('r', 201) }, admin.Token);
        Assert.Equal("invalid-reason", await ApiClient.ProblemCodeAsync(response));
        Assert.Equal(AccountStatus.Active, (await _factory.Store.FindByIdAsync(victim.Id, default))!.Status);
    }

    [Fact]
    public async Task Admin_role_from_db_takes_effect_only_after_a_new_login()
    {
        // Nâng quyền tăng token_version: token cũ (role=user) bị từ chối, phải đăng nhập lại để có token admin.
        var user = await Accounts.UserAsync(_api);
        await _factory.Store.SetRoleAsync(user.Id, Roles.Admin, TestData.Now, default);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.GetAsync("/api/v1/admin/users", user.Token)).StatusCode);

        var fresh = (await ApiClient.JsonAsync(await _api.LoginAsync(user.Email))).GetProperty("accessToken").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await _api.GetAsync("/api/v1/admin/users", fresh)).StatusCode);
    }

    private async Task<HttpResponseMessage> SendAuthorizedEmptyPostAsync(string path, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return await _api.Http.SendAsync(request);
    }
}
