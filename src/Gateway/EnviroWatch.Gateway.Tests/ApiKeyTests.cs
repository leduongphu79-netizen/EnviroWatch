using System.Net;
using EnviroWatch.Gateway.ApiKeys;
using EnviroWatch.Gateway.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace EnviroWatch.Gateway.Tests;

/// <summary>Tầng 2 — API key qua introspect Identity (design §8–§9, quyết định câu 14, 15, 18, 19). Identity là bản giả, không mạng.</summary>
public class ApiKeyTests
{
    private const string Data = "/api/environmental/map";

    private static GatewayFactory Create(out IntrospectionStub identity, params (string Key, string Value)[] settings)
    {
        identity = new IntrospectionStub();
        var all = new Dictionary<string, string?> { ["Gateway:Introspection:InternalKey"] = TestData.NewSigningKey() };
        foreach (var (k, v) in settings)
        {
            all[k] = v;
        }

        return new GatewayFactory(all, introspection: identity);
    }

    private static Task<HttpResponseMessage> WithKey(GatewayFactory f, string key, string path = Data, string? ip = null) =>
        f.Client().Send(HttpMethod.Get, path, ip: ip, apiKey: key);

    [Fact]
    public async Task Valid_key_is_accepted_and_neither_the_key_nor_a_token_reaches_the_service()
    {
        using var f = Create(out var identity);
        var key = identity.Activate();

        var response = await WithKey(f, key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(f.Stub.Last.Has("X-Api-Key"));
        Assert.False(f.Stub.Last.Has("Authorization"));
        var call = Assert.Single(identity.Received);
        Assert.Equal(("POST", "/internal/api-keys/introspect"), (call.Method, call.Path));
        Assert.Equal(f.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<GatewayOptions>>().Value.Introspection.InternalKey, call.InternalKey);
        Assert.Contains(key, call.Body);
    }

    [Fact]
    public async Task Valid_key_has_the_developer_quota_separate_from_the_ip()
    {
        using var f = Create(out var identity, ("Gateway:RateLimiting:DataDeveloper", "3"), ("Gateway:RateLimiting:DataAnonymous", "1"));
        var key = identity.Activate();
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            codes.Add((await WithKey(f, key)).StatusCode);
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], codes);

        // Một key khác cùng IP có phân vùng riêng; ẩn danh cùng IP cũng vậy.
        Assert.Equal(HttpStatusCode.OK, (await WithKey(f, identity.Activate())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.Client().Get(Data)).StatusCode);
    }

    /// <summary>Độ trễ thu hồi = TTL dương (60 s): thu hồi ở Identity vẫn qua tới giây 59, giây 60 hỏi lại và bị 401.</summary>
    [Fact]
    public async Task Revocation_takes_effect_when_the_positive_cache_entry_expires()
    {
        using var f = Create(out var identity);
        var key = identity.Activate();
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await WithKey(f, key)).StatusCode);
        }

        Assert.Equal(1, identity.Calls);
        identity.Revoke(key);

        f.Time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(HttpStatusCode.OK, (await WithKey(f, key)).StatusCode);
        Assert.Equal(1, identity.Calls);

        f.Time.Advance(TimeSpan.FromSeconds(1));
        var revoked = await WithKey(f, key);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        Assert.Equal("invalid-api-key", await revoked.ProblemCode());
        Assert.Equal(2, identity.Calls);
    }

    [Fact]
    public async Task Unknown_key_is_negatively_cached_for_ten_seconds()
    {
        using var f = Create(out var identity);
        var key = IntrospectionStub.NewKey();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await WithKey(f, key)).StatusCode);
        }

        Assert.Equal(1, identity.Calls);
        f.Time.Advance(TimeSpan.FromSeconds(9));
        await WithKey(f, key);
        Assert.Equal(1, identity.Calls);

        identity.Activate(key);
        f.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.OK, (await WithKey(f, key)).StatusCode);
        Assert.Equal(2, identity.Calls);
    }

    public static TheoryData<string> Malformed => new()
    {
        " ",
        "ewk_",
        "not-a-key",
        "ewk_ABCDEFGHIJKL_" + new string('a', 43),
        "ewk_abcdefghijk1_" + new string('a', 43),
        "ewk_abcdefghijkl-" + new string('a', 43),
        "ewk_abcdefghijkl_" + new string('a', 42),
        "ewk_abcdefghijkl_" + new string('a', 44),
        "ewk_abcdefghijkl_" + new string('a', 42) + "=",
        "EWK_abcdefghijkl_" + new string('a', 43),
        "Bearer ewk_abcdefghijkl_" + new string('a', 36),
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public async Task Malformed_key_is_401_without_asking_identity(string key)
    {
        using var f = Create(out var identity);
        var response = await WithKey(f, key);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid-api-key", await response.ProblemCode());
        Assert.Equal(0, identity.Calls);
    }

    /// <summary>HttpClient không gửi header rỗng: gửi thô qua TestServer. Header có mặt mà rỗng vẫn là credential sai → 401, không hạ xuống ẩn danh.</summary>
    [Fact]
    public async Task Empty_api_key_header_is_401_not_anonymous()
    {
        using var f = Create(out var identity);
        var ctx = await f.Server.SendAsync(c =>
        {
            c.Request.Method = "GET";
            c.Request.Path = Data;
            c.Request.Headers["X-Api-Key"] = string.Empty;
        });
        Assert.Equal(401, ctx.Response.StatusCode);
        Assert.Equal(0, identity.Calls);
        Assert.Empty(f.Stub.Requests);
    }

    /// <summary>CHỐNG KHUẾCH ĐẠI: 1 000 key rác đúng định dạng, mỗi cái khác nhau, từ một IP → Identity nhận đúng hạn mức L2 (20).</summary>
    [Fact]
    public async Task Flood_of_distinct_garbage_keys_from_one_ip_never_exceeds_the_introspect_limit()
    {
        using var f = Create(out var identity, ("Gateway:RateLimiting:Introspect", "20"));
        var client = f.Client();
        var codes = new Dictionary<HttpStatusCode, int>();
        for (var i = 0; i < 1000; i++)
        {
            var status = (await client.Send(HttpMethod.Get, Data, apiKey: IntrospectionStub.NewKey())).StatusCode;
            codes[status] = codes.GetValueOrDefault(status) + 1;
        }

        Assert.Equal(20, identity.Calls);
        Assert.Equal(20, codes[HttpStatusCode.Unauthorized]);
        Assert.Equal(980, codes[HttpStatusCode.TooManyRequests]);

        // IP khác có hạn mức L2 riêng; key hợp lệ đã cache không tiêu hạn mức L2.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Send(HttpMethod.Get, Data, ip: "198.51.100.200", apiKey: IntrospectionStub.NewKey())).StatusCode);
        Assert.Equal(21, identity.Calls);
    }

    [Fact]
    public async Task Introspect_limit_reply_is_429_with_retry_after()
    {
        using var f = Create(out _, ("Gateway:RateLimiting:Introspect", "1"));
        await WithKey(f, IntrospectionStub.NewKey());
        var limited = await WithKey(f, IntrospectionStub.NewKey());
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("too-many-requests", await limited.ProblemCode());

        // Retry-After = cả cửa sổ (mặc định 60 s), như mọi lớp khác.
        Assert.Equal("60", limited.Headers.GetValues("Retry-After").Single());
    }

    [Fact]
    public async Task Concurrent_requests_with_the_same_new_key_cause_one_identity_call()
    {
        using var f = Create(out var identity);
        identity.Delay = TimeSpan.FromMilliseconds(300);
        var key = identity.Activate();
        var client = f.Client();

        var responses = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => client.Send(HttpMethod.Get, Data, apiKey: key)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, identity.Calls);
    }

    [Theory]
    [InlineData(IntrospectionStub.Failure.Throw)]
    [InlineData(IntrospectionStub.Failure.Slow)]
    [InlineData(IntrospectionStub.Failure.Status500)]
    [InlineData(IntrospectionStub.Failure.Status401)]
    [InlineData(IntrospectionStub.Failure.Garbage)]
    [InlineData(IntrospectionStub.Failure.WrongKeyId)]
    [InlineData(IntrospectionStub.Failure.NonOkWithActiveBody)]
    public async Task Identity_failure_fails_closed_with_503_and_is_not_cached(IntrospectionStub.Failure failure)
    {
        using var f = Create(out var identity, ("Gateway:Introspection:Timeout", "00:00:00.300"));
        var key = identity.Activate();
        identity.Mode = failure;

        var response = await WithKey(f, key);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("service-unavailable", await response.ProblemCode());
        Assert.Equal("5", response.Headers.GetValues("Retry-After").Single());
        Assert.Empty(f.Stub.Requests);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("identity-api", body);
        Assert.DoesNotContain("Exception", body);

        identity.Mode = IntrospectionStub.Failure.None;
        Assert.Equal(HttpStatusCode.OK, (await WithKey(f, key)).StatusCode);
        Assert.Equal(2, identity.Calls);
    }

    /// <summary>Không "stale-if-error": key đã cache vẫn qua tới hết TTL khi Identity sập, sau đó 503 — không được kéo dài.</summary>
    [Fact]
    public async Task Cached_key_survives_an_identity_outage_only_until_its_ttl()
    {
        using var f = Create(out var identity);
        var key = identity.Activate();
        Assert.Equal(HttpStatusCode.OK, (await WithKey(f, key)).StatusCode);

        identity.Mode = IntrospectionStub.Failure.Throw;
        f.Time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(HttpStatusCode.OK, (await WithKey(f, key)).StatusCode);
        f.Time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await WithKey(f, key)).StatusCode);
    }

    [Fact]
    public async Task Jwt_and_anonymous_requests_do_not_depend_on_identity()
    {
        using var f = Create(out var identity);
        identity.Mode = IntrospectionStub.Failure.Throw;
        Assert.Equal(HttpStatusCode.OK, (await f.Client().Get(Data, f.Token())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.Client().Get(Data)).StatusCode);
        Assert.Equal(0, identity.Calls);
    }

    [Fact]
    public async Task Global_concurrency_limit_rejects_with_503_instead_of_piling_onto_identity()
    {
        using var f = Create(out var identity, ("Gateway:Introspection:MaxConcurrent", "1"), ("Gateway:Introspection:QueueLimit", "0"));
        identity.Delay = TimeSpan.FromMilliseconds(500);
        var client = f.Client();
        var a = identity.Activate();
        var b = identity.Activate();

        var responses = await Task.WhenAll(client.Send(HttpMethod.Get, Data, apiKey: a), client.Send(HttpMethod.Get, Data, ip: "198.51.100.3", apiKey: b));

        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.ServiceUnavailable);
        Assert.Equal(1, identity.Calls);
    }

    [Fact]
    public async Task Api_key_on_identity_routes_or_unknown_paths_never_triggers_introspection()
    {
        using var f = Create(out var identity);
        var key = identity.Activate();
        Assert.Equal(HttpStatusCode.Unauthorized, (await WithKey(f, key, "/api/identity/alert-rules")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await WithKey(f, key, "/api/identity/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await WithKey(f, key, "/api/identity/internal/api-keys/introspect")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await WithKey(f, key, "/health")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Client().Send(HttpMethod.Get, Data, f.Token(), apiKey: key)).StatusCode);
        Assert.Equal(0, identity.Calls);
    }

    [Fact]
    public async Task Cache_is_keyed_by_sha256_and_never_holds_the_raw_key()
    {
        using var f = Create(out var identity);
        var keys = Enumerable.Range(0, 5).Select(_ => identity.Activate()).ToList();
        foreach (var k in keys)
        {
            await WithKey(f, k);
        }

        var cache = f.Services.GetRequiredService<IntrospectionCache>();
        Assert.Equal(5, cache.Keys.Count);
        Assert.All(cache.Keys, k => Assert.Matches("^[0-9a-f]{64}$", k));
        Assert.All(keys, k => Assert.Contains(IntrospectionCache.CacheKey(k), cache.Keys));
        Assert.All(keys, k => Assert.DoesNotContain(cache.Keys, c => c.Contains(k[17..], StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Cache_never_grows_beyond_its_cap()
    {
        using var f = Create(out _, ("Gateway:Introspection:CacheMaxEntries", "100"), ("Gateway:RateLimiting:Introspect", "100000"));
        var client = f.Client();
        for (var i = 0; i < 250; i++)
        {
            await client.Send(HttpMethod.Get, Data, apiKey: IntrospectionStub.NewKey());
        }

        Assert.InRange(f.Services.GetRequiredService<IntrospectionCache>().Count, 1, 100);
    }
}
