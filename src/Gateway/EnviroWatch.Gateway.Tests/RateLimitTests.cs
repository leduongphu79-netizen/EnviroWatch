using System.Net;
using EnviroWatch.Gateway.RateLimiting;
using EnviroWatch.Gateway.Tests.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Gateway.Tests;

/// <summary>Giới hạn tần suất (design §4, quyết định câu 6–8 và bổ sung §14).</summary>
public class RateLimitTests
{
    private const string Data = "/api/environmental/map";

    private static GatewayFactory With(params (string Key, string Value)[] settings) =>
        new(settings.ToDictionary(s => "Gateway:RateLimiting:" + s.Key, s => (string?)s.Value));

    private static async Task<HttpStatusCode[]> Burst(HttpClient client, int count, Func<HttpRequestMessage> request)
    {
        var codes = new HttpStatusCode[count];
        for (var i = 0; i < count; i++)
        {
            codes[i] = (await client.SendAsync(request())).StatusCode;
        }

        return codes;
    }

    private static void AssertAllowedThenBlocked(HttpStatusCode[] codes, int allowed)
    {
        Assert.All(codes.Take(allowed), c => Assert.Equal(HttpStatusCode.OK, c));
        Assert.All(codes.Skip(allowed), c => Assert.Equal(HttpStatusCode.TooManyRequests, c));
    }

    [Fact]
    public async Task Rejection_is_429_problem_with_a_positive_integer_retry_after_and_is_not_forwarded()
    {
        using var f = With(("DataAnonymous", "2"));
        var client = f.Client();
        await client.Get(Data);
        await client.Get(Data);
        var before = f.Stub.Requests.Count;

        var blocked = await client.Get(Data);

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal("too-many-requests", await blocked.ProblemCode());
        var retryAfter = int.Parse(blocked.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(retryAfter, 1, 60);
        Assert.Equal(before, f.Stub.Requests.Count);
    }

    // ---------- Retry-After = độ dài CẢ cửa sổ, từ cấu hình, cho mọi lớp (quyết định sau Bước 3b) ----------

    public static TheoryData<string, string, string?, int> EveryLayer => new()
    {
        { "Flood", "/health", null, 60 },
        { "AuthStrict", "/api/identity/auth/login", null, 60 },
        { "AuthToken", "/api/identity/auth/refresh", null, 60 },
        { "DataAnonymous", Data, null, 60 },
        { "DataUser", Data, "user", 60 },
        { "Account", "/api/identity/me", "user", 60 },
    };

    private static async Task<HttpResponseMessage> FirstRejection(GatewayFactory f, string path, string? role)
    {
        var client = f.Client();
        var token = role is null ? null : f.Token(role);
        var method = path.Contains("/auth/", StringComparison.Ordinal) ? HttpMethod.Post : HttpMethod.Get;
        for (var i = 0; i < 10; i++)
        {
            var r = await client.Send(method, path, token);
            if (r.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return r;
            }
        }

        throw new InvalidOperationException("no 429 within 10 requests");
    }

    private static int RetryAfterSeconds(HttpResponseMessage r) =>
        int.Parse(r.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [MemberData(nameof(EveryLayer))]
    public async Task Retry_after_is_the_whole_window_for_every_layer(string limit, string path, string? role, int expectedSeconds)
    {
        var settings = new List<(string, string)> { (limit, "1") };
        if (limit == "Flood")
        {
            settings.AddRange(new[] { "DataAnonymous", "DataUser", "DataDeveloper", "AuthStrict", "AuthToken", "Account", "Introspect" }.Select(k => (k, "1")));
            settings[0] = ("Flood", "2");
        }

        using var f = With(settings.ToArray());
        var rejected = await FirstRejection(f, path, role);

        Assert.Equal(expectedSeconds, RetryAfterSeconds(rejected));
        Assert.Equal("too-many-requests", await rejected.ProblemCode());
    }

    [Theory]
    [InlineData("00:02:00", "6", 120)]
    [InlineData("00:05:00", "10", 300)]
    [InlineData("00:00:30", "3", 30)]
    [InlineData("00:00:01.500", "1", 2)]   // làm tròn LÊN, luôn ≥ 1
    public async Task Retry_after_follows_the_configured_window(string window, string segments, int expectedSeconds)
    {
        using var f = With(("DataAnonymous", "1"), ("Window", window), ("SegmentsPerWindow", segments));
        var rejected = await FirstRejection(f, Data, null);
        var seconds = RetryAfterSeconds(rejected);
        Assert.Equal(expectedSeconds, seconds);
        Assert.True(seconds > 0);
    }

    [Fact]
    public async Task Flood_limit_covers_every_request_including_health_and_unknown_paths()
    {
        using var f = With(("Flood", "4"), ("DataAnonymous", "1"), ("DataUser", "1"), ("DataDeveloper", "1"), ("AuthStrict", "1"),
            ("AuthToken", "1"), ("Account", "1"), ("Introspect", "1"));
        var client = f.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.Get("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.Get("/nope")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.Get("/")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.Get(Data)).StatusCode);

        var blocked = await client.Get("/health");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal("too-many-requests", await blocked.ProblemCode());

        // IP khác không bị ảnh hưởng.
        Assert.Equal(HttpStatusCode.OK, (await client.Get("/health", ip: "203.0.113.99")).StatusCode);
    }

    [Fact]
    public async Task Auth_strict_limits_login_register_and_password_change_per_ip()
    {
        using var f = With(("AuthStrict", "3"));
        var client = f.Client();
        var token = f.Token();
        var codes = new[]
        {
            (await client.Send(HttpMethod.Post, "/api/identity/auth/login")).StatusCode,
            (await client.Send(HttpMethod.Post, "/api/identity/auth/register")).StatusCode,
            (await client.Send(HttpMethod.Post, "/api/identity/me/password", token)).StatusCode,
            (await client.Send(HttpMethod.Post, "/api/identity/auth/login")).StatusCode,
        };
        AssertAllowedThenBlocked(codes, 3);
        Assert.Equal(HttpStatusCode.OK, (await client.Send(HttpMethod.Post, "/api/identity/auth/login", ip: "198.51.100.1")).StatusCode);

        // auth-token là phân vùng riêng.
        Assert.Equal(HttpStatusCode.OK, (await client.Send(HttpMethod.Post, "/api/identity/auth/refresh")).StatusCode);
    }

    [Fact]
    public async Task Auth_token_limits_refresh_and_logout_per_ip()
    {
        using var f = With(("AuthToken", "2"));
        var client = f.Client();
        AssertAllowedThenBlocked(
            await Burst(client, 3, () => HttpExtensions.Request(HttpMethod.Post, "/api/identity/auth/refresh")), 2);
    }

    [Fact]
    public async Task Data_partitions_anonymous_by_ip_and_users_by_subject_without_mixing()
    {
        using var f = With(("DataAnonymous", "2"), ("DataUser", "3"));
        var client = f.Client();
        AssertAllowedThenBlocked(await Burst(client, 3, () => HttpExtensions.Request(HttpMethod.Get, Data)), 2);

        // Cùng IP đã cạn hạn mức ẩn danh, nhưng người đăng nhập có phân vùng riêng (hạn mức user).
        var alice = f.Token();
        AssertAllowedThenBlocked(await Burst(client, 4, () => HttpExtensions.Request(HttpMethod.Get, Data, alice)), 3);
        var bob = f.Token();
        Assert.Equal(HttpStatusCode.OK, (await client.Get(Data, bob)).StatusCode);

        // Cùng người dùng từ IP khác vẫn là phân vùng của người đó.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.Get(Data, alice, "198.51.100.2")).StatusCode);
    }

    [Fact]
    public async Task Account_limit_is_per_user()
    {
        using var f = With(("Account", "2"));
        var client = f.Client();
        var alice = f.Token();
        AssertAllowedThenBlocked(await Burst(client, 3, () => HttpExtensions.Request(HttpMethod.Get, "/api/identity/me", alice)), 2);
        Assert.Equal(HttpStatusCode.OK, (await client.Get("/api/identity/me", f.Token())).StatusCode);
    }

    /// <summary>Câu 10: notification dùng chung policy <c>account</c>, và chung NGÂN SÁCH với /me của cùng người dùng (Bước 3c đo tab thăm dò).</summary>
    [Fact]
    public async Task Notification_routes_share_the_account_budget_of_the_user()
    {
        using var f = With(("Account", "2"));
        var client = f.Client();
        var alice = f.Token();

        Assert.Equal(HttpStatusCode.OK, (await client.Get("/api/notifications/unread-count", alice)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.Get("/api/identity/me", alice)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.Get("/api/notifications", alice)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.Get("/api/notifications", f.Token())).StatusCode);
    }

    [Fact]
    public async Task Spoofed_forwarding_headers_do_not_escape_the_ip_partition()
    {
        using var f = With(("DataAnonymous", "2"));
        var client = f.Client();
        var n = 0;
        var codes = await Burst(client, 5, () =>
        {
            n++;
            var r = HttpExtensions.Request(HttpMethod.Get, Data);
            r.Headers.TryAddWithoutValidation("X-Forwarded-For", $"192.0.2.{n}");
            r.Headers.TryAddWithoutValidation("Forwarded", $"for=192.0.2.{n}");
            r.Headers.TryAddWithoutValidation("X-Real-IP", $"192.0.2.{n}");
            r.Headers.TryAddWithoutValidation("X-Client-IP", $"192.0.2.{n}");
            return r;
        });
        AssertAllowedThenBlocked(codes, 2);

        // Và service phía sau thấy IP thật, không phải giá trị client gửi.
        Assert.All(f.Stub.Requests, r => Assert.Equal(GatewayFactory.DefaultRemoteIp, r.Header("X-Forwarded-For")));
    }

    [Fact]
    public async Task Ipv6_clients_are_grouped_by_64_prefix()
    {
        using var f = With(("DataAnonymous", "2"));
        var client = f.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.Get(Data, ip: "2001:db8:1:2::1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.Get(Data, ip: "2001:db8:1:2:ffff:ffff:ffff:ffff")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.Get(Data, ip: "2001:db8:1:2:abcd::9")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.Get(Data, ip: "2001:db8:1:3::1")).StatusCode);

        // IPv4-mapped-IPv6 là cùng một IPv4.
        Assert.Equal(HttpStatusCode.OK, (await client.Get(Data, ip: "198.51.100.9")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.Get(Data, ip: "::ffff:198.51.100.9")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.Get(Data, ip: "198.51.100.9")).StatusCode);
    }

    [Fact]
    public async Task Limit_resets_after_the_window()
    {
        using var f = With(("DataAnonymous", "2"), ("Window", "00:00:01"), ("SegmentsPerWindow", "1"));
        var client = f.Client();
        AssertAllowedThenBlocked(await Burst(client, 3, () => HttpExtensions.Request(HttpMethod.Get, Data)), 2);

        // Limiter của framework không nhận TimeProvider (design §11.3): chờ thật hơn một cửa sổ.
        await Task.Delay(TimeSpan.FromMilliseconds(1600));
        Assert.Equal(HttpStatusCode.OK, (await client.Get(Data)).StatusCode);
    }

    /// <summary>KnownProxies: chỉ kết nối TỪ proxy đã khai báo mới được dùng X-Forwarded-For.</summary>
    [Fact]
    public async Task Forwarded_for_is_trusted_only_from_a_configured_proxy()
    {
        using var f = new GatewayFactory(new Dictionary<string, string?>
        {
            ["Gateway:ForwardedHeaders:KnownProxies:0"] = "10.0.0.5",
            ["Gateway:RateLimiting:DataAnonymous"] = "2",
        });
        var client = f.Client();

        HttpRequestMessage ViaProxy(string clientIp, string connectionIp = "10.0.0.5")
        {
            var r = HttpExtensions.Request(HttpMethod.Get, Data, ip: connectionIp);
            r.Headers.TryAddWithoutValidation("X-Forwarded-For", clientIp);
            return r;
        }

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(ViaProxy("198.51.100.20"))).StatusCode);
        Assert.Equal("198.51.100.20", f.Stub.Last.Header("X-Forwarded-For"));
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(ViaProxy("198.51.100.20"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(ViaProxy("198.51.100.20"))).StatusCode);

        // Người khác sau cùng proxy có phân vùng riêng.
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(ViaProxy("198.51.100.21"))).StatusCode);

        // Kết nối KHÔNG từ proxy: header bị bỏ qua, phân vùng là IP kết nối.
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(ViaProxy("198.51.100.20", "203.0.113.50"))).StatusCode);
        Assert.Equal("203.0.113.50", f.Stub.Last.Header("X-Forwarded-For"));
    }

    [Fact]
    public async Task Loopback_is_not_trusted_as_a_proxy_by_default()
    {
        using var f = With(("DataAnonymous", "1"));
        var client = f.Client();
        HttpRequestMessage FromLoopback(int n)
        {
            var r = HttpExtensions.Request(HttpMethod.Get, Data, ip: "127.0.0.1");
            r.Headers.TryAddWithoutValidation("X-Forwarded-For", $"192.0.2.{n}");
            return r;
        }

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(FromLoopback(1))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(FromLoopback(2))).StatusCode);
    }

    /// <summary>Trần phân vùng (design §4.2): IP mới dùng chung phân vùng tràn khi bảng đầy.</summary>
    [Fact]
    public async Task New_clients_share_the_overflow_partition_when_the_table_is_full()
    {
        using var f = With(("MaxPartitions", "2"), ("OverflowPermitLimit", "3"));
        var client = f.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.Get(Data, ip: "198.51.100.1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.Get(Data, ip: "198.51.100.2")).StatusCode);

        var overflow = new List<HttpStatusCode>();
        for (var i = 3; i <= 6; i++)
        {
            overflow.Add((await client.Get(Data, ip: $"198.51.100.{i}")).StatusCode);
        }

        AssertAllowedThenBlocked(overflow.ToArray(), 3);

        // IP đã có chỗ không bị ảnh hưởng.
        Assert.Equal(HttpStatusCode.OK, (await client.Get(Data, ip: "198.51.100.1")).StatusCode);
    }

    // ---------- ClientPartitionRegistry (thuần, đồng hồ điều khiển) ----------

    private static (ClientPartitionRegistry Registry, ListLogger Log, ManualTimeProvider Time) Registry(int max)
    {
        var time = new ManualTimeProvider(TestData.Now);
        var log = new ListLogger();
        var options = Options.Create(new GatewayOptions { RateLimiting = { MaxPartitions = max } });
        return (new ClientPartitionRegistry(options, time, log), log, time);
    }

    [Fact]
    public void Full_table_logs_exactly_one_warning_per_minute()
    {
        var (registry, log, time) = Registry(3);
        for (var i = 0; i < 1000; i++)
        {
            registry.Resolve("v4:198.51.100." + i);
        }

        Assert.Equal(3, registry.Count);
        Assert.Single(log.Warnings);
        Assert.Contains("overflow", log.Warnings[0]);

        time.Advance(TimeSpan.FromSeconds(59));
        registry.Resolve("v4:192.0.2.1");
        Assert.Single(log.Warnings);

        time.Advance(TimeSpan.FromSeconds(1));
        registry.Resolve("v4:192.0.2.2");
        registry.Resolve("v4:192.0.2.3");
        Assert.Equal(2, log.Warnings.Count);
    }

    [Fact]
    public void Idle_clients_are_swept_so_the_table_frees_up()
    {
        var (registry, _, time) = Registry(2);
        Assert.Equal("v4:a", registry.Resolve("v4:a"));
        Assert.Equal("v4:b", registry.Resolve("v4:b"));
        Assert.Equal(ClientPartitionRegistry.Overflow, registry.Resolve("v4:c"));

        time.Advance(TimeSpan.FromMinutes(1));
        registry.Resolve("v4:a");                    // a còn hoạt động
        time.Advance(TimeSpan.FromMinutes(1.5));
        Assert.Equal("v4:c", registry.Resolve("v4:c")); // b rảnh > 2 cửa sổ đã bị dọn
        Assert.Equal(2, registry.Count);
    }

    [Fact]
    public void Hundred_thousand_distinct_networks_never_exceed_the_cap()
    {
        var (registry, log, _) = Registry(100_000);
        var before = GC.GetTotalMemory(forceFullCollection: true);
        for (var i = 0; i < 150_000; i++)
        {
            registry.Resolve($"v4:{i >> 16}.{(i >> 8) & 255}.{i & 255}.1");
        }

        var after = GC.GetTotalMemory(forceFullCollection: true);
        Assert.Equal(100_000, registry.Count);
        Assert.Single(log.Warnings);

        // Ước lượng thô (không phải bảo đảm): bảng 100 000 khóa phải dưới 50 MB.
        Assert.InRange(after - before, 0, 50L * 1024 * 1024);
    }

    private sealed class ListLogger : ILogger<ClientPartitionRegistry>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }
}
