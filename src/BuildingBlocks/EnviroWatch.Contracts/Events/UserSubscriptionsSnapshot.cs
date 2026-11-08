namespace EnviroWatch.Contracts.Events;

/// <summary>
/// Trạng thái đồng bộ MỚI NHẤT của một người dùng, Identity phát cho Notification (docs/subscription-sync-design.md §1).
/// Luôn thay thế toàn bộ bản trước.
/// </summary>
/// <remarks>
/// Nghĩa đông cứng: <paramref name="Version"/> lớn hơn thì mới hơn; <paramref name="Subscriptions"/> thay thế toàn bộ;
/// <c>RuleIds = null</c> là mọi luật; <paramref name="Active"/> <c>false</c> là không gửi gì. Chỉ được thêm trường mà khi vắng mặt
/// consumer hành xử an toàn; thay đổi phá vỡ thì tạo record mới có hậu tố phiên bản (§1.2).
/// </remarks>
/// <param name="Version">Tăng đơn điệu theo người dùng; là thứ DUY NHẤT quyết định thứ tự.</param>
/// <param name="Active"><c>false</c> thì <paramref name="Subscriptions"/> rỗng.</param>
/// <param name="Email"><c>null</c> khi <paramref name="Subscriptions"/> rỗng: không cần thì không đưa email lên bus.</param>
/// <param name="DisplayName"><c>null</c> cùng lúc với <paramref name="Email"/>.</param>
/// <param name="Subscriptions">Chỉ các mục ĐANG HIỆU LỰC; rỗng = không nhận gì.</param>
/// <param name="Timestamp">Lúc dựng snapshot; chỉ để truy vết, KHÔNG dùng để so thứ tự.</param>
public record UserSubscriptionsSnapshot(
    Guid UserId,
    long Version,
    bool Active,
    string? Email,
    string? DisplayName,
    IReadOnlyList<UserSubscriptionEntry> Subscriptions,
    DateTimeOffset Timestamp);
