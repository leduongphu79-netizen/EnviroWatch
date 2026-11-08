using EnviroWatch.Contracts.Regions;
using EnviroWatch.Identity.Api.Data;
using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.InMemory;
using EnviroWatch.Identity.Api.Domain.Rules;
using EnviroWatch.Identity.Api.Domain.SubscriptionSync;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using Npgsql;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>
/// Outbox theo trạng thái trên SQL THẬT (<c>identity_test_&lt;guid&gt;</c>). Mỗi ca bắt đầu bằng việc đánh dấu mọi user sẵn có của các test
/// khác là đã phát, nên "đang chờ" chỉ còn người do chính ca đó tạo.
/// </summary>
[Collection("postgres")]
public class PostgresSnapshotOutboxTests : IAsyncLifetime
{
    private static readonly Guid Hanoi = RegionCatalog.FindBySlug("hanoi")!.Id;
    private static readonly Guid Hcmc = RegionCatalog.FindBySlug("hcmc")!.Id;
    private static readonly Guid Rule = AlertRuleCatalog.FindByCode("aqi-unhealthy")!.Id;

    private readonly PostgresTestDatabase _db;
    private readonly PostgresUserStore _users;
    private readonly PostgresSubscriptionStore _subscriptions;
    private readonly PostgresSnapshotOutbox _outbox;

    public PostgresSnapshotOutboxTests(PostgresTestDatabase db)
    {
        _db = db;
        _users = new PostgresUserStore(db.DataSource);
        _subscriptions = new PostgresSubscriptionStore(db.DataSource);
        _outbox = new PostgresSnapshotOutbox(db.DataSource);
    }

    public Task InitializeAsync() => _db.ExecAsync("UPDATE users SET published_version = version");

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<UserAccount> CreateUserAsync()
    {
        var user = new UserAccount(Guid.NewGuid(), TestData.UniqueEmail("sync"), "Sync User", "$2a$10$notarealhashnotarealhashnotarealhashnotarealhashxx",
            Roles.User, AccountStatus.Active, 0, 1, TestData.Now, TestData.Now, null, null, null);
        Assert.True(await _users.TryCreateAsync(user, default));
        return user;
    }

    private Task<UpsertOutcome> UpsertAsync(Guid user, Guid region, string severity = "warning", IReadOnlyList<Guid>? rules = null, bool enabled = true) =>
        _subscriptions.UpsertAsync(user, region, severity, rules, enabled, 10, TestData.Now, default);

    private Task<long> VersionAsync(Guid user) => _db.ScalarAsync("SELECT version FROM users WHERE id = @id", ("id", user));

    private Task<long> PublishedAsync(Guid user) => _db.ScalarAsync("SELECT published_version FROM users WHERE id = @id", ("id", user));

    [Fact]
    public async Task New_user_is_pending_with_version_one_and_no_subscriptions()
    {
        var user = await CreateUserAsync();

        var pending = Assert.Single(await _outbox.ReadPendingAsync(10, default));

        Assert.Equal((user.Id, user.Email, user.DisplayName, AccountStatus.Active, 1L), (pending.UserId, pending.Email, pending.DisplayName, pending.Status, pending.Version));
        Assert.Empty(pending.Subscriptions);
    }

    [Fact]
    public async Task Pending_user_comes_with_every_subscription_and_exact_rule_ids()
    {
        var user = await CreateUserAsync();
        await UpsertAsync(user.Id, Hanoi, "critical", [Rule]);
        await UpsertAsync(user.Id, Hcmc, enabled: false);

        var pending = Assert.Single(await _outbox.ReadPendingAsync(10, default));

        Assert.Equal(3, pending.Version);
        var hanoi = Assert.Single(pending.Subscriptions, s => s.RegionId == Hanoi);
        Assert.Equal(("critical", true), (hanoi.MinSeverity, hanoi.Enabled));
        Assert.Equal([Rule], hanoi.RuleIds);
        var hcmc = Assert.Single(pending.Subscriptions, s => s.RegionId == Hcmc);
        Assert.False(hcmc.Enabled);
        Assert.Null(hcmc.RuleIds); // NULL trong DB = mọi luật, không phải mảng rỗng
    }

    [Fact]
    public async Task Marking_clears_pending_and_a_later_change_makes_it_pending_again()
    {
        var user = await CreateUserAsync();
        await _outbox.MarkPublishedAsync(user.Id, 1, default);
        Assert.Empty(await _outbox.ReadPendingAsync(10, default));
        Assert.Equal(0, await _outbox.CountPendingAsync(default));

        await UpsertAsync(user.Id, Hanoi);

        Assert.Equal(2, Assert.Single(await _outbox.ReadPendingAsync(10, default)).Version);
        Assert.Equal(1, await _outbox.CountPendingAsync(default));
    }

    [Fact]
    public async Task Marking_never_moves_backwards()
    {
        var user = await CreateUserAsync();
        await UpsertAsync(user.Id, Hanoi);
        await UpsertAsync(user.Id, Hcmc);

        await _outbox.MarkPublishedAsync(user.Id, 3, default);
        await _outbox.MarkPublishedAsync(user.Id, 2, default);

        Assert.Equal(3, await PublishedAsync(user.Id));
    }

    [Fact]
    public async Task Marking_an_older_version_leaves_the_user_pending()
    {
        var user = await CreateUserAsync();
        var read = Assert.Single(await _outbox.ReadPendingAsync(10, default));

        await UpsertAsync(user.Id, Hanoi); // đổi trong lúc publisher đang gửi bản đã đọc
        await _outbox.MarkPublishedAsync(user.Id, read.Version, default);

        Assert.Equal(2, Assert.Single(await _outbox.ReadPendingAsync(10, default)).Version);
    }

    [Fact]
    public async Task Limit_is_respected_and_order_is_by_id()
    {
        var created = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            created.Add((await CreateUserAsync()).Id);
        }

        var first = await _outbox.ReadPendingAsync(3, default);

        // Thứ tự uuid của Postgres khác Guid.CompareTo của .NET, nên lấy thứ tự chuẩn từ chính Postgres.
        var expected = new List<Guid>();
        await using (var cmd = _db.DataSource.CreateCommand("SELECT id FROM users WHERE id = ANY(@ids) ORDER BY id LIMIT 3"))
        {
            cmd.Parameters.AddWithValue("ids", created.ToArray());
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                expected.Add(r.GetGuid(0));
            }
        }

        Assert.Equal(expected, first.Select(u => u.UserId));
        Assert.Equal(5, await _outbox.CountPendingAsync(default));
    }

    [Fact]
    public async Task Limit_counts_users_not_subscription_rows()
    {
        for (var i = 0; i < 2; i++)
        {
            var user = await CreateUserAsync();
            await UpsertAsync(user.Id, Hanoi);
            await UpsertAsync(user.Id, Hcmc);
        }

        var pending = await _outbox.ReadPendingAsync(2, default);

        Assert.Equal(2, pending.Count);
        Assert.All(pending, p => Assert.Equal(2, p.Subscriptions.Count));
    }

    // ---- mỗi đường ghi của design §2.3 ----

    [Fact]
    public async Task Creating_and_updating_a_subscription_each_bump_version()
    {
        var user = await CreateUserAsync();

        await UpsertAsync(user.Id, Hanoi);
        Assert.Equal(2, await VersionAsync(user.Id));

        await UpsertAsync(user.Id, Hanoi, "critical", [AlertRuleCatalog.FindByCode("aqi-very-unhealthy")!.Id]);
        Assert.Equal(3, await VersionAsync(user.Id));
    }

    [Fact]
    public async Task Deleting_a_subscription_bumps_version_only_when_something_was_deleted()
    {
        var user = await CreateUserAsync();
        await UpsertAsync(user.Id, Hanoi);

        Assert.False(await _subscriptions.DeleteAsync(user.Id, Hcmc, default));
        Assert.Equal(2, await VersionAsync(user.Id));

        Assert.True(await _subscriptions.DeleteAsync(user.Id, Hanoi, default));
        Assert.Equal(3, await VersionAsync(user.Id));
    }

    [Fact]
    public async Task Refused_subscription_does_not_bump_version()
    {
        var user = await CreateUserAsync();

        var outcome = await _subscriptions.UpsertAsync(user.Id, Hanoi, "warning", null, true, maxPerUser: 0, TestData.Now, default);

        Assert.Equal(UpsertStatus.LimitReached, outcome.Status);
        Assert.Equal(1, await VersionAsync(user.Id));
    }

    [Fact]
    public async Task Disabling_and_enabling_bump_version_once_each()
    {
        var user = await CreateUserAsync();

        await _users.SetStatusAsync(user.Id, AccountStatus.Disabled, Guid.Empty, "test", TestData.Now, default);
        Assert.Equal(2, await VersionAsync(user.Id));
        await _users.SetStatusAsync(user.Id, AccountStatus.Disabled, Guid.Empty, "test", TestData.Now, default);
        Assert.Equal(2, await VersionAsync(user.Id));

        await _users.SetStatusAsync(user.Id, AccountStatus.Active, null, null, TestData.Now, default);
        Assert.Equal(3, await VersionAsync(user.Id));
    }

    [Fact]
    public async Task Changing_display_name_bumps_version()
    {
        var user = await CreateUserAsync();

        await _users.UpdateDisplayNameAsync(user.Id, "New Name", TestData.Now, default);

        Assert.Equal(2, await VersionAsync(user.Id));
        Assert.Equal("New Name", Assert.Single(await _outbox.ReadPendingAsync(10, default)).DisplayName);
    }

    [Fact]
    public async Task Role_password_and_token_changes_do_not_bump_version()
    {
        var user = await CreateUserAsync();

        await _users.SetRoleAsync(user.Id, Roles.Developer, TestData.Now, default);
        await _users.UpdatePasswordHashAsync(user.Id, "$2a$10$anotherhashanotherhashanotherhashanotherhashanother", bumpTokenVersion: true, TestData.Now, default);
        await _users.BumpTokenVersionAsync(user.Id, TestData.Now, default);

        Assert.Equal(1, await VersionAsync(user.Id));
    }

    [Fact]
    public async Task Disabled_user_is_read_with_its_status_and_subscriptions_kept()
    {
        var user = await CreateUserAsync();
        await UpsertAsync(user.Id, Hanoi);
        await _users.SetStatusAsync(user.Id, AccountStatus.Disabled, Guid.Empty, "test", TestData.Now, default);

        var pending = Assert.Single(await _outbox.ReadPendingAsync(10, default));

        Assert.Equal(AccountStatus.Disabled, pending.Status);
        Assert.Single(pending.Subscriptions); // SnapshotFactory mới là nơi quyết định không gửi
    }

    [Fact]
    public async Task Version_and_subscriptions_are_read_from_one_snapshot_under_concurrent_writes()
    {
        var user = await CreateUserAsync();
        await UpsertAsync(user.Id, Hanoi, "warning"); // version 2

        // Mỗi lần ghi: version chẵn luôn đi với warning, lẻ luôn đi với critical. Đọc lệch ảnh thì cặp đó sai.
        using var stop = new CancellationTokenSource();
        var writer = Task.Run(async () =>
        {
            for (var version = 3L; !stop.IsCancellationRequested; version++)
            {
                await UpsertAsync(user.Id, Hanoi, version % 2 == 0 ? "warning" : "critical");
            }
        });

        for (var i = 0; i < 1500; i++)
        {
            var pending = Assert.Single(await _outbox.ReadPendingAsync(10, default));
            var severity = Assert.Single(pending.Subscriptions).MinSeverity;
            Assert.Equal(pending.Version % 2 == 0 ? "warning" : "critical", severity);
        }

        stop.Cancel();
        await writer;
    }

    [Fact]
    public async Task Partial_index_serves_the_pending_query()
    {
        await using var conn = await _db.DataSource.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        // ROLLBACK ở cuối: không để 20 000 user rác lại cho các test khác.
        await using (var seed = new NpgsqlCommand(
            """
            INSERT INTO users (id, email, display_name, password_hash, version, published_version, created_at, updated_at)
            SELECT gen_random_uuid(), 'bulk' || g || '@identity-test.test', 'B', 'x', 1, 1, now(), now() FROM generate_series(1, 20000) g;
            ANALYZE users;
            """, conn, tx))
        {
            await seed.ExecuteNonQueryAsync();
        }

        var plan = new List<string>();
        await using (var explain = new NpgsqlCommand(
            "EXPLAIN SELECT id FROM users WHERE published_version < version ORDER BY id LIMIT 100", conn, tx))
        await using (var r = await explain.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                plan.Add(r.GetString(0));
            }
        }

        await tx.RollbackAsync();
        Assert.Contains(plan, line => line.Contains("ix_users_unpublished"));
    }

    [Fact]
    public async Task Bootstrapper_is_idempotent_with_the_new_index()
    {
        await _db.BootstrapAsync();
        await _db.BootstrapAsync();

        Assert.Equal(1, await _db.ScalarAsync("SELECT count(*) FROM pg_indexes WHERE indexname = 'ix_users_unpublished'"));
    }

    // ---- bản in-memory phải cùng ngữ nghĩa, vì test publisher dùng nó ----

    [Fact]
    public async Task In_memory_outbox_has_the_same_semantics()
    {
        var store = new InMemoryIdentityStore();
        var user = new UserAccount(Guid.NewGuid(), "m@test.invalid", "M", "x", Roles.User, AccountStatus.Active, 0, 1, TestData.Now, TestData.Now, null, null, null);
        await store.TryCreateAsync(user, default);
        await store.UpsertAsync(user.Id, Hanoi, "warning", null, true, 10, TestData.Now, default);

        var pending = Assert.Single(await store.ReadPendingAsync(10, default));
        Assert.Equal(2, pending.Version);
        Assert.Null(Assert.Single(pending.Subscriptions).RuleIds);

        await store.MarkPublishedAsync(user.Id, 2, default);
        await store.MarkPublishedAsync(user.Id, 1, default);
        Assert.Empty(await store.ReadPendingAsync(10, default));
        Assert.Equal(0, await store.CountPendingAsync(default));

        await store.DeleteAsync(user.Id, Hanoi, default);
        Assert.Equal(3, Assert.Single(await store.ReadPendingAsync(10, default)).Version);
    }
}
