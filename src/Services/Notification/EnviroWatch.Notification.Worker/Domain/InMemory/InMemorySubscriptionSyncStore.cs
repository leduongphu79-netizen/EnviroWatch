using EnviroWatch.Notification.Worker.Domain.SubscriptionSync;

namespace EnviroWatch.Notification.Worker.Domain.InMemory;

/// <summary>Bản trong bộ nhớ cho test consumer: chỉ có cổng Version (cùng ngữ nghĩa "lớn hơn nghiêm ngặt") và ghi lại bản đã áp.</summary>
public sealed class InMemorySubscriptionSyncStore : ISubscriptionSyncStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, long> _versions = [];
    private readonly List<SubscriptionSyncPlan> _applied = [];

    public IReadOnlyList<SubscriptionSyncPlan> Applied
    {
        get
        {
            lock (_gate)
            {
                return _applied.ToArray();
            }
        }
    }

    /// <summary>Trả exception để giả lập lỗi cho lần áp đó; null = thành công.</summary>
    public Func<SubscriptionSyncPlan, Exception?> FailWith { get; set; } = _ => null;

    public Task<SyncOutcome> ApplyAsync(SubscriptionSyncPlan plan, DateTimeOffset now, CancellationToken ct)
    {
        var failure = FailWith(plan);
        if (failure is not null)
        {
            throw failure;
        }

        lock (_gate)
        {
            if (_versions.TryGetValue(plan.UserId, out var current) && current >= plan.Version)
            {
                return Task.FromResult(SyncOutcome.Stale);
            }

            _versions[plan.UserId] = plan.Version;
            _applied.Add(plan);
            return Task.FromResult(new SyncOutcome(true, 0, 0));
        }
    }
}
