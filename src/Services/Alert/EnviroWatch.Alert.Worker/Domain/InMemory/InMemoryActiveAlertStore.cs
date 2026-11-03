using System.Collections.Concurrent;

namespace EnviroWatch.Alert.Worker.Domain.InMemory;

/// <summary>
/// Bản in-memory của <see cref="IActiveAlertStore"/> — tương đương <c>Map</c> trong
/// <c>AlertTracker</c> của prototype. Dùng cho unit test (Bước 2) và integration test (Bước 3,
/// để không cần Postgres). Production dùng bản EF Core trên <c>alert_db</c>.
/// </summary>
public sealed class InMemoryActiveAlertStore : IActiveAlertStore
{
    // key: "{regionId}:{ruleCode}" — đúng cách đánh khóa của prototype.
    private readonly ConcurrentDictionary<string, ActiveAlert> _active = new(StringComparer.Ordinal);

    private static string KeyOf(Guid regionId, string ruleCode) => $"{regionId:D}:{ruleCode}";

    public Task<IReadOnlyList<ActiveAlert>> GetActiveAsync(Guid regionId, CancellationToken ct = default)
    {
        var result = new List<ActiveAlert>();

        foreach (var alert in _active.Values)
        {
            if (alert.RegionId == regionId)
            {
                result.Add(alert);
            }
        }

        return Task.FromResult<IReadOnlyList<ActiveAlert>>(result);
    }

    public Task<bool> TryAddAsync(ActiveAlert alert, CancellationToken ct = default) =>
        Task.FromResult(_active.TryAdd(KeyOf(alert.RegionId, alert.RuleCode), alert));

    public Task RefreshAsync(ActiveAlert alert, CancellationToken ct = default)
    {
        // Instance đã được cập nhật tại chỗ bởi ActiveAlert.Refresh; chỉ cần đảm bảo nó còn trong store.
        _active[KeyOf(alert.RegionId, alert.RuleCode)] = alert;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Guid regionId, string ruleCode, CancellationToken ct = default)
    {
        _active.TryRemove(KeyOf(regionId, ruleCode), out _);
        return Task.CompletedTask;
    }
}
