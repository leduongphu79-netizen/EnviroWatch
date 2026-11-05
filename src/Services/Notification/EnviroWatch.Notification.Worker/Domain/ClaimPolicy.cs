namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Giới hạn khi claim một delivery — áp dụng CHUNG cho consumer (retry MassTransit) và sweeper.
/// </summary>
/// <param name="MaxAttempts">Tổng số lần thử tối đa của một delivery (đếm cả hai đường).</param>
/// <param name="MaxAge">Delivery tạo lâu hơn mốc này thì không gửi nữa (cảnh báo hết giá trị hành động).</param>
/// <param name="Lease">Delivery kẹt ở <c>sending</c> lâu hơn mốc này (worker chết) được claim lại.</param>
public sealed record ClaimPolicy(int MaxAttempts, TimeSpan MaxAge, TimeSpan Lease);
