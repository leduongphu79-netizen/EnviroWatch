using EnviroWatch.Notification.Worker.Domain.Inbox;

namespace EnviroWatch.Notification.Worker.Domain.InMemory;

/// <summary>Bản trong bộ nhớ của <see cref="IInboxStore"/> cho test; cùng ngữ nghĩa với Postgres (<c>InboxStoreContractTests</c> chạy cho cả hai).</summary>
public sealed class InMemoryInboxStore : IInboxStore
{
    private readonly object _gate = new();
    private readonly List<(Guid UserId, InboxEntry Entry)> _rows = [];

    public void Add(Guid userId, InboxEntry entry)
    {
        lock (_gate)
        {
            _rows.Add((userId, entry));
        }
    }

    public Task<IReadOnlyList<InboxEntry>> ListAsync(Guid userId, bool unreadOnly, InboxCursor? after, int take, CancellationToken ct)
    {
        lock (_gate)
        {
            IReadOnlyList<InboxEntry> result = Newest(userId)
                .Where(e => !unreadOnly || e.ReadAt is null)
                .Where(e => after is not { } c || Compare(e, c.CreatedAt, c.Id) < 0)
                .Take(take)
                .ToList();
            return Task.FromResult(result);
        }
    }

    public Task<int> CountUnreadAsync(Guid userId, int limit, CancellationToken ct)
    {
        lock (_gate)
        {
            return Task.FromResult(Math.Min(limit, _rows.Count(r => r.UserId == userId && r.Entry.ReadAt is null)));
        }
    }

    public Task<InboxEntry?> MarkReadAsync(Guid userId, Guid id, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            var index = _rows.FindIndex(r => r.UserId == userId && r.Entry.Id == id);
            if (index < 0)
            {
                return Task.FromResult<InboxEntry?>(null);
            }

            var updated = _rows[index].Entry with { ReadAt = _rows[index].Entry.ReadAt ?? now };
            _rows[index] = (userId, updated);
            return Task.FromResult<InboxEntry?>(updated);
        }
    }

    public Task<int?> MarkAllReadAsync(Guid userId, Guid upTo, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            var anchorIndex = _rows.FindIndex(r => r.UserId == userId && r.Entry.Id == upTo);
            if (anchorIndex < 0)
            {
                return Task.FromResult<int?>(null);
            }

            var anchor = _rows[anchorIndex].Entry;
            var marked = 0;
            for (var i = 0; i < _rows.Count; i++)
            {
                var (rowUser, entry) = _rows[i];
                if (rowUser == userId && entry.ReadAt is null && Compare(entry, anchor.CreatedAt, anchor.Id) <= 0)
                {
                    _rows[i] = (rowUser, entry with { ReadAt = now });
                    marked++;
                }
            }

            return Task.FromResult<int?>(marked);
        }
    }

    private IEnumerable<InboxEntry> Newest(Guid userId) =>
        _rows.Where(r => r.UserId == userId).Select(r => r.Entry).OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id);

    private static int Compare(InboxEntry e, DateTimeOffset createdAt, Guid id)
    {
        var byTime = e.CreatedAt.CompareTo(createdAt);
        return byTime != 0 ? byTime : e.Id.CompareTo(id);
    }
}
