using EnviroWatch.Notification.Worker.Data;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>
/// Điều kiện bổ sung 1: sweeper và retry của MassTransit (đường consumer) tranh nhau cùng một delivery
/// trên Postgres THẬT — chỉ đúng một bên được claim, nên chỉ đúng một mail được gửi.
/// </summary>
[Collection("postgres")]
public sealed class ClaimContentionTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _db;

    public ClaimContentionTests(PostgresTestDatabase db)
    {
        _db = db;
    }

    public Task InitializeAsync() => _db.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Twenty_concurrent_claims_from_both_paths_claim_a_failed_delivery_exactly_once_per_round()
    {
        var store = new PostgresNotificationStore(_db.DataSource);
        var policy = new ClaimPolicy(MaxAttempts: 100, MaxAge: TimeSpan.FromHours(6), Lease: TimeSpan.FromMinutes(2));
        var notice = TestData.Notice(TestData.AqiEvent());
        var plan = NotificationPlanner.Plan(notice, new[] { TestData.Alice }, new Dictionary<Guid, DateTimeOffset>(), TimeSpan.Zero, Guid.NewGuid);
        await store.InsertPlannedAsync(notice, plan, null, TestData.Now, default);
        var deliveryId = plan[0].DeliveryId;

        for (var round = 1; round <= 10; round++)
        {
            var now = TestData.Now.AddMinutes(round * 10);
            using var start = new ManualResetEventSlim(false);

            var claims = Enumerable.Range(0, 20).Select(i => Task.Run(async () =>
            {
                start.Wait();
                return i % 2 == 0
                    ? await store.ClaimForAlertAsync(notice.Key, policy, now, default)                     // retry MassTransit
                    : await store.ClaimDueForRetryAsync(policy, TimeSpan.FromMinutes(5), 50, now, default); // sweeper
            })).ToArray();

            start.Set();
            var results = await Task.WhenAll(claims);

            Assert.Equal(1, results.Sum(r => r.Count));
            Assert.Equal(round, results.SelectMany(r => r).Single().Attempts);

            // Bên thắng báo lỗi tạm thời → delivery quay về 'failed' cho vòng sau.
            Assert.Equal(DeliveryStatus.Failed, await store.MarkFailedAsync(deliveryId, "SMTP down", 100, now, default));
        }

        Assert.Equal(10, await _db.ScalarAsync<int>("SELECT attempts FROM notification_deliveries"));
    }

    [Fact]
    public async Task Consumer_retry_and_sweeper_running_at_the_same_time_send_exactly_one_mail()
    {
        var host = new NotificationTestHost(
            store: new PostgresNotificationStore(_db.DataSource), source: new PostgresSubscriptionSource(_db.DataSource));
        var notice = TestData.Notice(TestData.AqiEvent());

        // Lần đầu SMTP lỗi → delivery 'failed'.
        host.Sender.FailWith = _ => new TransientEmailException("SMTP down");
        await host.HandleAsync(notice);
        Assert.Equal("failed", await _db.ScalarAsync<string>("SELECT status FROM notification_deliveries"));

        // SMTP sống lại nhưng chậm, để hai đường chắc chắn chồng lên nhau. Đã quá Interval → sweeper cũng thấy.
        host.Sender.FailWith = _ => null;
        host.Sender.Delay = TimeSpan.FromMilliseconds(300);
        host.Time.Advance(host.Options.RetrySweep.Interval + TimeSpan.FromSeconds(1));

        var consumer = Task.Run(() => host.Service.HandleAsync(notice, Guid.NewGuid(), default));
        var sweeper = Task.Run(() => host.Sweeper.RunOnceAsync(default));
        var consumer2 = Task.Run(() => host.Service.HandleAsync(notice, Guid.NewGuid(), default));
        var sweeper2 = Task.Run(() => host.Sweeper.RunOnceAsync(default));
        await Task.WhenAll(consumer, sweeper, consumer2, sweeper2);

        Assert.Single(host.Sender.Sent);
        Assert.Equal(2, host.Sender.Attempts); // 1 lần lỗi ban đầu + đúng 1 lần gửi lại
        Assert.Equal("sent|2", await _db.ScalarAsync<string>("SELECT status || '|' || attempts FROM notification_deliveries"));
    }
}
