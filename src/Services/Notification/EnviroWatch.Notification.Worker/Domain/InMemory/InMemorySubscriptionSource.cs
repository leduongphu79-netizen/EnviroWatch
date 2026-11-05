namespace EnviroWatch.Notification.Worker.Domain.InMemory;

/// <summary><see cref="ISubscriptionSource"/> trong bộ nhớ cho unit test.</summary>
public sealed class InMemorySubscriptionSource : ISubscriptionSource
{
    private readonly List<Subscription> _items;

    public InMemorySubscriptionSource(IEnumerable<Subscription> items)
    {
        _items = items.ToList();
    }

    public Task<IReadOnlyList<Subscription>> GetEnabledForRegionAsync(Guid regionId, CancellationToken ct)
    {
        IReadOnlyList<Subscription> result = _items.Where(s => s.Enabled && s.RegionId == regionId).ToList();
        return Task.FromResult(result);
    }
}
