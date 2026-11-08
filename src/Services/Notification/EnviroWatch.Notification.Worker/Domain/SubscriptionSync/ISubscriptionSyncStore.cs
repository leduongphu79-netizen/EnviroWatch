namespace EnviroWatch.Notification.Worker.Domain.SubscriptionSync;

public interface ISubscriptionSyncStore
{
    /// <summary>
    /// Áp snapshot trong MỘT giao dịch (docs/subscription-sync-design.md §3.3). Lỗi ở bất kỳ bước nào hoàn tác cả bản ghi Version,
    /// nên bản giao lại vẫn áp được.
    /// </summary>
    Task<SyncOutcome> ApplyAsync(SubscriptionSyncPlan plan, DateTimeOffset now, CancellationToken ct);
}
