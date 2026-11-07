using System.Net;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Tests.Infrastructure;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>Tầng 2: admin cấp / thu vai trò developer qua <c>PUT /admin/users/{id}/role</c>.</summary>
public class DeveloperRoleTests : IDisposable
{
    private readonly IdentityApiFactory _factory = new();
    private readonly ApiClient _api;

    public DeveloperRoleTests()
    {
        _api = new ApiClient(_factory.CreateClient());
    }

    public void Dispose() => _factory.Dispose();

    private Task<HttpResponseMessage> SetRoleAsync(Guid target, object role, string token) =>
        _api.PutJsonAsync($"/api/v1/admin/users/{target}/role", new { role }, token);

    [Fact]
    public async Task Admin_grants_developer_old_token_dies_and_refresh_carries_the_new_role()
    {
        var admin = await Accounts.AdminAsync(_factory, _api);
        var dev = await Accounts.UserAsync(_api, "dev");

        var response = await SetRoleAsync(dev.Id, "developer", admin.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("developer", (await ApiClient.JsonAsync(response)).GetProperty("role").GetString());

        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.GetAsync("/api/v1/me", dev.Token)).StatusCode);

        var refreshed = await ApiClient.JsonAsync(await _api.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = dev.Refresh }));
        var token = refreshed.GetProperty("accessToken").GetString()!;
        Assert.Equal("developer", TokenForge.ReadPayload(token)["role"].GetString());
        Assert.Equal("developer", (await ApiClient.JsonAsync(await _api.GetAsync("/api/v1/me", token))).GetProperty("role").GetString());

        // Thu lại.
        Assert.Equal(HttpStatusCode.OK, (await SetRoleAsync(dev.Id, "user", admin.Token)).StatusCode);
        Assert.Equal(Roles.User, (await _factory.Store.FindByIdAsync(dev.Id, default))!.Role);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("Developer")]
    [InlineData("superuser")]
    [InlineData("")]
    public async Task Only_user_or_developer_can_be_assigned(string role)
    {
        var admin = await Accounts.AdminAsync(_factory, _api);
        var target = await Accounts.UserAsync(_api);
        var response = await SetRoleAsync(target.Id, role, admin.Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid-role", await ApiClient.ProblemCodeAsync(response));
        Assert.Equal(Roles.User, (await _factory.Store.FindByIdAsync(target.Id, default))!.Role);
    }

    [Fact]
    public async Task Admin_cannot_change_own_role_or_another_admins_role()
    {
        var admin = await Accounts.AdminAsync(_factory, _api);
        var other = await Accounts.AdminAsync(_factory, _api);
        Assert.Equal("cannot-modify-self", await ApiClient.ProblemCodeAsync(await SetRoleAsync(admin.Id, "user", admin.Token)));
        Assert.Equal("cannot-modify-admin", await ApiClient.ProblemCodeAsync(await SetRoleAsync(other.Id, "user", admin.Token)));
        Assert.Equal(Roles.Admin, (await _factory.Store.FindByIdAsync(other.Id, default))!.Role);
    }

    [Fact]
    public async Task Users_and_developers_cannot_change_roles()
    {
        var admin = await Accounts.AdminAsync(_factory, _api);
        var dev = await Accounts.UserAsync(_api, "dev");
        await SetRoleAsync(dev.Id, "developer", admin.Token);
        var devToken = (await ApiClient.JsonAsync(await _api.LoginAsync(dev.Email))).GetProperty("accessToken").GetString()!;
        var plain = await Accounts.UserAsync(_api);

        Assert.Equal(HttpStatusCode.Forbidden, (await SetRoleAsync(plain.Id, "developer", devToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetRoleAsync(plain.Id, "developer", plain.Token)).StatusCode);
    }

    [Fact]
    public async Task Unknown_user_and_bad_body()
    {
        var admin = await Accounts.AdminAsync(_factory, _api);
        Assert.Equal("user-not-found", await ApiClient.ProblemCodeAsync(await SetRoleAsync(Guid.NewGuid(), "developer", admin.Token)));
        var target = await Accounts.UserAsync(_api);
        Assert.Equal("invalid-body", await ApiClient.ProblemCodeAsync(await PutRawAsync($"/api/v1/admin/users/{target.Id}/role", "{", admin.Token)));
    }

    private Task<HttpResponseMessage> PutRawAsync(string path, string raw, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = new StringContent(raw, System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return _api.Http.SendAsync(request);
    }
}
