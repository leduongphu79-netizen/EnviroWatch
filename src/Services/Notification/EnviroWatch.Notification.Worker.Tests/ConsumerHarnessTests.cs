using EnviroWatch.Contracts.Events;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Domain.InMemory;
using EnviroWatch.Notification.Worker.Messaging;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>
/// Hai consumer qua MassTransit test harness (in-memory, KHÔNG RabbitMQ thật) với đúng cấu hình endpoint
/// của production (<see cref="NotificationEndpoint.Configure"/>: retry, partitioner), chỉ rút retry về 0 giây.
/// </summary>
public sealed class ConsumerHarnessTests : IAsyncLifetime
{
    private readonly InMemoryNotificationStore _store = new();
    private readonly RecordingEmailSender _sender = new();
    private ServiceProvider _provider = null!;
    private ITestHarness _harness = null!;

    public async Task InitializeAsync()
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(new ManualTimeProvider(TestData.Now))
            .AddSingleton(Options.Create(new NotificationOptions()))
            .AddSingleton<ISubscriptionSource>(new InMemorySubscriptionSource(TestData.All))
            .AddSingleton<INotificationStore>(_store)
            .AddSingleton<IEmailSender>(_sender)
            .AddScoped<DeliveryDispatcher>()
            .AddScoped<AlertNotificationService>();

        services.AddMassTransitTestHarness(x =>
        {
            x.AddConsumer<AlertTriggeredConsumer>();
            x.AddConsumer<CompositeAlertTriggeredConsumer>();
            x.UsingInMemory((ctx, cfg) =>
                cfg.ReceiveEndpoint(NotificationEndpoint.QueueName, e =>
                    NotificationEndpoint.Configure(e, ctx, new[] { TimeSpan.Zero, TimeSpan.Zero })));
        });

        _provider = services.BuildServiceProvider(validateScopes: true);
        _harness = _provider.GetRequiredService<ITestHarness>();
        await _harness.Start();
    }

    public async Task DisposeAsync()
    {
        await _harness.Stop();
        await _provider.DisposeAsync();
    }

    [Fact]
    public async Task AlertTriggered_on_the_bus_produces_one_mail()
    {
        var evt = TestData.AqiEvent();

        await _harness.Bus.Publish(evt);
        await ConsumedAsync<AlertTriggeredConsumer, AlertTriggered>(1);

        var mail = Assert.Single(_sender.Sent);
        Assert.Equal("alice@envirowatch.local", mail.To);
        Assert.Equal("[EnviroWatch] WARNING: Unhealthy air quality in Hanoi", mail.Subject);
    }

    [Fact]
    public async Task CompositeAlertTriggered_on_the_bus_produces_mails_with_both_conditions()
    {
        await _harness.Bus.Publish(TestData.RespiratoryEvent());
        await ConsumedAsync<CompositeAlertTriggeredConsumer, CompositeAlertTriggered>(1);

        Assert.Equal(2, _sender.Sent.Count); // Alice + Em
        Assert.All(_sender.Sent, m => Assert.Contains("Humidity 92 % (threshold >= 85 %)", m.TextBody));
    }

    [Fact]
    public async Task Same_event_published_three_times_sends_one_mail_and_timestamp_survives_the_bus()
    {
        var evt = TestData.AqiEvent(TestData.Since.AddTicks(1234567));

        for (var i = 0; i < 3; i++)
        {
            await _harness.Bus.Publish(evt);
        }

        await ConsumedAsync<AlertTriggeredConsumer, AlertTriggered>(3);

        Assert.Single(_sender.Sent);
        Assert.Single(_store.Notifications);
        var consumed = _harness.GetConsumerHarness<AlertTriggeredConsumer>().Consumed.Select<AlertTriggered>().ToList();
        Assert.Equal(3, consumed.Select(c => c.Context.MessageId).Distinct().Count());
        Assert.All(consumed, c => Assert.Equal(evt.Timestamp, c.Context.Message.Timestamp));
    }

    [Fact]
    public async Task Transient_failure_is_retried_by_masstransit_and_others_are_not_resent()
    {
        _sender.FailTransiently("alice@envirowatch.local", times: 1);

        await _harness.Bus.Publish(TestData.RespiratoryEvent());
        await ConsumedAsync<CompositeAlertTriggeredConsumer, CompositeAlertTriggered>(1);

        Assert.Single(_sender.SentTo("alice@envirowatch.local"));
        Assert.Single(_sender.SentTo("em@envirowatch.local"));
        Assert.Equal(3, _sender.Attempts); // Alice lỗi, Em, Alice (retry)
        Assert.Empty(_harness.Published.Select<Fault<CompositeAlertTriggered>>());
    }

    [Fact]
    public async Task Invalid_event_is_dropped_without_retry_or_fault()
    {
        await _harness.Bus.Publish(TestData.AqiEvent() with { Metric = "aqi\r\nBcc: evil@attacker.test" });
        await ConsumedAsync<AlertTriggeredConsumer, AlertTriggered>(1);

        Assert.Empty(_sender.Sent);
        Assert.Empty(_store.Notifications);
        Assert.Empty(_harness.Published.Select<Fault<AlertTriggered>>());
    }

    /// <summary>Chờ tới khi consumer đã xử lý XONG đủ <paramref name="count"/> message (kể cả retry).</summary>
    private async Task ConsumedAsync<TConsumer, TMessage>(int count)
        where TConsumer : class, IConsumer
        where TMessage : class
    {
        var consumer = _harness.GetConsumerHarness<TConsumer>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (consumer.Consumed.Select<TMessage>().Count() < count)
        {
            await Task.Delay(20, timeout.Token);
        }

        await _harness.InactivityTask.WaitAsync(timeout.Token);
    }
}
