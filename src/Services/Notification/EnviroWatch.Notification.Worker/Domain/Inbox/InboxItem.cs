namespace EnviroWatch.Notification.Worker.Domain.Inbox;

public sealed record InboxRegion(string Slug, string Name, string Country);

public sealed record InboxRule(Guid Id, string Code, string Name);

public sealed record InboxCondition(string Metric, string Name, string Unit, double Value, double Threshold, string Comparator);

/// <summary>Thông báo đã chiếu qua whitelist (design §2).</summary>
public sealed record InboxItem(
    Guid Id,
    string Kind,
    string Severity,
    string Title,
    string Body,
    InboxRegion Region,
    InboxRule Rule,
    IReadOnlyList<InboxCondition> Conditions,
    string Advice,
    DateTimeOffset Since,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt);

public sealed record InboxPage(IReadOnlyList<InboxItem> Items, string? NextCursor);

public sealed record UnreadCount(int Unread, bool Capped);
