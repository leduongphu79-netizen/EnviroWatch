using System.Net;
using System.Text;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.ApiKeys;
using EnviroWatch.Identity.Api.Domain.InMemory;
using EnviroWatch.Identity.Api.Hosting;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>
/// Endpoint NỘI BỘ introspect API key cho Gateway (docs/gateway-design.md §8.2, Tầng 2). Khóa nội bộ sinh ngẫu nhiên lúc chạy; không có giá trị
/// bí mật nào trong code test.
/// </summary>
public class InternalIntrospectionTests : IDisposable
{
    private readonly CapturingLoggerProvider _logs = new();
    private readonly CountingApiKeyStore _keys;
    private readonly IdentityApiFactory _factory;
    private readonly ApiClient _api;
    private readonly string _internalKey = TestData.NewSigningKey();

    public InternalIntrospectionTests()
    {
        var store = new InMemoryIdentityStore();
        _keys = new CountingApiKeyStore(store);
        _factory = new IdentityApiFactory(store, logs: _logs, settings: new Dictionary<string, string?> { ["Identity:Internal:ApiKey"] = _internalKey },
            apiKeys: _keys);
        _api = new ApiClient(_factory.CreateClient());
    }

    public void Dispose() => _factory.Dispose();

    private ApiKeyService Service => _factory.Services.GetRequiredService<ApiKeyService>();

    private async Task<(Guid UserId, ApiKey Key, string FullKey)> DeveloperKeyAsync()
    {
        var email = TestData.UniqueEmail("dev");
        await _api.RegisterOkAsync(email);
        var user = await _factory.Store.FindByEmailAsync(email, default);
        await _factory.Store.SetRoleAsync(user!.Id, Roles.Developer, TestData.Now, default);
        var created = await Service.CreateAsync(user.Id, "integration", default);
        return (user.Id, created.Value!.Key, created.Value.FullKey);
    }

    private Task<HttpResponseMessage> IntrospectAsync(string? key, string? internalKey = "", HttpClient? client = null, string path = InternalEndpoints.IntrospectPath)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { key }), Encoding.UTF8, "application/json"),
        };
        var header = internalKey == "" ? _internalKey : internalKey;
        if (header is not null)
        {
            request.Headers.TryAddWithoutValidation(InternalEndpoints.KeyHeader, header);
        }

        return (client ?? _factory.CreateClient()).SendAsync(request);
    }

    [Fact]
    public async Task Valid_key_is_active_with_public_identifiers_only_and_not_cacheable()
    {
        var (userId, key, fullKey) = await DeveloperKeyAsync();

        var response = await IntrospectAsync(fullKey);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ApiClient.JsonAsync(response);
        Assert.True(body.GetProperty("active").GetBoolean());
        Assert.Equal(key.Id, body.GetProperty("apiKeyId").GetGuid());
        Assert.Equal(key.KeyId, body.GetProperty("keyId").GetString());
        Assert.Equal(userId, body.GetProperty("userId").GetGuid());
        Assert.Equal(["read"], body.GetProperty("scopes").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(["active", "apiKeyId", "keyId", "userId", "scopes"], body.EnumerateObject().Select(p => p.Name));
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(fullKey[17..], text);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    /// <summary>Mọi lý do không hợp lệ → CÙNG một thân <c>{"active":false}</c>, không nói lý do.</summary>
    [Fact]
    public async Task Every_invalid_reason_gives_the_same_inactive_body()
    {
        var revoked = await DeveloperKeyAsync();
        await Service.RevokeAsync(revoked.UserId, revoked.Key.Id, default);
        var disabled = await DeveloperKeyAsync();
        await _factory.Store.SetStatusAsync(disabled.UserId, AccountStatus.Disabled, null, null, TestData.Now, default);
        var demoted = await DeveloperKeyAsync();
        await _factory.Store.SetRoleAsync(demoted.UserId, Roles.User, TestData.Now, default);
        var good = await DeveloperKeyAsync();
        var wrongSecret = good.FullKey[..17] + new string('A', 43);

        var cases = new[]
        {
            revoked.FullKey, disabled.FullKey, demoted.FullKey, wrongSecret, "ewk_aaaaaaaaaaaa_" + new string('b', 43), "not-a-key", "", good.FullKey + "x",
        };
        foreach (var key in cases)
        {
            var response = await IntrospectAsync(key);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("""{"active":false}""", await response.Content.ReadAsStringAsync());
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    [InlineData(" ")]
    public async Task Missing_or_wrong_internal_key_is_401_without_touching_the_store(string? internalKey)
    {
        var (_, _, fullKey) = await DeveloperKeyAsync();
        var before = _keys.Lookups;

        var response = await IntrospectAsync(fullKey, internalKey);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("active", await response.Content.ReadAsStringAsync());
        Assert.Equal(before, _keys.Lookups);
    }

    [Fact]
    public async Task Internal_key_of_the_same_length_but_different_value_is_401()
    {
        var sameLength = TestData.NewSigningKey();
        Assert.Equal(_internalKey.Length, sameLength.Length);
        Assert.Equal(HttpStatusCode.Unauthorized, (await IntrospectAsync("x", sameLength)).StatusCode);
    }

    [Fact]
    public async Task Two_internal_key_headers_are_401_even_if_one_is_right()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, InternalEndpoints.IntrospectPath)
        {
            Content = new StringContent("""{"key":"x"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation(InternalEndpoints.KeyHeader, [_internalKey, _internalKey]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().SendAsync(request)).StatusCode);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"key":123}""")]
    [InlineData("")]
    public async Task Bad_body_is_400(string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, InternalEndpoints.IntrospectPath) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation(InternalEndpoints.KeyHeader, _internalKey);
        Assert.Equal(HttpStatusCode.BadRequest, (await _factory.CreateClient().SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Body_over_one_kilobyte_is_400()
    {
        var response = await IntrospectAsync(new string('a', 1100));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>Endpoint ở GỐC, KHÔNG dưới /api/v1 (route Gateway chỉ ánh xạ vào /api/v1/...); không có GET.</summary>
    [Theory]
    [InlineData("/api/v1/internal/api-keys/introspect")]
    [InlineData("/api/v1/api-keys/introspect")]
    public async Task Endpoint_is_not_reachable_under_api_v1(string path)
    {
        var (_, _, fullKey) = await DeveloperKeyAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await IntrospectAsync(fullKey, path: path)).StatusCode);
    }

    [Fact]
    public async Task Get_is_not_mapped()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, InternalEndpoints.IntrospectPath);
        request.Headers.TryAddWithoutValidation(InternalEndpoints.KeyHeader, _internalKey);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await _factory.CreateClient().SendAsync(request)).StatusCode);
    }

    /// <summary>Quyết định câu 14/18: INTERNAL_API_KEY rỗng = Tầng 2 tắt — endpoint không tồn tại, Identity vẫn chạy bình thường.</summary>
    [Fact]
    public async Task Without_an_internal_key_the_endpoint_does_not_exist_and_identity_still_runs()
    {
        using var plain = new IdentityApiFactory();
        var client = plain.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, InternalEndpoints.IntrospectPath) { Content = new StringContent("""{"key":"x"}""", Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation(InternalEndpoints.KeyHeader, "anything");

        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(request)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/alert-rules")).StatusCode);
    }

    [Fact]
    public async Task Logs_never_contain_the_internal_key_or_the_api_key_secret()
    {
        var (_, _, fullKey) = await DeveloperKeyAsync();
        await IntrospectAsync(fullKey);
        await IntrospectAsync(fullKey, "wrong-internal-key-value");
        await IntrospectAsync("ewk_aaaaaaaaaaaa_" + new string('Q', 43));

        Assert.Contains(_logs.Entries, e => e.Text.Contains("introspection active", StringComparison.Ordinal));
        Assert.DoesNotContain(_internalKey, _logs.AllText);
        Assert.DoesNotContain(fullKey[17..], _logs.AllText);
        Assert.DoesNotContain(new string('Q', 43), _logs.AllText);
        Assert.DoesNotContain("wrong-internal-key-value", _logs.AllText);
    }

    // ---------- khởi động ----------

    private static Exception? ValidateStartup(string? internalKey, string? jwtKey = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SigningKey"] = jwtKey ?? TestData.NewSigningKey(),
            ["Identity:Internal:ApiKey"] = internalKey,
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddOptions<InternalApiOptions>().Bind(config.GetSection(InternalApiOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<InternalApiOptions>, InternalApiOptionsValidator>();
        using var provider = services.BuildServiceProvider();
        try
        {
            provider.GetRequiredService<IStartupValidator>().Validate();
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
    }

    [Theory]
    [MemberData(nameof(ConfigurationTests.BadKeys), MemberType = typeof(ConfigurationTests))]
    public void Weak_internal_key_refuses_startup_and_is_never_printed(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            Assert.Null(ValidateStartup(key)); // rỗng = Tầng 2 tắt, không phải lỗi
            return;
        }

        var message = Assert.IsAssignableFrom<OptionsValidationException>(ValidateStartup(key)).ToString();
        Assert.Contains("Identity:Internal:ApiKey", message);
        Assert.Contains("INTERNAL_API_KEY", message);
        Assert.DoesNotContain(key.Trim(), message);
    }

    [Fact]
    public void Internal_key_equal_to_the_jwt_signing_key_refuses_startup()
    {
        var shared = TestData.NewSigningKey();
        var message = Assert.IsAssignableFrom<OptionsValidationException>(ValidateStartup(shared, shared)).Message;
        Assert.Contains("JWT_SIGNING_KEY", message);
        Assert.DoesNotContain(shared, message);
        Assert.Null(ValidateStartup(TestData.NewSigningKey()));
    }

    [Fact]
    public async Task Real_process_exits_with_code_1_on_a_weak_internal_key()
    {
        var (exitCode, output) = await IdentityProcess.RunAsync([], new Dictionary<string, string?>
        {
            ["Jwt__SigningKey"] = TestData.NewSigningKey(),
            ["Identity__Internal__ApiKey"] = "change-me-please-use-a-32-plus-char-key",
            ["ASPNETCORE_URLS"] = "http://127.0.0.1:0",
            ["ConnectionStrings__Default"] = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=1",
        });

        Assert.Equal(1, exitCode);
        Assert.Single(output.Split('\n'), line => line.Contains("Identity:Internal:ApiKey", StringComparison.Ordinal));
        Assert.DoesNotContain("change-me-please-use-a-32-plus-char-key", output);
        Assert.DoesNotContain("   at ", output);
    }

    [Fact]
    public void Appsettings_files_contain_no_internal_key()
    {
        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "appsettings*.json"))
        {
            Assert.DoesNotContain("\"Internal\"", File.ReadAllText(file));
        }
    }

    /// <summary>Đếm số lần tra key: ca khóa nội bộ sai phải KHÔNG chạm store.</summary>
    private sealed class CountingApiKeyStore(IApiKeyStore inner) : IApiKeyStore
    {
        private int _lookups;

        public int Lookups => Volatile.Read(ref _lookups);

        public Task<bool> TryCreateAsync(ApiKey key, int maxActive, CancellationToken ct) => inner.TryCreateAsync(key, maxActive, ct);

        public Task<IReadOnlyList<ApiKey>> ListAsync(Guid userId, CancellationToken ct) => inner.ListAsync(userId, ct);

        public Task<bool> RevokeAsync(Guid userId, Guid id, DateTimeOffset now, CancellationToken ct) => inner.RevokeAsync(userId, id, now, ct);

        public Task<ApiKey?> FindByKeyIdAsync(string keyId, CancellationToken ct)
        {
            Interlocked.Increment(ref _lookups);
            return inner.FindByKeyIdAsync(keyId, ct);
        }
    }
}
