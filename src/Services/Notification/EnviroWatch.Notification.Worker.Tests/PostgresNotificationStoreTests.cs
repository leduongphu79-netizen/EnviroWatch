using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>
/// Store + seeder trên Postgres THẬT, database cô lập <c>notification_test_&lt;guid&gt;</c>.
/// Cần <c>docker compose up -d postgres</c>.
/// </summary>
[Collection("postgres")]
public sealed class PostgresNotificationStoreTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _db;

    public PostgresNotificationStoreTests(PostgresTestDatabase db)
    {
        _db = db;
    }

    public Task InitializeAsync() => _db.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private NotificationTestHost NewHost(Action<NotificationOptions>? configure = null) =>
        new(store: new PostgresNotificationStore(_db.DataSource), source: new PostgresSubscriptionSource(_db.DataSource), configure: configure);

    [Fact]
    public async Task Bootstrapper_creates_tables_on_a_phase0_database_and_is_idempotent()
    {
        await _db.BootstrapAsync(); // lần 2 (lần 1 ở fixture) — không lỗi
        await _db.BootstrapAsync(); // lần 3

        var tables = await _db.ScalarAsync<long>(
            """
            SELECT count(*) FROM information_schema.tables
            WHERE table_schema = 'public'
              AND table_name IN ('SchemaMarkers','subscriptions','notifications','notification_deliveries')
            """);
        Assert.Equal(4, tables);
    }

    [Fact]
    public async Task Same_event_three_times_gives_one_row_one_mail_thanks_to_on_conflict()
    {
        var host = NewHost();

        for (var i = 0; i < 3; i++)
        {
            await host.HandleAsync(TestData.Notice(TestData.AqiEvent()), Guid.NewGuid());
        }

        Assert.Single(host.Sender.Sent);
        Assert.Equal(1L, await _db.ScalarAsync<long>("SELECT count(*) FROM notifications"));
        Assert.Equal("sent|1", await _db.ScalarAsync<string>("SELECT status || '|' || attempts FROM notification_deliveries"));
    }

    [Fact]
    public async Task Sub_microsecond_timestamp_round_trips_through_timestamptz_and_still_deduplicates()
    {
        var host = NewHost();
        var since = TestData.Since.AddTicks(1234567);

        await host.HandleAsync(TestData.Notice(TestData.AqiEvent(since)));
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent(since.AddTicks(2)))); // lệch < 1 µs

        Assert.Single(host.Sender.Sent);
        var stored = await _db.ScalarAsync<DateTime>("SELECT alert_since FROM notifications");
        Assert.Equal(AlertKey.Normalize(since).UtcDateTime, stored);
    }

    [Fact]
    public async Task Delivery_state_survives_a_restart_new_data_source_and_store()
    {
        await NewHost().HandleAsync(TestData.Notice(TestData.AqiEvent()));

        await using var freshSource = Npgsql.NpgsqlDataSource.Create(_db.ConnectionString);
        var restarted = new NotificationTestHost(
            store: new PostgresNotificationStore(freshSource), source: new PostgresSubscriptionSource(freshSource));
        await restarted.HandleAsync(TestData.Notice(TestData.AqiEvent()));

        Assert.Empty(restarted.Sender.Sent);
    }

    [Fact]
    public async Task Composite_event_fans_out_to_alice_and_em_and_stores_payload_with_conditions()
    {
        var host = NewHost();

        await host.HandleAsync(TestData.Notice(TestData.RespiratoryEvent()));

        Assert.Equal(2, host.Sender.Sent.Count);
        Assert.Equal(2L, await _db.ScalarAsync<long>(
            "SELECT count(*) FROM notifications WHERE jsonb_array_length(payload->'conditions') = 2 AND read_at IS NULL"));
        Assert.Equal("composite", await _db.ScalarAsync<string>("SELECT DISTINCT kind FROM notifications"));
    }

    [Fact]
    public async Task One_failing_recipient_is_retried_alone_on_redelivery()
    {
        var host = NewHost();
        host.Sender.FailTransiently("alice@envirowatch.local", times: 1);
        var notice = TestData.Notice(TestData.RespiratoryEvent());

        await Assert.ThrowsAsync<NotificationDeliveryException>(() => host.Service.HandleAsync(notice, Guid.NewGuid(), default));
        Assert.Equal("failed", await StatusOf(TestData.Alice));
        Assert.Equal("sent", await StatusOf(TestData.Em));

        await host.Service.HandleAsync(notice, Guid.NewGuid(), default);

        Assert.Single(host.Sender.SentTo("alice@envirowatch.local"));
        Assert.Single(host.Sender.SentTo("em@envirowatch.local"));
        Assert.Equal("sent|2", await _db.ScalarAsync<string>(
            $"SELECT d.status || '|' || d.attempts FROM notification_deliveries d JOIN notifications n ON n.id = d.notification_id WHERE n.subscription_id = '{TestData.Alice.Id}'"));
    }

    [Fact]
    public async Task Cooldown_suppressed_delivery_is_recorded_with_status_and_reason()
    {
        var host = NewHost();

        await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));
        host.Time.Advance(TimeSpan.FromMinutes(15));
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent(TestData.Since.AddMinutes(15))));

        Assert.Single(host.Sender.Sent);
        Assert.Equal(2L, await _db.ScalarAsync<long>("SELECT count(*) FROM notifications"));
        var detail = await _db.ScalarAsync<string>("SELECT detail FROM notification_deliveries WHERE status = 'suppressed'");
        Assert.StartsWith("cooldown: email for rule 'aqi-unhealthy' in hanoi already sent at 2026-11-05T09:00:00", detail);
    }

    [Fact]
    public async Task Rejected_delivery_is_never_claimed_again_by_consumer_or_sweeper()
    {
        var host = NewHost();
        host.Sender.FailWith = _ => new PermanentEmailException("SMTP 550 RecipientNotAccepted");
        var notice = TestData.Notice(TestData.AqiEvent());

        await host.Service.HandleAsync(notice, null, default);
        host.Time.Advance(TimeSpan.FromHours(1));
        await host.Service.HandleAsync(notice, null, default);
        await host.Sweeper.RunOnceAsync(default);

        Assert.Equal(1, host.Sender.Attempts);
        Assert.Equal("rejected", await StatusOf(TestData.Alice));
    }

    [Fact]
    public async Task Max_attempts_is_enforced_by_claim_and_mark_failed_turns_the_last_attempt_into_abandoned()
    {
        var host = NewHost(o => o.Delivery.MaxAttempts = 2);
        host.Sender.FailWith = _ => new TransientEmailException("SMTP down");
        var notice = TestData.Notice(TestData.AqiEvent());

        await Assert.ThrowsAsync<NotificationDeliveryException>(() => host.Service.HandleAsync(notice, null, default));
        await host.Service.HandleAsync(notice, null, default);  // lần 2 → abandoned
        host.Time.Advance(TimeSpan.FromMinutes(10));
        await host.Sweeper.RunOnceAsync(default);
        await host.Service.HandleAsync(notice, null, default);

        Assert.Equal(2, host.Sender.Attempts);
        Assert.Equal("abandoned|2", await _db.ScalarAsync<string>("SELECT status || '|' || attempts FROM notification_deliveries"));
    }

    [Fact]
    public async Task Sweeper_abandons_old_failed_delivery_with_reason()
    {
        var host = NewHost();
        host.Sender.FailWith = _ => new TransientEmailException("SMTP down");
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));

        host.Time.Advance(TimeSpan.FromHours(7));
        var result = await host.Sweeper.RunOnceAsync(default);

        Assert.Equal(1, result.Abandoned);
        Assert.Equal("abandoned: alert older than MaxAge; last error: SMTP down",
            await _db.ScalarAsync<string>("SELECT detail FROM notification_deliveries"));
    }

    [Fact]
    public async Task Sending_within_the_lease_is_not_reclaimed_but_after_the_lease_it_is()
    {
        var host = NewHost();
        var store = host.Store;
        var notice = TestData.Notice(TestData.AqiEvent());
        var policy = host.Options.ToClaimPolicy();
        var plan = NotificationPlanner.Plan(notice, new[] { TestData.Alice }, new Dictionary<Guid, DateTimeOffset>(), TimeSpan.Zero, Guid.NewGuid);
        await store.InsertPlannedAsync(notice, plan, null, host.Time.GetUtcNow(), default);

        Assert.Single(await store.ClaimForAlertAsync(notice.Key, policy, host.Time.GetUtcNow(), default));
        Assert.Empty(await store.ClaimForAlertAsync(notice.Key, policy, host.Time.GetUtcNow().AddSeconds(30), default));
        Assert.Empty(await store.ClaimDueForRetryAsync(policy, TimeSpan.Zero, 10, host.Time.GetUtcNow().AddSeconds(30), default));

        var reclaimed = await store.ClaimDueForRetryAsync(policy, TimeSpan.Zero, 10, host.Time.GetUtcNow() + policy.Lease + TimeSpan.FromSeconds(1), default);
        Assert.Equal(2, Assert.Single(reclaimed).Attempts);
    }

    [Fact]
    public async Task Mark_is_ignored_when_the_delivery_is_not_in_sending()
    {
        var host = NewHost();
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));
        var id = await _db.ScalarAsync<Guid>("SELECT id FROM notification_deliveries");

        Assert.Equal("sent", await host.Store.MarkFailedAsync(id, "late failure", 10, host.Time.GetUtcNow(), default));
        await host.Store.MarkRejectedAsync(id, "late reject", host.Time.GetUtcNow(), default);

        Assert.Equal("sent", await StatusOf(TestData.Alice));
    }

    [Fact]
    public async Task Seeder_is_idempotent_and_never_overwrites_identity_rows()
    {
        await _db.ResetAsync(Array.Empty<Subscription>());
        var seeder = new SubscriptionSeeder(_db.DataSource);
        var seeds = new List<SeedSubscriptionOptions>
        {
            new() { UserId = TestData.Alice.UserId, Email = "alice@envirowatch.local", Name = "Alice", Region = "hanoi" },
            new() { UserId = TestData.Em.UserId, Email = "em@envirowatch.local", Name = "Em", Region = "hanoi", Rules = new() { "respiratory-risk" } },
        };

        Assert.Equal(2, await seeder.SeedAsync(seeds, TestData.Now, default));
        Assert.Equal(0, await seeder.SeedAsync(seeds, TestData.Now, default));     // không đổi gì

        seeds[0].Name = "Alice N.";
        Assert.Equal(1, await seeder.SeedAsync(seeds, TestData.Now, default));     // chỉ cập nhật dòng đổi
        Assert.Equal(2L, await _db.ScalarAsync<long>("SELECT count(*) FROM subscriptions"));

        await _db.ExecAsync($"UPDATE subscriptions SET origin = 'identity', email = 'alice.real@envirowatch.local' WHERE user_id = '{TestData.Alice.UserId}'");
        seeds[0].Name = "Alice again";
        await seeder.SeedAsync(seeds, TestData.Now, default);
        Assert.Equal("alice.real@envirowatch.local", await _db.ScalarAsync<string>($"SELECT email FROM subscriptions WHERE user_id = '{TestData.Alice.UserId}'"));

        var source = new PostgresSubscriptionSource(_db.DataSource);
        var em = (await source.GetEnabledForRegionAsync(TestData.Hanoi.Id, default)).Single(s => s.UserId == TestData.Em.UserId);
        Assert.Equal(new[] { TestData.RespiratoryRisk }, em.RuleIds);
    }

    private Task<string> StatusOf(Subscription s) => _db.ScalarAsync<string>(
        $"SELECT d.status FROM notification_deliveries d JOIN notifications n ON n.id = d.notification_id WHERE n.subscription_id = '{s.Id}'");
}
