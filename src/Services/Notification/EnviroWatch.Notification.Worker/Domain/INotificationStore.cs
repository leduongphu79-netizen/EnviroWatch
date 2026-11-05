namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Lưu thông báo in-app + bản ghi gửi. Hai bảo đảm mà mọi implementation phải giữ:
/// <list type="number">
///   <item><b>Idempotent:</b> <see cref="InsertPlannedAsync"/> bỏ qua (không lỗi) dòng đã có cùng
///   (RuleId, RegionId, Since, UserId).</item>
///   <item><b>Claim nguyên tử:</b> một delivery chỉ được trả về cho ĐÚNG MỘT bên gọi
///   <see cref="ClaimForAlertAsync"/> / <see cref="ClaimDueForRetryAsync"/> (status → <c>sending</c>), nên
///   consumer và sweeper không bao giờ cùng gửi một mail.</item>
/// </list>
/// Các hàm <c>Mark*</c> chỉ có tác dụng khi delivery đang <c>sending</c>.
/// </summary>
public interface INotificationStore
{
    /// <summary>Lần gửi email thành công gần nhất (sent_at ≥ <paramref name="sentAfter"/>) theo subscription, cho cùng luật + vùng.</summary>
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetLastEmailSentAsync(
        IReadOnlyCollection<Guid> subscriptionIds, Guid ruleId, Guid regionId, DateTimeOffset sentAfter, CancellationToken ct);

    /// <summary>Ghi notification + delivery; trả về số dòng notification MỚI (dòng trùng bị bỏ qua).</summary>
    Task<int> InsertPlannedAsync(
        AlertNotice notice, IReadOnlyList<PlannedNotification> items, Guid? sourceMessageId, DateTimeOffset now, CancellationToken ct);

    /// <summary>Claim mọi delivery còn gửi được của một đợt cảnh báo (pending / failed / sending quá lease).</summary>
    Task<IReadOnlyList<ClaimedDelivery>> ClaimForAlertAsync(AlertKey key, ClaimPolicy policy, DateTimeOffset now, CancellationToken ct);

    /// <summary>Claim (SKIP LOCKED) các delivery pending/failed đã nằm yên ≥ <paramref name="minIdle"/>, hoặc sending quá lease.</summary>
    Task<IReadOnlyList<ClaimedDelivery>> ClaimDueForRetryAsync(
        ClaimPolicy policy, TimeSpan minIdle, int batchSize, DateTimeOffset now, CancellationToken ct);

    Task MarkSentAsync(Guid deliveryId, DateTimeOffset now, CancellationToken ct);

    /// <summary>
    /// Lỗi tạm thời → <c>failed</c>; nếu đã dùng hết <paramref name="maxAttempts"/> → <c>abandoned</c>.
    /// Trả về trạng thái sau cùng.
    /// </summary>
    Task<string> MarkFailedAsync(Guid deliveryId, string detail, int maxAttempts, DateTimeOffset now, CancellationToken ct);

    /// <summary>Lỗi vĩnh viễn → <c>rejected</c> (không bao giờ được claim lại).</summary>
    Task MarkRejectedAsync(Guid deliveryId, string detail, DateTimeOffset now, CancellationToken ct);

    /// <summary>pending/failed/sending-quá-lease đã hết lượt hoặc quá cũ → <c>abandoned</c>. Trả về số dòng.</summary>
    Task<int> AbandonExhaustedAsync(ClaimPolicy policy, DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<DeliverySummary>> GetDeliveriesForAlertAsync(AlertKey key, CancellationToken ct);
}
