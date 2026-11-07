using System.Net;
using System.Text.Json;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.ApiKeys;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>
/// Tầng 2: API key qua HTTP thật + <see cref="ApiKeyService.VerifyAsync"/> (logic Phase 3 dùng cho introspect ở Gateway).
/// Bắt buộc (§18): hiển thị đúng một lần, DB chỉ lưu băm, thu hồi có hiệu lực ngay, không thấy / không thu hồi được key người khác,
/// key không xuất hiện trong log.
/// </summary>
public class ApiKeyTests : IDisposable
{
    private readonly CapturingLoggerProvider _logs = new();
    private readonly IdentityApiFactory _factory;
    private readonly ApiClient _api;

    public ApiKeyTests()
    {
        _factory = new IdentityApiFactory(logs: _logs);
        _api = new ApiClient(_factory.CreateClient());
    }

    public void Dispose() => _factory.Dispose();

    private ApiKeyService Service => _factory.Services.GetRequiredService<ApiKeyService>();

    private async Task<(Guid Id, string Email, string Token)> DeveloperAsync(string prefix = "dev")
    {
        var email = TestData.UniqueEmail(prefix);
        await _api.RegisterOkAsync(email);
        var user = await _factory.Store.FindByEmailAsync(email, default);
        await _factory.Store.SetRoleAsync(user!.Id, Roles.Developer, TestData.Now, default);
        var token = (await ApiClient.JsonAsync(await _api.LoginAsync(email))).GetProperty("accessToken").GetString()!;
        return (user.Id, email, token);
    }

    private async Task<(Guid Id, string Key, HttpResponseMessage Response)> CreateKeyAsync(string token, string name = "CI pipeline")
    {
        var response = await _api.PostJsonAsync("/api/v1/me/api-keys", new { name }, token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ApiClient.JsonAsync(response);
        return (body.GetProperty("id").GetGuid(), body.GetProperty("key").GetString()!, response);
    }

    [Fact]
    public async Task Created_key_has_the_documented_format_and_is_not_cacheable()
    {
        var dev = await DeveloperAsync();
        var (_, key, response) = await CreateKeyAsync(dev.Token);

        Assert.Matches("^ewk_[a-z2-7]{12}_[A-Za-z0-9_-]{43}$", key);
        var body = await ApiClient.JsonAsync(response);
        Assert.Equal(key[..16], body.GetProperty("prefix").GetString());
        Assert.Equal(["read"], body.GetProperty("scopes").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("no-cache", string.Join(",", response.Headers.GetValues("Pragma")));
    }

    [Fact]
    public async Task Full_key_is_shown_exactly_once_and_never_in_listings()
    {
        var dev = await DeveloperAsync();
        var (id, key, _) = await CreateKeyAsync(dev.Token);
        var secret = key[17..];

        for (var i = 0; i < 2; i++)
        {
            var list = await _api.GetAsync("/api/v1/me/api-keys", dev.Token);
            var text = await list.Content.ReadAsStringAsync();
            Assert.DoesNotContain(key, text);
            Assert.DoesNotContain(secret, text);

            var item = Assert.Single((await ApiClient.JsonAsync(list)).EnumerateArray());
            Assert.Equal(id, item.GetProperty("id").GetGuid());
            Assert.Equal(["id", "name", "prefix", "scopes", "createdAt", "lastUsedAt", "revokedAt"], item.EnumerateObject().Select(p => p.Name));
        }
    }

    [Fact]
    public async Task Store_keeps_only_the_sha256_of_the_secret()
    {
        var dev = await DeveloperAsync();
        var (_, key, _) = await CreateKeyAsync(dev.Token);
        var secret = key[17..];

        var stored = Assert.Single(await ((IApiKeyStore)_factory.Store).ListAsync(dev.Id, default));
        Assert.Equal(ApiKeyFormat.HashSecret(secret), stored.SecretHash);
        Assert.Equal(key[4..16], stored.KeyId);
        Assert.DoesNotContain(secret, JsonSerializer.Serialize(stored));
        Assert.DoesNotContain(secret, stored.KeyId + stored.Name);
    }

    [Fact]
    public async Task Revocation_takes_effect_immediately_and_is_idempotent()
    {
        var dev = await DeveloperAsync();
        var (id, key, _) = await CreateKeyAsync(dev.Token);
        Assert.NotNull(await Service.VerifyAsync(key, default));

        Assert.Equal(HttpStatusCode.NoContent, (await _api.DeleteAsync($"/api/v1/me/api-keys/{id}", dev.Token)).StatusCode);

        // Cùng thời điểm (đồng hồ KHÔNG tiến): key đã chết.
        Assert.Null(await Service.VerifyAsync(key, default));
        Assert.Equal(HttpStatusCode.NoContent, (await _api.DeleteAsync($"/api/v1/me/api-keys/{id}", dev.Token)).StatusCode);

        var item = Assert.Single((await ApiClient.JsonAsync(await _api.GetAsync("/api/v1/me/api-keys", dev.Token))).EnumerateArray());
        Assert.Equal(TestData.Now, item.GetProperty("revokedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Another_user_can_neither_see_nor_revoke_my_key()
    {
        var a = await DeveloperAsync("alice");
        var b = await DeveloperAsync("bob");
        var (id, key, _) = await CreateKeyAsync(a.Token);

        Assert.Empty((await ApiClient.JsonAsync(await _api.GetAsync("/api/v1/me/api-keys", b.Token))).EnumerateArray());

        var foreign = await _api.DeleteAsync($"/api/v1/me/api-keys/{id}", b.Token);
        var random = await _api.DeleteAsync($"/api/v1/me/api-keys/{Guid.NewGuid()}", b.Token);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(await WithoutTraceIdAsync(random), await WithoutTraceIdAsync(foreign));
        Assert.Equal("api-key-not-found", await ApiClient.ProblemCodeAsync(await _api.DeleteAsync($"/api/v1/me/api-keys/not-a-guid", b.Token)));

        Assert.NotNull(await Service.VerifyAsync(key, default)); // key của A vẫn sống
    }

    [Fact]
    public async Task Plain_users_get_403_and_admins_are_allowed()
    {
        var plain = await Accounts.UserAsync(_api);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.PostJsonAsync("/api/v1/me/api-keys", new { name = "x" }, plain.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.GetAsync("/api/v1/me/api-keys", plain.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.DeleteAsync($"/api/v1/me/api-keys/{Guid.NewGuid()}", plain.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _api.GetAsync("/api/v1/me/api-keys")).StatusCode);

        var admin = await Accounts.AdminAsync(_factory, _api);
        await CreateKeyAsync(admin.Token);
    }

    [Fact]
    public async Task At_most_five_active_keys_and_revoked_keys_do_not_count()
    {
        var dev = await DeveloperAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add((await CreateKeyAsync(dev.Token, $"key {i}")).Id);
        }

        var sixth = await _api.PostJsonAsync("/api/v1/me/api-keys", new { name = "one too many" }, dev.Token);
        Assert.Equal(HttpStatusCode.Conflict, sixth.StatusCode);
        Assert.Equal("api-key-limit-reached", await ApiClient.ProblemCodeAsync(sixth));

        await _api.DeleteAsync($"/api/v1/me/api-keys/{ids[0]}", dev.Token);
        await CreateKeyAsync(dev.Token, "replacement");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("line\nbreak")]
    public async Task Invalid_names_are_rejected(string? name)
    {
        var dev = await DeveloperAsync();
        var response = await _api.PostJsonAsync("/api/v1/me/api-keys", new { name }, dev.Token);
        Assert.Equal("invalid-api-key-name", await ApiClient.ProblemCodeAsync(response));
        var tooLong = await _api.PostJsonAsync("/api/v1/me/api-keys", new { name = new string('n', 101) }, dev.Token);
        Assert.Equal("invalid-api-key-name", await ApiClient.ProblemCodeAsync(tooLong));
    }

    [Fact]
    public async Task Verify_rejects_forgeries_and_keys_of_demoted_or_disabled_owners()
    {
        var dev = await DeveloperAsync();
        var (_, key, _) = await CreateKeyAsync(dev.Token);

        Assert.NotNull(await Service.VerifyAsync(key, default));
        Assert.Null(await Service.VerifyAsync(null, default));
        Assert.Null(await Service.VerifyAsync("garbage", default));
        Assert.Null(await Service.VerifyAsync(key[..^1] + (key[^1] == 'A' ? 'B' : 'A'), default)); // đúng keyId, sai secret
        Assert.Null(await Service.VerifyAsync("ewk_" + "aaaaaaaaaaaa" + key[16..], default));      // keyId lạ
        Assert.Null(await Service.VerifyAsync(key.ToUpperInvariant(), default));

        await _factory.Store.SetRoleAsync(dev.Id, Roles.User, TestData.Now, default);
        Assert.Null(await Service.VerifyAsync(key, default));

        await _factory.Store.SetRoleAsync(dev.Id, Roles.Developer, TestData.Now, default);
        Assert.NotNull(await Service.VerifyAsync(key, default));
        await _factory.Store.SetStatusAsync(dev.Id, AccountStatus.Disabled, null, null, TestData.Now, default);
        Assert.Null(await Service.VerifyAsync(key, default));
    }

    [Fact]
    public async Task Keys_never_appear_in_logs()
    {
        var dev = await DeveloperAsync();
        var (id, key, _) = await CreateKeyAsync(dev.Token);
        await _api.GetAsync("/api/v1/me/api-keys", dev.Token);
        await Service.VerifyAsync(key, default);
        await _api.DeleteAsync($"/api/v1/me/api-keys/{id}", dev.Token);

        var text = _logs.AllText;
        Assert.Contains(key[..16], text); // đối chứng: tiền tố công khai CÓ trong log
        Assert.DoesNotContain(key, text);
        Assert.DoesNotContain(key[17..], text);
    }

    private static async Task<string> WithoutTraceIdAsync(HttpResponseMessage response)
    {
        var json = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(await response.Content.ReadAsStringAsync())!;
        json.Remove("traceId");
        return JsonSerializer.Serialize(json);
    }
}
