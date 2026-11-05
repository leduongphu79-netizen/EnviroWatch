using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Sweeper trên store trong bộ nhớ (bản trên Postgres thật: <c>PostgresNotificationStoreTests</c>).</summary>
public class RetrySweepRunnerTests
{
    [Fact]
    public async Task Failed_delivery_is_resent_by_the_sweeper_once_smtp_is_back()
    {
        var host = new NotificationTestHost(subscriptions: new[] { TestData.Alice });
        host.Sender.FailWith = _ => new TransientEmailException("SMTP down");
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));
        Assert.Equal(DeliveryStatus.Failed, host.Memory.Deliveries.Single().Status);

        host.Sender.FailWith = _ => null; // MailHog bật lại

        // Chưa đủ Interval kể từ lần thử cuối → sweeper chưa đụng tới.
        host.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(0, (await host.Sweeper.RunOnceAsync(default)).Claimed);

        host.Time.Advance(host.Options.RetrySweep.Interval);
        var result = await host.Sweeper.RunOnceAsync(default);

        Assert.Equal(1, result.Dispatch.Sent);
        Assert.Single(host.Sender.Sent);
        var delivery = host.Memory.Deliveries.Single();
        Assert.Equal(DeliveryStatus.Sent, delivery.Status);
        Assert.Equal(2, delivery.Attempts);
    }

    [Fact]
    public async Task Sweeper_resends_the_snapshot_taken_when_the_alert_was_planned()
    {
        var host = new NotificationTestHost(subscriptions: new[] { TestData.Alice });
        host.Sender.FailWith = _ => new TransientEmailException("SMTP down");
        await host.HandleAsync(TestData.Notice(TestData.RespiratoryEvent()));
        var planned = host.Memory.Deliveries.Single();

        host.Sender.FailWith = _ => null;
        host.Time.Advance(TimeSpan.FromMinutes(10));
        await host.Sweeper.RunOnceAsync(default);

        var mail = Assert.Single(host.Sender.Sent);
        Assert.Equal(planned.Id, mail.DeliveryId);
        Assert.Equal(planned.Subject, mail.Subject);
        Assert.Equal(planned.BodyText, mail.TextBody);
    }

    [Fact]
    public async Task Sweeper_abandons_after_max_attempts_and_after_max_age()
    {
        var host = new NotificationTestHost(subscriptions: new[] { TestData.Alice, TestData.Em }, configure: o => o.Delivery.MaxAttempts = 3);
        host.Sender.FailWith = _ => new TransientEmailException("SMTP down");
        await host.HandleAsync(TestData.Notice(TestData.RespiratoryEvent()));

        // Em: giả lập đã dùng hết lượt; Alice: còn lượt.
        var em = host.Memory.Deliveries.Single(d => d.SubscriptionId == TestData.Em.Id);
        host.Memory.Mutate(em.Id, d => d.Attempts = 3);

        host.Time.Advance(TimeSpan.FromMinutes(10));
        var first = await host.Sweeper.RunOnceAsync(default);
        Assert.Equal(1, first.Abandoned);
        Assert.Equal(1, first.Claimed);
        Assert.StartsWith("abandoned: max attempts reached; last error: SMTP down",
            host.Memory.Deliveries.Single(d => d.Id == em.Id).Detail);

        // Quá MaxAge (6 giờ) → Alice cũng bị bỏ thay vì gửi muộn.
        host.Sender.FailWith = _ => null;
        host.Time.Advance(TimeSpan.FromHours(7));
        var late = await host.Sweeper.RunOnceAsync(default);

        Assert.Equal(1, late.Abandoned);
        Assert.Equal(0, late.Claimed);
        Assert.Empty(host.Sender.Sent);
        Assert.All(host.Memory.Deliveries, d => Assert.Equal(DeliveryStatus.Abandoned, d.Status));
    }

    [Fact]
    public async Task Delivery_stuck_in_sending_after_a_crash_is_reclaimed_after_the_lease()
    {
        var host = new NotificationTestHost(subscriptions: new[] { TestData.Alice });
        var notice = TestData.Notice(TestData.AqiEvent());

        // Lập kế hoạch + claim nhưng "chết" trước khi gửi.
        var plan = NotificationPlanner.Plan(notice, new[] { TestData.Alice }, new Dictionary<Guid, DateTimeOffset>(), TimeSpan.Zero, Guid.NewGuid);
        await host.Store.InsertPlannedAsync(notice, plan, null, host.Time.GetUtcNow(), default);
        Assert.Single(await host.Store.ClaimForAlertAsync(notice.Key, host.Options.ToClaimPolicy(), host.Time.GetUtcNow(), default));

        host.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(0, (await host.Sweeper.RunOnceAsync(default)).Claimed); // còn trong lease

        host.Time.Advance(host.Options.Delivery.ClaimLease);
        var result = await host.Sweeper.RunOnceAsync(default);

        Assert.Equal(1, result.Dispatch.Sent);
        Assert.Equal(2, host.Memory.Deliveries.Single().Attempts);
    }
}
