using EnviroWatch.Contracts.Events;
using EnviroWatch.Notification.Worker.Domain.InMemory;
using EnviroWatch.Notification.Worker.Domain.SubscriptionSync;
using EnviroWatch.Notification.Worker.Messaging;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Consumer qua MassTransit harness (in-memory) với đúng cấu hình endpoint production, chỉ rút retry về 0 giây.</summary>
public sealed class SubscriptionSnapshotConsumerTests : IAsyncLifetime
{
    private const string Address = "consumer@test.invalid";

    private readonly InMemorySubscriptionSyncStore _store = new();
    private readonly CapturingLoggerProvider _logs = new();
    private ServiceProvider _provider = null!;
    private ITestHarness _harness = null!;

    public async Task InitializeAsync()
    {
        var services = new ServiceCollection()
            .AddLogging(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(_logs))
            .AddSingleton<TimeProvider>(new ManualTimeProvider(TestData.Now))
            .AddSingleton<ISubscriptionSyncStore>(_store);

        services.AddMassTransitTestHarness(x =>
        {
            x.AddConsumer<SubscriptionSnapshotConsumer>();
            x.UsingInMemory((ctx, cfg) =>
                cfg.ReceiveEndpoint(SubscriptionSyncEndpoint.QueueName, e =>
                    SubscriptionSyncEndpoint.Configure(e, ctx, [TimeSpan.Zero, TimeSpan.Zero])));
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

    private static UserSubscriptionsSnapshot Snapshot(long version = 1, Guid? user = null) => new(
        user ?? Guid.NewGuid(), version, true, Address, "Consumer",
        [new UserSubscriptionEntry(TestData.Hanoi.Id, "warning", null)], TestData.Now);

    private async Task ConsumedAsync(int count)
    {
        var consumer = _harness.GetConsumerHarness<SubscriptionSnapshotConsumer>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (consumer.Consumed.Select<UserSubscriptionsSnapshot>().Count() < count && !timeout.IsCancellationRequested)
        {
            await Task.Delay(10);
        }

        Assert.Equal(count, consumer.Consumed.Select<UserSubscriptionsSnapshot>().Count());
    }

    [Fact]
    public async Task Valid_snapshot_reaches_the_store()
    {
        var snapshot = Snapshot(3);

        await _harness.Bus.Publish(snapshot);
        await ConsumedAsync(1);

        var plan = Assert.Single(_store.Applied);
        Assert.Equal((snapshot.UserId, 3L, Address), (plan.UserId, plan.Version, plan.Email));
        Assert.Null(Assert.Single(plan.Entries).RuleIds);
    }

    [Fact]
    public async Task Duplicate_delivery_is_applied_once()
    {
        var user = Guid.NewGuid();
        await _harness.Bus.Publish(Snapshot(2, user));
        await _harness.Bus.Publish(Snapshot(2, user));
        await _harness.Bus.Publish(Snapshot(1, user));
        await ConsumedAsync(3);

        Assert.Single(_store.Applied);
    }

    [Fact]
    public async Task Garbage_is_logged_and_dropped_without_retry_or_fault()
    {
        await _harness.Bus.Publish(Snapshot() with { UserId = Guid.Empty });
        await ConsumedAsync(1);

        Assert.Empty(_store.Applied);
        Assert.Equal(1, _harness.GetConsumerHarness<SubscriptionSnapshotConsumer>().Consumed.Select<UserSubscriptionsSnapshot>().Count());
        Assert.Empty(_harness.Published.Select<Fault<UserSubscriptionsSnapshot>>());
        Assert.Contains(_logs.Lines, l => l.Contains("[Warning]") && l.Contains("Dropping invalid"));
    }

    [Fact]
    public async Task Partly_bad_snapshot_applies_the_good_entries_and_warns_about_the_rest()
    {
        var snapshot = Snapshot() with
        {
            Subscriptions = [new UserSubscriptionEntry(TestData.Hanoi.Id, "warning", null), new UserSubscriptionEntry(Guid.NewGuid(), "warning", null)],
        };

        await _harness.Bus.Publish(snapshot);
        await ConsumedAsync(1);

        Assert.Single(Assert.Single(_store.Applied).Entries);
        Assert.Contains(_logs.Lines, l => l.Contains("[Warning]") && l.Contains("Dropping part"));
    }

    [Fact]
    public async Task Database_error_is_retried_and_then_applied()
    {
        var failures = 1;
        _store.FailWith = _ => Interlocked.Decrement(ref failures) >= 0 ? new NpgsqlException("connection lost") : null;

        await _harness.Bus.Publish(Snapshot());
        await ConsumedAsync(1);

        Assert.Single(_store.Applied);
    }

    [Fact]
    public async Task Persistent_database_error_ends_in_a_fault_for_the_error_queue()
    {
        _store.FailWith = _ => new NpgsqlException("connection lost");

        await _harness.Bus.Publish(Snapshot());
        Assert.True(await _harness.Published.Any<Fault<UserSubscriptionsSnapshot>>());

        Assert.Empty(_store.Applied);
    }

    [Fact]
    public async Task Unexpected_error_is_not_retried()
    {
        var attempts = 0;
        _store.FailWith = _ =>
        {
            Interlocked.Increment(ref attempts);
            return new InvalidOperationException("bug");
        };

        await _harness.Bus.Publish(Snapshot());
        Assert.True(await _harness.Published.Any<Fault<UserSubscriptionsSnapshot>>());

        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task Logs_at_trace_level_contain_no_address_on_any_path()
    {
        await _harness.Bus.Publish(Snapshot());
        await _harness.Bus.Publish(Snapshot() with { UserId = Guid.Empty });
        await _harness.Bus.Publish(Snapshot() with { Email = "not-valid-" + Address + "\r\n" });
        await _harness.Bus.Publish(Snapshot() with { Subscriptions = [new UserSubscriptionEntry(Guid.NewGuid(), "warning", null)] });
        await ConsumedAsync(4);

        Assert.NotEmpty(_logs.Lines);
        Assert.DoesNotContain(_logs.Lines, l => l.Contains(Address, StringComparison.OrdinalIgnoreCase));
    }
}
