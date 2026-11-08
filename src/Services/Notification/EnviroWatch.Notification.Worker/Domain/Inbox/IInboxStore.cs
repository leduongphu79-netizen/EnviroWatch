namespace EnviroWatch.Notification.Worker.Domain.Inbox;

/// <summary>Một dòng <c>notifications</c> đọc cho API. CỐ Ý không có user id, subscription id, message id: thứ không có ở đây thì không thể rò ra phản hồi.</summary>
public sealed record InboxEntry(
    Guid Id,
    Guid RegionId,
    Guid RuleId,
    string Kind,
    string Severity,
    string Title,
    string Body,
    string PayloadJson,
    DateTimeOffset AlertSince,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt);

/// <summary>
/// Đọc và đánh dấu thông báo in-app. Tách khỏi <see cref="INotificationStore"/> (đường gửi mail). IDOR bằng cấu trúc (design §5.5): MỌI phương thức nhận
/// <c>userId</c> ở tham số đầu và mọi câu lệnh đều lọc theo nó; không có phương thức nào đọc theo id trần.
/// </summary>
public interface IInboxStore
{
    /// <summary>Mới nhất trước theo <c>(CreatedAt, Id)</c>. <paramref name="after"/> = chỉ các dòng ĐỨNG SAU vị trí đó.</summary>
    Task<IReadOnlyList<InboxEntry>> ListAsync(Guid userId, bool unreadOnly, InboxCursor? after, int take, CancellationToken ct);

    /// <summary>Số chưa đọc, đếm tối đa <paramref name="limit"/> dòng (chi phí bị chặn).</summary>
    Task<int> CountUnreadAsync(Guid userId, int limit, CancellationToken ct);

    /// <summary>Đặt đã đọc, giữ thời điểm đọc đầu tiên. <c>null</c> = không có thông báo này CỦA người dùng này.</summary>
    Task<InboxEntry?> MarkReadAsync(Guid userId, Guid id, DateTimeOffset now, CancellationToken ct);

    /// <summary>
    /// Đánh dấu đã đọc mọi thông báo chưa đọc của người dùng từ <paramref name="upTo"/> trở về trước (kể cả nó). Trả số dòng đổi; <c>null</c> = <paramref name="upTo"/>
    /// không phải thông báo của người dùng này.
    /// </summary>
    Task<int?> MarkAllReadAsync(Guid userId, Guid upTo, DateTimeOffset now, CancellationToken ct);
}
