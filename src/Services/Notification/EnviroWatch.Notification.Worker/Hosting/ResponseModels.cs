using EnviroWatch.Notification.Worker.Domain.Inbox;

namespace EnviroWatch.Notification.Worker.Hosting;

/// <summary>
/// Hình dạng phản hồi (whitelist, design §2): DTO viết tay, không serialize thẳng dòng DB hay jsonb. Thời gian là <see cref="DateTime"/> UTC để JSON có hậu tố <c>Z</c>
/// (<see cref="DateTimeOffset"/> offset 0 sẽ in <c>+00:00</c>).
/// </summary>
public sealed record NotificationListResponse(IReadOnlyList<NotificationResponse> Items, string? NextCursor)
{
    public static NotificationListResponse From(InboxPage page) => new(page.Items.Select(NotificationResponse.From).ToList(), page.NextCursor);
}

public sealed record RegionResponse(string Slug, string Name, string Country);

public sealed record RuleResponse(Guid Id, string Code, string Name);

public sealed record ConditionResponse(string Metric, string Name, string Unit, double Value, double Threshold, string Comparator);

public sealed record NotificationResponse(
    Guid Id,
    string Kind,
    string Severity,
    string Title,
    string Body,
    RegionResponse Region,
    RuleResponse Rule,
    IReadOnlyList<ConditionResponse> Conditions,
    string Advice,
    DateTime Since,
    DateTime CreatedAt,
    DateTime? ReadAt)
{
    public static NotificationResponse From(InboxItem i) => new(
        i.Id,
        i.Kind,
        i.Severity,
        i.Title,
        i.Body,
        new RegionResponse(i.Region.Slug, i.Region.Name, i.Region.Country),
        new RuleResponse(i.Rule.Id, i.Rule.Code, i.Rule.Name),
        i.Conditions.Select(c => new ConditionResponse(c.Metric, c.Name, c.Unit, c.Value, c.Threshold, c.Comparator)).ToList(),
        i.Advice,
        i.Since.UtcDateTime,
        i.CreatedAt.UtcDateTime,
        i.ReadAt?.UtcDateTime);
}

public sealed record UnreadCountResponse(int Unread, bool Capped);

public sealed record MarkAllReadResponse(int Marked);
