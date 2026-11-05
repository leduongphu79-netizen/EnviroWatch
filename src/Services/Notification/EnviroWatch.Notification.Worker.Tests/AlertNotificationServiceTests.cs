using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Domain.InMemory;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Lõi xử lý trên store trong bộ nhớ + SMTP giả.</summary>
public class AlertNotificationServiceTests
{
    [Fact]
    public async Task AlertTriggered_sends_exactly_one_correct_mail_to_the_right_subscriber()
    {
        var host = new NotificationTestHost();

        var outcome = await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));

        var mail = Assert.Single(host.Sender.Sent);
        Assert.Equal("alice@envirowatch.local", mail.To);
        Assert.Equal("[EnviroWatch] WARNING: Unhealthy air quality in Hanoi", mail.Subject);
        Assert.Contains("AQI 162 (threshold >= 151)", mail.TextBody);
        Assert.Equal("aqi-unhealthy; region=hanoi", mail.AlertTag);
        Assert.Equal(1, outcome.Dispatch.Sent);

        var notification = Assert.Single(host.Memory.Notifications);
        Assert.Equal(TestData.Alice.UserId, notification.UserId);
        Assert.Null(notification.ReadAt);
        Assert.Equal(DeliveryStatus.Sent, Assert.Single(host.Memory.Deliveries).Status);
    }

    [Fact]
    public async Task CompositeAlertTriggered_mail_lists_both_conditions_and_goes_to_rule_filtered_subscriber_too()
    {
        var host = new NotificationTestHost();

        await host.HandleAsync(TestData.Notice(TestData.RespiratoryEvent()));

        Assert.Equal(new[] { "alice@envirowatch.local", "em@envirowatch.local" }, host.Sender.Sent.Select(m => m.To).OrderBy(x => x));
        Assert.All(host.Sender.Sent, m =>
        {
            Assert.Contains("AQI 162 (threshold >= 101)", m.TextBody);
            Assert.Contains("Humidity 92 % (threshold >= 85 %)", m.TextBody);
        });
    }

    [Fact]
    public async Task Same_event_delivered_three_times_sends_one_mail()
    {
        var host = new NotificationTestHost();

        for (var i = 0; i < 3; i++)
        {
            // Mỗi lần là một "message" khác (MessageId mới) nhưng cùng payload → cùng AlertKey.
            await host.HandleAsync(TestData.Notice(TestData.AqiEvent()), Guid.NewGuid());
        }

        Assert.Single(host.Sender.Sent);
        Assert.Single(host.Memory.Notifications);
        Assert.Equal(1, Assert.Single(host.Memory.Deliveries).Attempts);
    }

    [Fact]
    public async Task New_episode_of_the_same_rule_is_a_new_notification()
    {
        var host = new NotificationTestHost(configure: o => o.EmailCooldown = TimeSpan.Zero);

        await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent(TestData.Since.AddMinutes(30))));

        Assert.Equal(2, host.Sender.Sent.Count);
        Assert.Equal(2, host.Memory.Notifications.Count);
    }

    [Fact]
    public async Task One_failing_recipient_does_not_block_others_and_retry_only_resends_the_failed_one()
    {
        var host = new NotificationTestHost();
        host.Sender.FailTransiently("alice@envirowatch.local", times: 1);
        var notice = TestData.Notice(TestData.RespiratoryEvent()); // Alice + Em

        var ex = await Assert.ThrowsAsync<NotificationDeliveryException>(() => host.Service.HandleAsync(notice, Guid.NewGuid(), default));

        Assert.Equal(1, ex.Outcome.Dispatch.Sent);
        Assert.Equal(1, ex.Outcome.Dispatch.Failed);
        Assert.Equal(new[] { "em@envirowatch.local" }, host.Sender.Sent.Select(m => m.To));
        Assert.Equal(DeliveryStatus.Failed, Delivery(host, TestData.Alice).Status);
        Assert.Contains("connection refused", Delivery(host, TestData.Alice).Detail);

        // MassTransit giao lại cùng message.
        var retried = await host.Service.HandleAsync(notice, Guid.NewGuid(), default);

        Assert.Equal(1, retried.Dispatch.Sent);
        Assert.Single(host.Sender.SentTo("alice@envirowatch.local"));
        Assert.Single(host.Sender.SentTo("em@envirowatch.local"));
        Assert.Equal(2, Delivery(host, TestData.Alice).Attempts);
        Assert.Equal(1, Delivery(host, TestData.Em).Attempts);
    }

    [Fact]
    public async Task Permanent_smtp_error_is_rejected_and_never_retried()
    {
        var host = new NotificationTestHost();
        host.Sender.FailWith = m => m.To == "alice@envirowatch.local" ? new PermanentEmailException("SMTP 550 RecipientNotAccepted") : null;
        var notice = TestData.Notice(TestData.AqiEvent());

        var outcome = await host.Service.HandleAsync(notice, Guid.NewGuid(), default); // không ném

        Assert.Equal(1, outcome.Dispatch.Rejected);
        Assert.Equal(DeliveryStatus.Rejected, Delivery(host, TestData.Alice).Status);

        await host.Service.HandleAsync(notice, Guid.NewGuid(), default);
        host.Time.Advance(TimeSpan.FromMinutes(30));
        await host.Sweeper.RunOnceAsync(default);

        Assert.Equal(1, host.Sender.Attempts);
        Assert.Equal(DeliveryStatus.Rejected, Delivery(host, TestData.Alice).Status);
    }

    [Fact]
    public async Task Cooldown_records_suppressed_delivery_with_reason_but_keeps_the_in_app_notification()
    {
        var host = new NotificationTestHost(subscriptions: new[] { TestData.Alice });

        await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));
        host.Time.Advance(TimeSpan.FromMinutes(10));
        var second = await host.HandleAsync(TestData.Notice(TestData.AqiEvent(TestData.Since.AddMinutes(10))));

        Assert.Single(host.Sender.Sent);
        Assert.Equal(2, host.Memory.Notifications.Count);
        var suppressed = Assert.Single(host.Memory.Deliveries, d => d.Status == DeliveryStatus.Suppressed);
        Assert.StartsWith("cooldown: email for rule 'aqi-unhealthy' in hanoi already sent at", suppressed.Detail);
        Assert.Equal(0, suppressed.Attempts);
        Assert.Equal(1, second.CountByStatus(DeliveryStatus.Suppressed));

        // Sweeper không bao giờ gửi delivery bị suppressed.
        host.Time.Advance(TimeSpan.FromMinutes(30));
        await host.Sweeper.RunOnceAsync(default);
        Assert.Single(host.Sender.Sent);
    }

    [Fact]
    public async Task Cooldown_does_not_block_another_rule_or_after_it_expires_or_when_disabled()
    {
        var host = new NotificationTestHost(subscriptions: new[] { TestData.Alice });

        await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));
        await host.HandleAsync(TestData.Notice(TestData.CriticalAqiEvent()));          // luật khác (leo thang)
        Assert.Equal(2, host.Sender.Sent.Count);

        host.Time.Advance(TimeSpan.FromMinutes(61));
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent(TestData.Since.AddMinutes(40)))); // đợt mới, gửi lúc đã hết cooldown
        Assert.Equal(3, host.Sender.Sent.Count);

        var noCooldown = new NotificationTestHost(subscriptions: new[] { TestData.Alice }, configure: o => o.EmailCooldown = TimeSpan.Zero);
        await noCooldown.HandleAsync(TestData.Notice(TestData.AqiEvent()));
        await noCooldown.HandleAsync(TestData.Notice(TestData.AqiEvent(TestData.Since.AddMinutes(5))));
        Assert.Equal(2, noCooldown.Sender.Sent.Count);
    }

    [Fact]
    public async Task No_matching_subscriber_sends_nothing()
    {
        var host = new NotificationTestHost(subscriptions: new[] { TestData.Chi, TestData.Bao });

        var outcome = await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));

        Assert.Equal(0, outcome.Recipients);
        Assert.Empty(host.Sender.Sent);
        Assert.Empty(host.Memory.Notifications);
    }

    [Fact]
    public async Task Exhausted_attempts_become_abandoned_and_stop_the_retry_loop()
    {
        var host = new NotificationTestHost(subscriptions: new[] { TestData.Alice }, configure: o => o.Delivery.MaxAttempts = 2);
        host.Sender.FailWith = _ => new TransientEmailException("SMTP down");
        var notice = TestData.Notice(TestData.AqiEvent());

        await Assert.ThrowsAsync<NotificationDeliveryException>(() => host.Service.HandleAsync(notice, null, default));
        var last = await host.Service.HandleAsync(notice, null, default); // lần 2 = MaxAttempts → abandoned, KHÔNG ném

        Assert.Equal(1, last.Dispatch.Abandoned);
        Assert.Equal(DeliveryStatus.Abandoned, Delivery(host, TestData.Alice).Status);

        await host.Service.HandleAsync(notice, null, default);
        Assert.Equal(2, host.Sender.Attempts);
    }

    private static InMemoryNotificationStore.DeliveryRow Delivery(NotificationTestHost host, Subscription s) =>
        host.Memory.Deliveries.Single(d => d.SubscriptionId == s.Id);
}
