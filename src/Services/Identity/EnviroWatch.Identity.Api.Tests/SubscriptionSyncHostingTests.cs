using EnviroWatch.Contracts.Events;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.InMemory;
using EnviroWatch.Identity.Api.Domain.SubscriptionSync;
using EnviroWatch.Identity.Api.Hosting;
using EnviroWatch.Identity.Api.Messaging;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>Vòng lặp nền, cấu hình, MassTransit harness, và bảo đảm API không phụ thuộc bus (docs/subscription-sync-design.md §2).</summary>
public class SubscriptionSyncHostingTests
{
    private static readonly Guid Hanoi = RegionCatalog.FindBySlug("hanoi")!.Id;

    private readonly InMemoryIdentityStore _store = new();
    private readonly FakeSnapshotPublisher _publisher = new();

    private async Task UserAsync()
    {
        var user = new UserAccount(Guid.NewGuid(), TestData.UniqueEmail("h"), "H", "x", Roles.User, AccountStatus.Active, 0, 1, TestData.Now, TestData.Now, null, null, null);
        await _store.TryCreateAsync(user, default);
    }

    private SubscriptionSnapshotPublisherService Service(bool enabled = true, TimeSpan? poll = null, ILoggerFactory? logs = null)
    {
        var options = Options.Create(new IdentityServiceOptions
        {
            SubscriptionSync = new SubscriptionSyncOptions { Enabled = enabled, PollInterval = poll ?? TimeSpan.FromMilliseconds(20) },
        });
        var factory = logs ?? NullLoggerFactory.Instance;
        var runner = new SnapshotPublishRunner(_store, _publisher, options, TimeProvider.System, factory.CreateLogger<SnapshotPublishRunner>());
        return new SubscriptionSnapshotPublisherService(runner, _store, options, TimeProvider.System, factory.CreateLogger<SubscriptionSnapshotPublisherService>());
    }

    private async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "Điều kiện không xảy ra trong 15 s.");
    }

    [Fact]
    public async Task Service_drains_the_outbox_and_keeps_polling_for_new_changes()
    {
        await UserAsync();
        var service = Service();
        await service.StartAsync(default);

        await WaitUntilAsync(() => _publisher.Sent.Count == 1);
        await UserAsync();
        await WaitUntilAsync(() => _publisher.Sent.Count == 2);

        await service.StopAsync(default);
    }

    [Fact]
    public async Task Disabled_service_publishes_nothing()
    {
        await UserAsync();
        var service = Service(enabled: false, poll: TimeSpan.FromMilliseconds(5));

        await service.StartAsync(default);
        await Task.Delay(100);
        await service.StopAsync(default);

        Assert.Equal(0, _publisher.Attempts);
        Assert.Equal(1, await _store.CountPendingAsync(default));
    }

    [Fact]
    public async Task Service_recovers_after_a_broker_outage_without_losing_the_change()
    {
        await UserAsync();
        _publisher.FailFrom = 1;
        var service = Service();
        await service.StartAsync(default);

        await WaitUntilAsync(() => _publisher.Attempts >= 1);
        Assert.Equal(1, await _store.CountPendingAsync(default));

        _publisher.FailFrom = null;
        await WaitUntilAsync(() => _publisher.Sent.Count == 1);
        await service.StopAsync(default);

        Assert.Equal(0, await _store.CountPendingAsync(default));
    }

    [Fact]
    public async Task Repeated_failures_log_at_most_one_warning_per_minute()
    {
        await UserAsync();
        _publisher.FailFrom = 1;
        using var logs = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        var service = Service(logs: factory);

        await service.StartAsync(default);
        await WaitUntilAsync(() => _publisher.Attempts >= 2); // lần lùi đầu là 1 s, nên có ít nhất hai lần lỗi
        await service.StopAsync(default);

        Assert.Single(logs.Entries, e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Harness_receives_the_real_message_type_with_all_fields()
    {
        await using var provider = new ServiceCollection().AddMassTransitTestHarness().BuildServiceProvider(true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        var snapshot = new UserSubscriptionsSnapshot(Guid.NewGuid(), 4, true, "a@test.invalid", "A", [new UserSubscriptionEntry(Hanoi, "critical", null)], TestData.Now);

        // Không có RabbitMqSendContext trên bus in-memory: publisher phải vẫn chạy.
        await new MassTransitSnapshotPublisher(provider.GetRequiredService<IBus>()).PublishAsync(snapshot, default);

        var published = harness.Published.Select<UserSubscriptionsSnapshot>().Single().Context.Message;
        Assert.Equal(snapshot.UserId, published.UserId);
        Assert.Equal(4, published.Version);
        Assert.Null(Assert.Single(published.Subscriptions).RuleIds);
    }

    [Fact]
    public async Task Subscription_api_never_touches_the_bus()
    {
        using var factory = new IdentityApiFactory();
        var api = new ApiClient(factory.CreateClient());
        var user = await Accounts.UserAsync(api, "api");

        var response = await api.PutJsonAsync("/api/v1/me/subscriptions/hanoi", new { minSeverity = "warning" }, user.Token);

        Assert.True(response.IsSuccessStatusCode);
        Assert.Empty(factory.Services.GetRequiredService<ITestHarness>().Published.Select<UserSubscriptionsSnapshot>());
        Assert.Equal(1, await factory.Store.CountPendingAsync(default)); // việc gửi thuộc về publisher nền
    }

    [Fact]
    public void Test_host_has_no_route_to_the_default_database_or_broker()
    {
        using var factory = new IdentityApiFactory();
        _ = factory.CreateClient();
        using var scope = factory.Services.CreateScope();

        Assert.Contains("Port=1", scope.ServiceProvider.GetRequiredService<Npgsql.NpgsqlDataSource>().ConnectionString);
        Assert.Contains("Port=1", scope.ServiceProvider.GetRequiredService<EnviroWatch.Identity.Api.Data.IdentityDbContext>().Database.GetConnectionString());
        Assert.Equal("loopback", scope.ServiceProvider.GetRequiredService<IBus>().Address.Scheme);
        Assert.Same(factory.Store, scope.ServiceProvider.GetRequiredService<ISnapshotOutbox>());
    }

    [Theory]
    [InlineData("PollInterval", "00:00:00")]
    [InlineData("PublishTimeout", "00:00:00")]
    [InlineData("MaxBackoff", "00:00:00")]
    [InlineData("BatchSize", "0")]
    [InlineData("BatchSize", "1001")]
    public void Bad_sync_options_are_refused(string key, string value)
    {
        var options = new IdentityServiceOptions();
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [$"SubscriptionSync:{key}"] = value })
            .Build()
            .Bind(options);

        var result = new IdentityServiceOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("SubscriptionSync", result.FailureMessage);
    }

    [Fact]
    public void Shipped_defaults_give_twenty_users_per_second()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var options = new IdentityServiceOptions();
        new ConfigurationBuilder().AddJsonFile(path).Build().GetSection(IdentityServiceOptions.SectionName).Bind(options);

        Assert.True(options.SubscriptionSync.Enabled);
        Assert.Equal(TimeSpan.FromSeconds(5), options.SubscriptionSync.PollInterval);
        Assert.Equal(100, options.SubscriptionSync.BatchSize);
        Assert.False(new IdentityServiceOptionsValidator().Validate(null, options).Failed);
    }
}
