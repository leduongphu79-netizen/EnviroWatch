using System.Security.Cryptography;
using System.Text;
using EnviroWatch.Identity.Api.Data;
using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Rules;
using EnviroWatch.Identity.Api.Domain.Security;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using Npgsql;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>
/// SQL THẬT trên database riêng <c>identity_test_&lt;guid&gt;</c> (có sẵn <c>SchemaMarkers</c> như Phase 0). Các ca đồng thời chứng minh
/// tính nguyên tử mà bản in-memory chỉ mô phỏng bằng khóa: UNIQUE email, xoay vòng token, throttle, giới hạn subscription.
/// </summary>
[Collection("postgres")]
public class PostgresStoreTests
{
    private readonly PostgresTestDatabase _db;
    private readonly PostgresUserStore _users;
    private readonly PostgresRefreshTokenStore _refresh;
    private readonly PostgresLoginThrottleStore _throttle;
    private readonly PostgresSubscriptionStore _subscriptions;

    public PostgresStoreTests(PostgresTestDatabase db)
    {
        _db = db;
        _users = new PostgresUserStore(db.DataSource);
        _refresh = new PostgresRefreshTokenStore(db.DataSource);
        _throttle = new PostgresLoginThrottleStore(db.DataSource);
        _subscriptions = new PostgresSubscriptionStore(db.DataSource);
    }

    private static UserAccount NewUser(string? email = null) => new(
        Guid.NewGuid(), email ?? TestData.UniqueEmail("pg"), "PG User", "$2a$10$notarealhashnotarealhashnotarealhashnotarealhashxx",
        Roles.User, AccountStatus.Active, 0, 1, TestData.Now, TestData.Now, null, null, null);

    private async Task<UserAccount> CreateAsync()
    {
        var user = NewUser();
        Assert.True(await _users.TryCreateAsync(user, default));
        return user;
    }

    [Fact]
    public async Task Bootstrapper_creates_all_tables_on_a_phase0_database_and_is_idempotent()
    {
        await _db.BootstrapAsync();
        await _db.BootstrapAsync();

        foreach (var table in new[] { "SchemaMarkers", "users", "subscriptions", "refresh_tokens", "login_throttle" })
        {
            Assert.Equal(1, await _db.ScalarAsync("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @t", ("t", table)));
        }

        Assert.Equal(1, await _db.ScalarAsync("SELECT count(*) FROM \"SchemaMarkers\""));
    }

    [Fact]
    public async Task Ten_concurrent_registrations_of_one_email_insert_exactly_one_row()
    {
        var email = TestData.UniqueEmail("race");
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => _users.TryCreateAsync(NewUser(email), default)));
        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(1, await _db.ScalarAsync("SELECT count(*) FROM users WHERE email = @e", ("e", email)));
    }

    [Fact]
    public async Task Database_rejects_a_non_normalized_email_even_if_code_forgot()
    {
        var ex = await Assert.ThrowsAsync<PostgresException>(() => _users.TryCreateAsync(NewUser("Upper@" + TestData.Domain), default));
        Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
    }

    [Fact]
    public async Task Status_and_role_changes_bump_versions_once()
    {
        var user = await CreateAsync();

        var disabled = await _users.SetStatusAsync(user.Id, AccountStatus.Disabled, Guid.Empty, "test", TestData.Now, default);
        Assert.Equal((1, 2L), (disabled!.TokenVersion, disabled.Version));
        var again = await _users.SetStatusAsync(user.Id, AccountStatus.Disabled, Guid.Empty, "test", TestData.Now, default);
        Assert.Equal((1, 2L), (again!.TokenVersion, again.Version));

        var enabled = await _users.SetStatusAsync(user.Id, AccountStatus.Active, null, null, TestData.Now, default);
        Assert.Equal((1, 3L, (DateTimeOffset?)null), (enabled!.TokenVersion, enabled.Version, enabled.DisabledAt));

        Assert.Equal(2, (await _users.SetRoleAsync(user.Id, Roles.Developer, TestData.Now, default))!.TokenVersion);
        Assert.Equal(2, (await _users.SetRoleAsync(user.Id, Roles.Developer, TestData.Now, default))!.TokenVersion);
        Assert.Null(await _users.SetRoleAsync(Guid.NewGuid(), Roles.Admin, TestData.Now, default));
    }

    [Fact]
    public async Task Bump_token_version_increments_by_one_and_reports_missing_users()
    {
        var user = await CreateAsync();
        Assert.True(await _users.BumpTokenVersionAsync(user.Id, TestData.Now, default));
        Assert.True(await _users.BumpTokenVersionAsync(user.Id, TestData.Now, default));
        Assert.Equal(2, (await _users.FindByIdAsync(user.Id, default))!.TokenVersion);
        Assert.False(await _users.BumpTokenVersionAsync(Guid.NewGuid(), TestData.Now, default));
    }

    [Fact]
    public async Task Concurrent_rotation_of_one_refresh_token_succeeds_exactly_once()
    {
        var user = await CreateAsync();
        var oldHash = RandomNumberGenerator.GetBytes(32);
        await _refresh.CreateAsync(new RefreshTokenRecord(Guid.NewGuid(), user.Id, Guid.NewGuid(), oldHash, TestData.Now, TestData.Now.AddDays(7), TestData.Now.AddDays(30), null, null), default);

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            _refresh.RotateAsync(oldHash, Guid.NewGuid(), RandomNumberGenerator.GetBytes(32), TestData.Now.AddHours(1), TimeSpan.FromDays(7), default)));

        var winner = Assert.Single(results, r => r is not null);
        Assert.Equal(TestData.Now.AddHours(1).AddDays(7), winner!.ExpiresAt);
        Assert.Equal(RevokeReasons.Rotated, (await _refresh.FindAsync(oldHash, default))!.RevokedReason);
        Assert.Equal(2, await _db.ScalarAsync("SELECT count(*) FROM refresh_tokens WHERE user_id = @u", ("u", user.Id)));
    }

    [Fact]
    public async Task Rotation_never_extends_past_the_family_expiry()
    {
        var user = await CreateAsync();
        var hash = RandomNumberGenerator.GetBytes(32);
        await _refresh.CreateAsync(new RefreshTokenRecord(Guid.NewGuid(), user.Id, Guid.NewGuid(), hash, TestData.Now, TestData.Now.AddDays(7), TestData.Now.AddDays(3), null, null), default);
        var rotated = await _refresh.RotateAsync(hash, Guid.NewGuid(), RandomNumberGenerator.GetBytes(32), TestData.Now.AddDays(1), TimeSpan.FromDays(7), default);
        Assert.Equal(TestData.Now.AddDays(3), rotated!.ExpiresAt);
    }

    [Fact]
    public async Task Twenty_concurrent_failures_are_all_counted()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var policy = new LoginThrottlePolicy(new LoginThrottleOptions { MaxFailures = 100 });
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => _throttle.RecordFailureAsync(key, s => policy.RegisterFailure(s, TestData.Now), TestData.Now, default)));
        Assert.Equal(20, (await _throttle.GetAsync(key, default))!.Failures);

        await _throttle.ClearAsync(key, default);
        Assert.Null(await _throttle.GetAsync(key, default));
    }

    [Fact]
    public async Task Fifteen_concurrent_new_subscriptions_respect_the_limit_of_10()
    {
        var user = await CreateAsync();
        var regions = EnviroWatch.Contracts.Regions.RegionCatalog.All.Take(15).Select(r => r.Id).ToArray();
        var outcomes = await Task.WhenAll(regions.Select(region =>
            _subscriptions.UpsertAsync(user.Id, region, "warning", null, true, 10, TestData.Now, default)));

        Assert.Equal(10, outcomes.Count(o => o.Status == UpsertStatus.Created));
        Assert.Equal(5, outcomes.Count(o => o.Status == UpsertStatus.LimitReached));
        Assert.Equal(10, await _db.ScalarAsync("SELECT count(*) FROM subscriptions WHERE user_id = @u", ("u", user.Id)));
        Assert.Equal(11, (await _users.FindByIdAsync(user.Id, default))!.Version); // 1 + 10 lần tạo
    }

    [Fact]
    public async Task Subscription_rows_are_isolated_per_user_in_sql()
    {
        var a = await CreateAsync();
        var b = await CreateAsync();
        var hanoi = EnviroWatch.Contracts.Regions.RegionCatalog.FindBySlug("hanoi")!.Id;
        var rules = new[] { AlertRuleCatalog.FindByCode("aqi-unhealthy")!.Id };

        Assert.Equal(UpsertStatus.Created, (await _subscriptions.UpsertAsync(a.Id, hanoi, "warning", rules, true, 10, TestData.Now, default)).Status);
        Assert.False(await _subscriptions.DeleteAsync(b.Id, hanoi, default));
        Assert.Empty(await _subscriptions.ListAsync(b.Id, default));

        var created = (await _subscriptions.UpsertAsync(b.Id, hanoi, "critical", null, false, 10, TestData.Now, default)).Subscription!;
        Assert.Equal(b.Id, created.UserId);

        var mine = Assert.Single(await _subscriptions.ListAsync(a.Id, default));
        Assert.Equal(rules, mine.RuleIds);
        Assert.Equal("warning", mine.MinSeverity);
        Assert.Null(Assert.Single(await _subscriptions.ListAsync(b.Id, default)).RuleIds);

        Assert.True(await _subscriptions.DeleteAsync(a.Id, hanoi, default));
        Assert.Single(await _subscriptions.ListAsync(b.Id, default));
    }

    [Fact]
    public async Task Upsert_for_a_missing_user_reports_it_instead_of_inserting()
    {
        var outcome = await _subscriptions.UpsertAsync(Guid.NewGuid(), Guid.NewGuid(), "warning", null, true, 10, TestData.Now, default);
        Assert.Equal(UpsertStatus.UserMissing, outcome.Status);
    }

    [Fact]
    public async Task Listing_pages_and_filters()
    {
        await CreateAsync();
        await CreateAsync();
        var page = await _users.ListAsync(new UserQuery(1, 1, Roles.User, AccountStatus.Active), default);
        Assert.Single(page.Items);
        Assert.True(page.Total >= 2);
        Assert.Empty((await _users.ListAsync(new UserQuery(100000, 100, null, null), default)).Items);
    }

    [Fact]
    public async Task Maintenance_deletes_only_expired_tokens_and_stale_throttle_rows()
    {
        var user = await CreateAsync();
        var expired = RandomNumberGenerator.GetBytes(32);
        var alive = RandomNumberGenerator.GetBytes(32);
        await _refresh.CreateAsync(new RefreshTokenRecord(Guid.NewGuid(), user.Id, Guid.NewGuid(), expired, TestData.Now.AddDays(-20), TestData.Now.AddDays(-13), TestData.Now.AddDays(10), null, null), default);
        await _refresh.CreateAsync(new RefreshTokenRecord(Guid.NewGuid(), user.Id, Guid.NewGuid(), alive, TestData.Now, TestData.Now.AddDays(7), TestData.Now.AddDays(30), TestData.Now, "rotated"), default);

        Assert.True(await _refresh.DeleteExpiredAsync(TestData.Now.AddDays(-1), default) >= 1);
        Assert.Null(await _refresh.FindAsync(expired, default));
        Assert.NotNull(await _refresh.FindAsync(alive, default)); // đã thu hồi nhưng chưa hết hạn: giữ để phát hiện dùng lại

        var stale = RandomNumberGenerator.GetBytes(32);
        await _throttle.RecordFailureAsync(stale, _ => new ThrottleState(1, TestData.Now.AddDays(-3), null), TestData.Now.AddDays(-3), default);
        Assert.True(await _throttle.DeleteStaleAsync(TestData.Now.AddDays(-1), default) >= 1);
        Assert.Null(await _throttle.GetAsync(stale, default));
    }

    [Fact]
    public async Task Full_login_stores_only_hashes_of_password_and_refresh_token()
    {
        using var factory = new IdentityApiFactory(stores: (_users, _refresh, _throttle, _subscriptions));
        var api = new ApiClient(factory.CreateClient());
        var email = TestData.UniqueEmail("hash");
        var login = await api.SignUpAsync(email);
        var refresh = login.GetProperty("refreshToken").GetString()!;
        var userId = login.GetProperty("user").GetProperty("id").GetGuid();

        var dump = await DumpRowsAsync(userId);
        Assert.DoesNotContain(TestData.Password, dump);
        Assert.DoesNotContain(refresh, dump);
        Assert.DoesNotContain(refresh[4..], dump);
        Assert.Contains(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refresh))), dump, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(@"^\$2[aby]\$10\$", (await _users.FindByIdAsync(userId, default))!.PasswordHash);

        // Luồng HTTP trên SQL thật: refresh, subscription, me.
        var rotated = await api.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh });
        Assert.Equal(System.Net.HttpStatusCode.OK, rotated.StatusCode);
        var token = (await ApiClient.JsonAsync(rotated)).GetProperty("accessToken").GetString()!;
        Assert.Equal(System.Net.HttpStatusCode.Created, (await api.PutJsonAsync("/api/v1/me/subscriptions/hcmc", new { rules = new[] { "aqi-unhealthy" } }, token)).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await api.GetAsync("/api/v1/me", token)).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await api.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh })).StatusCode);
    }

    /// <summary>Mọi cột của mọi dòng liên quan tới user, dạng text (bytea thành hex) — để quét bí mật.</summary>
    private async Task<string> DumpRowsAsync(Guid userId)
    {
        var sb = new StringBuilder();
        foreach (var sql in new[]
        {
            "SELECT to_jsonb(u)::text FROM users u WHERE id = @u",
            "SELECT to_jsonb(t)::text || encode(t.token_hash, 'hex') FROM refresh_tokens t WHERE user_id = @u",
            "SELECT to_jsonb(s)::text FROM subscriptions s WHERE user_id = @u",
        })
        {
            await using var cmd = _db.DataSource.CreateCommand(sql);
            cmd.Parameters.AddWithValue("u", userId);
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                sb.AppendLine(r.GetString(0));
            }
        }

        return sb.ToString();
    }
}
