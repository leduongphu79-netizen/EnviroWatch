using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Tắt seed phải thật sự dừng gửi mail cho người demo (docs/subscription-sync-design.md §4.2). Postgres thật.</summary>
[Collection("postgres")]
public sealed class SeedRetirementTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _db;
    private readonly SubscriptionSeeder _seeder;

    private readonly List<SeedSubscriptionOptions> _seeds =
    [
        new() { UserId = TestData.Alice.UserId, Email = "alice@envirowatch.local", Name = "Alice", Region = "hanoi" },
    ];

    public SeedRetirementTests(PostgresTestDatabase db)
    {
        _db = db;
        _seeder = new SubscriptionSeeder(db.DataSource);
    }

    public Task InitializeAsync() => _db.ResetAsync([]);

    public Task DisposeAsync() => Task.CompletedTask;

    private NotificationTestHost NewHost() =>
        new(store: new PostgresNotificationStore(_db.DataSource), source: new PostgresSubscriptionSource(_db.DataSource));

    [Fact]
    public async Task Retired_seed_rows_receive_no_more_mail()
    {
        await _seeder.SeedAsync(_seeds, TestData.Now, default);
        var host = NewHost();
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent(TestData.Since.AddHours(-3))));
        Assert.Single(host.Sender.Sent);

        Assert.Equal(1, await _seeder.RetireAsync(TestData.Now, default));

        // Đợt mới, đã qua cooldown: chỉ còn việc dòng đã tắt là lý do không gửi. Không có cả thông báo in-app.
        host.Time.Advance(TimeSpan.FromHours(2));
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));
        Assert.Single(host.Sender.Sent);
        Assert.Equal(1L, await _db.ScalarAsync<long>("SELECT count(*) FROM notifications"));
    }

    [Fact]
    public async Task Retiring_is_idempotent_and_keeps_rows_referenced_by_notifications()
    {
        await _seeder.SeedAsync(_seeds, TestData.Now, default);
        await NewHost().HandleAsync(TestData.Notice(TestData.AqiEvent()));

        Assert.Equal(1, await _seeder.RetireAsync(TestData.Now, default));
        Assert.Equal(0, await _seeder.RetireAsync(TestData.Now, default));

        Assert.Equal(1L, await _db.ScalarAsync<long>("SELECT count(*) FROM subscriptions WHERE origin = 'seed' AND NOT enabled"));
        Assert.Equal(1L, await _db.ScalarAsync<long>("SELECT count(*) FROM notifications"));
    }

    [Fact]
    public async Task Turning_seed_back_on_restores_the_rows()
    {
        await _seeder.SeedAsync(_seeds, TestData.Now, default);
        await _seeder.RetireAsync(TestData.Now, default);

        await _seeder.SeedAsync(_seeds, TestData.Now, default);

        Assert.Equal(1L, await _db.ScalarAsync<long>("SELECT count(*) FROM subscriptions WHERE origin = 'seed' AND enabled"));
    }

    [Fact]
    public async Task Retiring_seed_never_touches_identity_rows()
    {
        await _db.ResetAsync([TestData.Alice]); // ResetAsync ghi origin='identity'

        Assert.Equal(0, await _seeder.RetireAsync(TestData.Now, default));

        Assert.Equal(1L, await _db.ScalarAsync<long>("SELECT count(*) FROM subscriptions WHERE origin = 'identity' AND enabled"));
    }
}
