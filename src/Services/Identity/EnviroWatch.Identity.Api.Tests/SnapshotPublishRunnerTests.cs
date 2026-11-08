using EnviroWatch.Contracts.Regions;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.InMemory;
using EnviroWatch.Identity.Api.Domain.SubscriptionSync;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>Một lượt publisher với outbox in-memory và bus giả (docs/subscription-sync-design.md §2.1). Không RabbitMQ.</summary>
public class SnapshotPublishRunnerTests
{
    private static readonly Guid Hanoi = RegionCatalog.FindBySlug("hanoi")!.Id;

    private readonly InMemoryIdentityStore _store = new();
    private readonly FakeSnapshotPublisher _publisher = new();

    private SnapshotPublishRunner Runner(int batch = 100, ILogger<SnapshotPublishRunner>? log = null, TimeSpan? timeout = null) => new(
        _store, _publisher,
        Options.Create(new IdentityServiceOptions { SubscriptionSync = new SubscriptionSyncOptions { BatchSize = batch, PublishTimeout = timeout ?? TimeSpan.FromSeconds(5) } }),
        new ManualTimeProvider(TestData.Now), log ?? NullLogger<SnapshotPublishRunner>.Instance);

    private async Task<UserAccount> UserAsync(string? email = null)
    {
        var user = new UserAccount(Guid.NewGuid(), email ?? TestData.UniqueEmail("r"), "R", "x", Roles.User, AccountStatus.Active, 0, 1, TestData.Now, TestData.Now, null, null, null);
        await _store.TryCreateAsync(user, default);
        return user;
    }

    [Fact]
    public async Task Publishes_pending_users_and_marks_exactly_the_version_it_read()
    {
        var user = await UserAsync();
        await _store.UpsertAsync(user.Id, Hanoi, "warning", null, true, 10, TestData.Now, default);

        var result = await Runner().RunOnceAsync(default);

        Assert.Equal((1, false), (result.Published, result.Failed));
        var sent = Assert.Single(_publisher.Sent);
        Assert.Equal((user.Id, 2L, TestData.Now), (sent.UserId, sent.Version, sent.Timestamp));
        Assert.Equal(0, await _store.CountPendingAsync(default));
    }

    [Fact]
    public async Task Nothing_pending_publishes_nothing()
    {
        Assert.Equal((0, false), ((await Runner().RunOnceAsync(default)).Published, (await Runner().RunOnceAsync(default)).Failed));
        Assert.Empty(_publisher.Sent);
    }

    [Fact]
    public async Task Publish_failure_does_not_mark_and_stops_the_batch()
    {
        await UserAsync();
        await UserAsync();
        await UserAsync();
        _publisher.FailFrom = 2;

        var result = await Runner().RunOnceAsync(default);

        Assert.True(result.Failed);
        Assert.Equal(nameof(InvalidOperationException), result.FailureType);
        Assert.Equal(1, result.Published);
        Assert.Equal(2, _publisher.Attempts); // không thử tiếp người thứ ba
        Assert.Equal(2, await _store.CountPendingAsync(default));
    }

    [Fact]
    public async Task Failed_user_is_sent_again_on_the_next_run()
    {
        var user = await UserAsync();
        _publisher.FailFrom = 1;
        await Runner().RunOnceAsync(default);

        _publisher.FailFrom = null;
        var result = await Runner().RunOnceAsync(default);

        Assert.Equal(1, result.Published);
        Assert.Equal(user.Id, Assert.Single(_publisher.Sent).UserId);
        Assert.Equal(0, await _store.CountPendingAsync(default));
    }

    [Fact]
    public async Task Change_during_publish_is_sent_on_the_next_run()
    {
        var user = await UserAsync();
        _publisher.OnPublish = () => _store.UpsertAsync(user.Id, Hanoi, "warning", null, true, 10, TestData.Now, default);

        await Runner().RunOnceAsync(default);
        _publisher.OnPublish = null;

        Assert.Equal(1, await _store.CountPendingAsync(default));
        await Runner().RunOnceAsync(default);

        Assert.Equal([1L, 2L], _publisher.Sent.Select(s => s.Version));
        Assert.Single(_publisher.Sent[1].Subscriptions);
    }

    [Fact]
    public async Task Batch_size_is_respected()
    {
        for (var i = 0; i < 5; i++)
        {
            await UserAsync();
        }

        var result = await Runner(batch: 2).RunOnceAsync(default);

        Assert.Equal(2, result.Published);
        Assert.Equal(3, await _store.CountPendingAsync(default));
    }

    [Fact]
    public async Task Hanging_broker_is_cut_off_by_publish_timeout_and_not_marked()
    {
        await UserAsync();
        _publisher.Hang = true;

        // WaitAsync: nếu PublishTimeout không còn tác dụng thì test ĐỎ sau 10 giây thay vì treo cả lượt chạy.
        var result = await Runner(timeout: TimeSpan.FromMilliseconds(50)).RunOnceAsync(default).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(result.Failed);
        Assert.Equal(1, await _store.CountPendingAsync(default));
    }

    [Fact]
    public async Task Service_shutdown_propagates_instead_of_counting_as_a_broker_failure()
    {
        await UserAsync();
        _publisher.Hang = true;
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Runner().RunOnceAsync(stop.Token));
        Assert.Equal(1, await _store.CountPendingAsync(default));
    }

    [Fact]
    public async Task Logs_never_contain_the_address_at_any_level()
    {
        var email = TestData.UniqueEmail("leak");
        var user = await UserAsync(email);
        await _store.UpsertAsync(user.Id, Hanoi, "warning", null, true, 10, TestData.Now, default);
        using var logs = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));

        await Runner(log: factory.CreateLogger<SnapshotPublishRunner>()).RunOnceAsync(default);

        Assert.NotEmpty(logs.Entries);
        Assert.DoesNotContain(email, logs.AllText, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(6, 32)]
    [InlineData(7, 60)]
    [InlineData(5000, 60)]
    public void Backoff_doubles_up_to_the_ceiling_and_resets_on_success(int failures, int expectedSeconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), PublishBackoff.Next(failures, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(60)));
    }
}
