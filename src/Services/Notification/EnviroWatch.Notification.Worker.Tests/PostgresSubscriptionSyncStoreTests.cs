using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Domain.SubscriptionSync;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using Npgsql;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>
/// Áp snapshot trên Postgres THẬT (<c>notification_test_&lt;guid&gt;</c>): cổng Version, về hưu, giữ <c>id</c> / cooldown / FK, hủy mail còn nợ,
/// và hoàn tác toàn bộ khi một bước giữa chừng lỗi (docs/subscription-sync-design.md §3.3).
/// </summary>
[Collection("postgres")]
public sealed class PostgresSubscriptionSyncStoreTests : IAsyncLifetime
{
    private const string Address = "sync@test.invalid";

    private readonly PostgresTestDatabase _db;
    private readonly PostgresSubscriptionSyncStore _store;
    private readonly Guid _user = Guid.NewGuid();

    public PostgresSubscriptionSyncStoreTests(PostgresTestDatabase db)
    {
        _db = db;
        _store = new PostgresSubscriptionSyncStore(db.DataSource);
    }

    public Task InitializeAsync() => _db.ResetAsync([]);

    public async Task DisposeAsync()
    {
        await _db.ExecAsync(
            """
            DROP TRIGGER IF EXISTS t_boom ON subscriptions;
            DROP TRIGGER IF EXISTS t_boom ON notification_deliveries;
            DROP FUNCTION IF EXISTS boom();
            """);
    }

    private static SyncedSubscription Entry(Guid region, string severity = "warning", IReadOnlyList<Guid>? rules = null) => new(region, severity, rules);

    private SubscriptionSyncPlan Plan(long version, params SyncedSubscription[] entries) =>
        new(_user, version, entries.Length > 0 ? Address : null, entries.Length > 0 ? "Sync User" : string.Empty, entries);

    private Task<SyncOutcome> ApplyAsync(long version, params SyncedSubscription[] entries) =>
        _store.ApplyAsync(Plan(version, entries), TestData.Now, default);

    private Task<long> CountAsync(string where) =>
        _db.ScalarAsync<long>($"SELECT count(*) FROM subscriptions WHERE user_id = '{_user}' AND {where}");

    private Task<long> StateCountAsync() =>
        _db.ScalarAsync<long>($"SELECT count(*) FROM subscription_sync_state WHERE user_id = '{_user}'");

    private Task<long> StateVersionAsync() =>
        _db.ScalarAsync<long>($"SELECT version FROM subscription_sync_state WHERE user_id = '{_user}'");

    private Task<Guid> IdOfAsync(Guid region) =>
        _db.ScalarAsync<Guid>($"SELECT id FROM subscriptions WHERE user_id = '{_user}' AND region_id = '{region}'");

    private Task<string> DeliveryStatusAsync(Guid delivery) =>
        _db.ScalarAsync<string>($"SELECT status FROM notification_deliveries WHERE id = '{delivery}'");

    private NotificationTestHost NewHost() =>
        new(store: new PostgresNotificationStore(_db.DataSource), source: new PostgresSubscriptionSource(_db.DataSource));

    /// <summary>Tạo thông báo + delivery ở trạng thái cho trước, trỏ vào subscription của vùng đó.</summary>
    private async Task<Guid> InsertDeliveryAsync(Guid region, string status, Guid? user = null)
    {
        var notification = Guid.NewGuid();
        var delivery = Guid.NewGuid();
        var owner = user ?? _user;
        await using var cmd = _db.DataSource.CreateCommand(
            $"""
            INSERT INTO notifications (id, user_id, subscription_id, region_id, rule_id, alert_since, kind, severity, title, body, payload, created_at)
            SELECT '{notification}', '{owner}', s.id, s.region_id, '{TestData.AqiUnhealthy}', now() + random() * interval '1 day', 'single', 'warning', 't', 'b', '[]'::jsonb, now()
              FROM subscriptions s WHERE s.user_id = '{owner}' AND s.region_id = '{region}';
            INSERT INTO notification_deliveries (id, notification_id, recipient, subject, body_text, body_html, alert_tag, status, created_at)
            VALUES ('{delivery}', '{notification}', '{Address}', 's', 't', 'h', 'x', '{status}', now());
            """);
        await cmd.ExecuteNonQueryAsync();
        return delivery;
    }

    // ---- áp và cổng Version ----

    [Fact]
    public async Task First_snapshot_creates_rows_marked_as_identity()
    {
        var outcome = await ApplyAsync(1, Entry(TestData.Hanoi.Id, "critical", [TestData.AqiUnhealthy]));

        Assert.True(outcome.Applied);
        Assert.Equal(1, await CountAsync($"origin = 'identity' AND enabled AND email = '{Address}' AND display_name = 'Sync User' AND min_severity = 'critical' AND rule_ids = ARRAY['{TestData.AqiUnhealthy}'::uuid]"));
        Assert.Equal(1, await StateVersionAsync());
    }

    [Fact]
    public async Task Null_rule_ids_are_stored_as_sql_null_and_never_as_an_empty_array()
    {
        await ApplyAsync(1, Entry(TestData.Hanoi.Id, rules: null));

        Assert.Equal(1, await CountAsync("rule_ids IS NULL"));
        Assert.Equal(0, await CountAsync("cardinality(rule_ids) = 0"));
    }

    [Fact]
    public async Task Newer_snapshot_replaces_values_and_keeps_the_row_id()
    {
        await ApplyAsync(1, Entry(TestData.Hanoi.Id));
        var id = await IdOfAsync(TestData.Hanoi.Id);

        await ApplyAsync(2, Entry(TestData.Hanoi.Id, "critical"));

        Assert.Equal(id, await IdOfAsync(TestData.Hanoi.Id));
        Assert.Equal(1, await CountAsync("min_severity = 'critical'"));
    }

    [Fact]
    public async Task Duplicate_version_changes_nothing()
    {
        await ApplyAsync(2, Entry(TestData.Hanoi.Id));

        var outcome = await ApplyAsync(2, Entry(TestData.Hanoi.Id, "critical"));

        Assert.False(outcome.Applied);
        Assert.Equal(1, await CountAsync("min_severity = 'warning'"));
    }

    [Fact]
    public async Task Older_version_changes_nothing()
    {
        await ApplyAsync(5, Entry(TestData.Hanoi.Id));

        Assert.False((await ApplyAsync(4, Entry(TestData.Hcmc.Id))).Applied);

        Assert.Equal(0, await CountAsync($"region_id = '{TestData.Hcmc.Id}'"));
        Assert.Equal(1, await CountAsync($"region_id = '{TestData.Hanoi.Id}' AND enabled"));
        Assert.Equal(5, await StateVersionAsync());
    }

    [Fact]
    public async Task Late_older_snapshot_cannot_resurrect_a_user_whose_list_became_empty()
    {
        await ApplyAsync(2, Entry(TestData.Hanoi.Id));
        await ApplyAsync(3);

        Assert.False((await ApplyAsync(2, Entry(TestData.Hanoi.Id))).Applied);

        Assert.Equal(0, await CountAsync("enabled"));
    }

    [Fact]
    public async Task Twenty_concurrent_snapshots_end_on_the_highest_version()
    {
        await Task.WhenAll(Enumerable.Range(1, 20).Select(v =>
            ApplyAsync(v, Entry(TestData.Hanoi.Id, v == 20 ? "critical" : "warning"))));

        Assert.Equal(20, await StateVersionAsync());
        Assert.Equal(1, await CountAsync("min_severity = 'critical'"));
    }

    // ---- về hưu: region_id <> ALL(@regions) ----

    [Fact]
    public async Task Empty_regions_array_retires_every_row()
    {
        await ApplyAsync(1, Entry(TestData.Hanoi.Id), Entry(TestData.Hcmc.Id));

        var outcome = await ApplyAsync(2);

        Assert.Equal(2, outcome.Retired);
        Assert.Equal(0, await CountAsync("enabled"));
        Assert.Equal(2, await CountAsync("NOT enabled AND email = '' AND display_name = ''"));
    }

    [Fact]
    public async Task Single_element_regions_array_retires_all_the_others_and_keeps_it()
    {
        await ApplyAsync(1, Entry(TestData.Hanoi.Id), Entry(TestData.Hcmc.Id));

        var outcome = await ApplyAsync(2, Entry(TestData.Hanoi.Id));

        Assert.Equal(1, outcome.Retired);
        Assert.Equal(1, await CountAsync($"enabled AND email = '{Address}' AND region_id = '{TestData.Hanoi.Id}'"));
        Assert.Equal(1, await CountAsync($"NOT enabled AND email = '' AND region_id = '{TestData.Hcmc.Id}'"));
    }

    [Fact]
    public async Task Retired_row_comes_back_with_the_same_id_and_its_address()
    {
        await ApplyAsync(1, Entry(TestData.Hanoi.Id));
        var id = await IdOfAsync(TestData.Hanoi.Id);
        await ApplyAsync(2);

        await ApplyAsync(3, Entry(TestData.Hanoi.Id));

        Assert.Equal(id, await IdOfAsync(TestData.Hanoi.Id));
        Assert.Equal(1, await CountAsync($"enabled AND email = '{Address}'"));
    }

    [Fact]
    public async Task Retirement_only_touches_this_user()
    {
        var other = Guid.NewGuid();
        await _store.ApplyAsync(new SubscriptionSyncPlan(other, 1, "other@test.invalid", "O", [Entry(TestData.Hanoi.Id)]), TestData.Now, default);
        await ApplyAsync(1, Entry(TestData.Hanoi.Id));

        await ApplyAsync(2);

        Assert.Equal(1L, await _db.ScalarAsync<long>($"SELECT count(*) FROM subscriptions WHERE user_id = '{other}' AND enabled"));
    }

    [Fact]
    public async Task Row_referenced_by_a_notification_can_still_retire()
    {
        await ApplyAsync(1, Entry(TestData.Hanoi.Id));
        await InsertDeliveryAsync(TestData.Hanoi.Id, "sent");

        Assert.True((await ApplyAsync(2)).Applied);

        Assert.Equal(1L, await _db.ScalarAsync<long>($"SELECT count(*) FROM notifications WHERE user_id = '{_user}'"));
    }

    [Fact]
    public async Task Cooldown_survives_unsubscribing_and_subscribing_again()
    {
        await ApplyAsync(1, Entry(TestData.Hanoi.Id));
        var host = NewHost();
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));
        Assert.Single(host.Sender.Sent);

        await ApplyAsync(2);
        await ApplyAsync(3, Entry(TestData.Hanoi.Id));
        host.Time.Advance(TimeSpan.FromMinutes(10));
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent(TestData.Since.AddMinutes(10))));

        Assert.Single(host.Sender.Sent); // đợt mới trong 60 phút: vẫn bị chặn
        Assert.Equal(1L, await _db.ScalarAsync<long>("SELECT count(*) FROM notification_deliveries WHERE status = 'suppressed'"));
    }

    [Fact]
    public async Task Retired_row_is_not_returned_to_the_alert_pipeline()
    {
        await ApplyAsync(1, Entry(TestData.Hanoi.Id));
        await ApplyAsync(2);

        var host = NewHost();
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));

        Assert.Empty(host.Sender.Sent);
    }

    // ---- ranh giới với seed ----

    [Fact]
    public async Task Snapshot_never_overwrites_or_retires_a_seed_row()
    {
        await _db.ExecAsync(
            $"""
            INSERT INTO subscriptions (id, user_id, email, display_name, region_id, min_severity, enabled, origin)
            VALUES (gen_random_uuid(), '{_user}', 'seed@envirowatch.local', 'Seed', '{TestData.Hanoi.Id}', 'warning', true, 'seed');
            """);

        await ApplyAsync(1, Entry(TestData.Hanoi.Id, "critical"));
        await ApplyAsync(2);

        Assert.Equal(1, await CountAsync("origin = 'seed' AND enabled AND email = 'seed@envirowatch.local' AND min_severity = 'warning'"));
    }

    // ---- hủy mail còn nợ ----

    [Theory]
    [InlineData("pending", "abandoned")]
    [InlineData("failed", "abandoned")]
    [InlineData("sending", "sending")]
    [InlineData("sent", "sent")]
    [InlineData("suppressed", "suppressed")]
    public async Task Unsubscribing_cancels_only_open_deliveries(string before, string after)
    {
        await ApplyAsync(1, Entry(TestData.Hanoi.Id));
        var delivery = await InsertDeliveryAsync(TestData.Hanoi.Id, before);

        await ApplyAsync(2);

        Assert.Equal(after, await DeliveryStatusAsync(delivery));
    }

    [Fact]
    public async Task Deliveries_of_regions_still_subscribed_are_left_alone()
    {
        await ApplyAsync(1, Entry(TestData.Hanoi.Id), Entry(TestData.Hcmc.Id));
        var keep = await InsertDeliveryAsync(TestData.Hanoi.Id, "failed");
        var cancel = await InsertDeliveryAsync(TestData.Hcmc.Id, "failed");

        var outcome = await ApplyAsync(2, Entry(TestData.Hanoi.Id));

        Assert.Equal(1, outcome.CancelledDeliveries);
        Assert.Equal("failed", await DeliveryStatusAsync(keep));
        Assert.Equal("abandoned", await DeliveryStatusAsync(cancel));
    }

    [Fact]
    public async Task Deliveries_of_other_users_are_left_alone()
    {
        var other = Guid.NewGuid();
        await _store.ApplyAsync(new SubscriptionSyncPlan(other, 1, "other@test.invalid", "O", [Entry(TestData.Hanoi.Id)]), TestData.Now, default);
        var delivery = await InsertDeliveryAsync(TestData.Hanoi.Id, "failed", other);
        await ApplyAsync(1, Entry(TestData.Hanoi.Id));

        await ApplyAsync(2);

        Assert.Equal("failed", await DeliveryStatusAsync(delivery));
    }

    // ---- hoàn tác: lỗi giữa các bước (2)-(4) phải gỡ cả bản ghi Version ở (1) ----

    private Task BoomOnAsync(string table, string timing, string condition) => _db.ExecAsync(
        $"""
        CREATE OR REPLACE FUNCTION boom() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'boom'; END $$;
        DROP TRIGGER IF EXISTS t_boom ON {table};
        CREATE TRIGGER t_boom BEFORE {timing} ON {table} FOR EACH ROW WHEN ({condition}) EXECUTE FUNCTION boom();
        """);

    private Task DefuseAsync(string table) => _db.ExecAsync($"DROP TRIGGER IF EXISTS t_boom ON {table}");

    [Fact]
    public async Task Failure_in_step_2_rolls_back_the_first_entry_and_the_new_version_row()
    {
        await BoomOnAsync("subscriptions", "INSERT", $"NEW.user_id = '{_user}' AND NEW.region_id = '{TestData.Hcmc.Id}'");

        await Assert.ThrowsAsync<PostgresException>(() => ApplyAsync(1, Entry(TestData.Hanoi.Id), Entry(TestData.Hcmc.Id)));

        Assert.Equal(0, await StateCountAsync());
        Assert.Equal(0, await CountAsync("true"));

        await DefuseAsync("subscriptions");
        Assert.True((await ApplyAsync(1, Entry(TestData.Hanoi.Id), Entry(TestData.Hcmc.Id))).Applied);
        Assert.Equal(2, await CountAsync("enabled"));
    }

    [Fact]
    public async Task Failure_in_step_3_rolls_back_steps_1_and_2()
    {
        await ApplyAsync(1, Entry(TestData.Hcmc.Id));
        await BoomOnAsync("subscriptions", "UPDATE", $"NEW.user_id = '{_user}' AND OLD.enabled AND NOT NEW.enabled");

        await Assert.ThrowsAsync<PostgresException>(() => ApplyAsync(2, Entry(TestData.Hanoi.Id)));

        Assert.Equal(1, await StateVersionAsync());
        Assert.Equal(0, await CountAsync($"region_id = '{TestData.Hanoi.Id}'"));
        Assert.Equal(1, await CountAsync($"region_id = '{TestData.Hcmc.Id}' AND enabled AND email = '{Address}'"));

        await DefuseAsync("subscriptions");
        Assert.True((await ApplyAsync(2, Entry(TestData.Hanoi.Id))).Applied);
        Assert.Equal(1, await CountAsync($"region_id = '{TestData.Hanoi.Id}' AND enabled"));
        Assert.Equal(1, await CountAsync($"region_id = '{TestData.Hcmc.Id}' AND NOT enabled"));
    }

    [Fact]
    public async Task Failure_in_step_4_rolls_back_steps_1_2_and_3()
    {
        await ApplyAsync(1, Entry(TestData.Hcmc.Id));
        var delivery = await InsertDeliveryAsync(TestData.Hcmc.Id, "failed");
        await BoomOnAsync("notification_deliveries", "UPDATE", "NEW.status = 'abandoned'");

        await Assert.ThrowsAsync<PostgresException>(() => ApplyAsync(2, Entry(TestData.Hanoi.Id)));

        Assert.Equal(1, await StateVersionAsync());
        Assert.Equal(0, await CountAsync($"region_id = '{TestData.Hanoi.Id}'"));
        Assert.Equal(1, await CountAsync($"region_id = '{TestData.Hcmc.Id}' AND enabled AND email = '{Address}'"));
        Assert.Equal("failed", await DeliveryStatusAsync(delivery));

        await DefuseAsync("notification_deliveries");
        Assert.True((await ApplyAsync(2, Entry(TestData.Hanoi.Id))).Applied);
        Assert.Equal("abandoned", await DeliveryStatusAsync(delivery));
        Assert.Equal(1, await CountAsync($"region_id = '{TestData.Hcmc.Id}' AND NOT enabled"));
    }

    [Fact]
    public async Task Bootstrapper_creates_the_state_table_on_an_existing_database_and_is_idempotent()
    {
        await _db.BootstrapAsync();
        await _db.BootstrapAsync();

        Assert.Equal(1L, await _db.ScalarAsync<long>("SELECT count(*) FROM information_schema.tables WHERE table_name = 'subscription_sync_state'"));
    }
}
