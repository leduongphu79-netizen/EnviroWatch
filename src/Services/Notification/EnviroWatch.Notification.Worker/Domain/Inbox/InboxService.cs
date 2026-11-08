using Microsoft.Extensions.Logging;

namespace EnviroWatch.Notification.Worker.Domain.Inbox;

/// <summary>Logic thuần của API đọc thông báo (design §1): phân trang, trần đếm, chiếu whitelist. Không biết HTTP hay Postgres.</summary>
public sealed class InboxService
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;
    public const int UnreadCap = 1000;

    private readonly IInboxStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger<InboxService> _log;

    public InboxService(IInboxStore store, TimeProvider time, ILogger<InboxService> log)
    {
        _store = store;
        _time = time;
        _log = log;
    }

    public async Task<InboxPage> ListAsync(Guid userId, bool unreadOnly, InboxCursor? after, int limit, CancellationToken ct)
    {
        // Lấy thêm một dòng chỉ để biết còn trang sau, khỏi cần COUNT(*).
        var rows = await _store.ListAsync(userId, unreadOnly, after, limit + 1, ct);
        var page = rows.Take(limit).ToList();
        var next = rows.Count > limit ? new InboxCursor(page[^1].CreatedAt, page[^1].Id).Encode() : null;
        return new InboxPage(page.Select(Project).ToList(), next);
    }

    public async Task<UnreadCount> CountUnreadAsync(Guid userId, CancellationToken ct)
    {
        var counted = await _store.CountUnreadAsync(userId, UnreadCap + 1, ct);
        return counted > UnreadCap ? new UnreadCount(UnreadCap, true) : new UnreadCount(counted, false);
    }

    public async Task<InboxItem?> MarkReadAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var entry = await _store.MarkReadAsync(userId, id, Now(), ct);
        return entry is null ? null : Project(entry);
    }

    public Task<int?> MarkAllReadAsync(Guid userId, Guid upTo, CancellationToken ct) =>
        _store.MarkAllReadAsync(userId, upTo, Now(), ct);

    /// <summary>Cắt về micro giây như <c>timestamptz</c>: bản in-memory và Postgres trả cùng một giá trị.</summary>
    private DateTimeOffset Now() => AlertKey.Normalize(_time.GetUtcNow());

    private InboxItem Project(InboxEntry entry)
    {
        var (item, regionKnown, payloadValid) = InboxMapper.Map(entry);
        if (!regionKnown)
        {
            _log.LogWarning("Notification {NotificationId} references a region missing from the catalog", entry.Id);
        }

        if (!payloadValid)
        {
            // Không log nội dung payload.
            _log.LogWarning("Notification {NotificationId} has an unusable stored payload; returning it without conditions", entry.Id);
        }

        return item;
    }
}
