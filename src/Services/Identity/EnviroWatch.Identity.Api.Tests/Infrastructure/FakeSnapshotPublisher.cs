using System.Collections.Concurrent;
using EnviroWatch.Contracts.Events;
using EnviroWatch.Identity.Api.Domain.SubscriptionSync;

namespace EnviroWatch.Identity.Api.Tests.Infrastructure;

/// <summary>Bus giả: ghi lại snapshot, lập trình được để lỗi từ lần thứ N, hoặc treo tới khi bị hủy.</summary>
public sealed class FakeSnapshotPublisher : ISnapshotPublisher
{
    private readonly ConcurrentQueue<UserSubscriptionsSnapshot> _sent = new();
    private int _attempts;

    public IReadOnlyList<UserSubscriptionsSnapshot> Sent => _sent.ToArray();

    public int Attempts => Volatile.Read(ref _attempts);

    public int? FailFrom { get; set; }

    public bool Hang { get; set; }

    public Func<Task>? OnPublish { get; set; }

    public async Task PublishAsync(UserSubscriptionsSnapshot snapshot, CancellationToken ct)
    {
        var attempt = Interlocked.Increment(ref _attempts);
        if (Hang)
        {
            await Task.Delay(Timeout.Infinite, ct);
        }

        if (FailFrom is { } from && attempt >= from)
        {
            throw new InvalidOperationException("broker unavailable");
        }

        if (OnPublish is not null)
        {
            await OnPublish();
        }

        _sent.Enqueue(snapshot);
    }
}
