using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.InMemory;
using EnviroWatch.Identity.Api.Domain.SubscriptionSync;
using EnviroWatch.Identity.Api.Messaging;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>
/// Cờ Mandatory trên RabbitMQ THẬT (docs/subscription-sync-design.md §2.2). Harness in-memory không có khái niệm "không route được" nên
/// không test được điều này. Mỗi ca dùng vhost riêng và tự xóa.
/// </summary>
public class RabbitMqSnapshotPublisherTests : IAsyncLifetime
{
    private static readonly Guid Hanoi = RegionCatalog.FindBySlug("hanoi")!.Id;

    private readonly InMemoryIdentityStore _store = new();

    private RabbitMqTestVirtualHost _vhost = null!;
    private ServiceProvider _provider = null!;
    private IBusControl _bus = null!;

    public async Task InitializeAsync()
    {
        _vhost = await RabbitMqTestVirtualHost.CreateAsync();
        (_provider, _bus) = await StartBusAsync(RabbitMqTestVirtualHost.Host, _vhost.Name);
    }

    public async Task DisposeAsync()
    {
        await _bus.StopAsync();
        await _provider.DisposeAsync();
        await _vhost.DisposeAsync();
    }

    private static async Task<(ServiceProvider, IBusControl)> StartBusAsync(
        string host, string vhost, bool waitForConnection = true, ushort port = 5672, ILoggerProvider? logs = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(b =>
        {
            if (logs is not null)
            {
                b.AddProvider(logs).SetMinimumLevel(LogLevel.Trace);
            }
        });
        services.AddMassTransit(x => x.UsingRabbitMq((_, cfg) => cfg.Host(host, port, vhost, h =>
        {
            h.Username(RabbitMqTestVirtualHost.User);
            h.Password(RabbitMqTestVirtualHost.Pass);
            h.PublisherConfirmation = true;
        })));

        var provider = services.BuildServiceProvider();
        var bus = provider.GetRequiredService<IBusControl>();
        if (waitForConnection)
        {
            await bus.StartAsync(new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token);
        }

        return (provider, bus);
    }

    private SnapshotPublishRunner Runner(TimeSpan? timeout = null) => new(
        _store, new MassTransitSnapshotPublisher(_bus),
        Options.Create(new IdentityServiceOptions { SubscriptionSync = new SubscriptionSyncOptions { PublishTimeout = timeout ?? TimeSpan.FromSeconds(15) } }),
        TimeProvider.System, NullLogger<SnapshotPublishRunner>.Instance);

    private async Task<UserAccount> PendingUserAsync()
    {
        var user = new UserAccount(Guid.NewGuid(), TestData.UniqueEmail("rmq"), "R", "x", Roles.User, AccountStatus.Active, 0, 1, TestData.Now, TestData.Now, null, null, null);
        await _store.TryCreateAsync(user, default);
        await _store.UpsertAsync(user.Id, Hanoi, "warning", null, true, 10, TestData.Now, default);
        return user;
    }

    private static UserSubscriptionsSnapshot Sample() =>
        new(Guid.NewGuid(), 1, true, "a@test.invalid", "A", [new UserSubscriptionEntry(Hanoi, "warning", null)], TestData.Now);

    [Fact]
    public async Task Unroutable_snapshot_throws_message_returned_exception()
    {
        await Assert.ThrowsAsync<MessageReturnedException>(() => new MassTransitSnapshotPublisher(_bus).PublishAsync(Sample(), CancellationToken.None));
    }

    [Fact]
    public async Task Without_mandatory_the_broker_silently_drops_it_which_is_why_the_flag_exists()
    {
        // Đối chứng: chứng minh rủi ro có thật chứ không phải giả định. Không ném, không ai nhận.
        await _bus.Publish(Sample());
    }

    [Fact]
    public async Task Unroutable_snapshot_is_not_marked_published()
    {
        await PendingUserAsync();

        var result = await Runner().RunOnceAsync(default);

        Assert.True(result.Failed);
        Assert.Equal(nameof(MessageReturnedException), result.FailureType);
        Assert.Equal(0, result.Published);
        Assert.Equal(1, await _store.CountPendingAsync(default));
    }

    [Fact]
    public async Task Once_a_queue_is_bound_the_retry_is_delivered_with_null_rule_ids_intact_and_marked()
    {
        var user = await PendingUserAsync();
        Assert.True((await Runner().RunOnceAsync(default)).Failed);

        var received = new TaskCompletionSource<UserSubscriptionsSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = _bus.ConnectReceiveEndpoint("identity-test-subscriptions", e => e.Handler<UserSubscriptionsSnapshot>(ctx =>
        {
            received.TrySetResult(ctx.Message);
            return Task.CompletedTask;
        }));
        await handle.Ready;

        var result = await Runner().RunOnceAsync(default);

        Assert.Equal((1, false), (result.Published, result.Failed));
        Assert.Equal(0, await _store.CountPendingAsync(default));

        var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal((user.Id, 2L), (message.UserId, message.Version));
        Assert.Null(Assert.Single(message.Subscriptions).RuleIds); // qua transport thật, không chỉ qua Serialize/Deserialize
    }

    [Fact]
    public async Task Real_bus_logs_at_trace_level_contain_neither_address_nor_snapshot_body()
    {
        using var logs = new CapturingLoggerProvider();
        var (provider, bus) = await StartBusAsync(RabbitMqTestVirtualHost.Host, _vhost.Name, logs: logs);
        await using (provider)
        {
            const string address = "leak-check@test.invalid";
            var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var handle = bus.ConnectReceiveEndpoint("identity-test-leak", e => e.Handler<UserSubscriptionsSnapshot>(_ =>
            {
                received.TrySetResult();
                return Task.CompletedTask;
            }));
            await handle.Ready;

            await new MassTransitSnapshotPublisher(bus).PublishAsync(Sample() with { Email = address, DisplayName = "Leak Check Name" }, CancellationToken.None);
            await received.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await bus.StopAsync();

            Assert.NotEmpty(logs.Entries);
            Assert.DoesNotContain(address, logs.AllText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Leak Check Name", logs.AllText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Broker_unreachable_publish_honours_the_cancellation_token()
    {
        // Cổng 1 không có gì lắng nghe. Không chờ kết nối được lúc start, giống Identity khởi động khi RabbitMQ đang sập.
        var (provider, bus) = await StartBusAsync("127.0.0.1", "/", waitForConnection: false, port: 1);
        await using (provider)
        {
            using var startTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await bus.StartAsync(startTimeout.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or RabbitMqConnectionException or MassTransitException)
            {
                // Không kết nối được lúc start là điều đang được mô phỏng.
            }

            using var publishTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var publish = new MassTransitSnapshotPublisher(bus).PublishAsync(Sample(), publishTimeout.Token);

            var finished = await Task.WhenAny(publish, Task.Delay(TimeSpan.FromSeconds(30)));

            Assert.Same(publish, finished); // không treo
            Assert.True(publish.IsFaulted || publish.IsCanceled);
        }
    }
}
