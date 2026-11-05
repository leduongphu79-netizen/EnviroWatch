namespace EnviroWatch.Notification.Worker;

/// <summary>Section <c>Notification:Delivery</c> — giới hạn chung cho consumer và sweeper.</summary>
public sealed class DeliveryOptions
{
    /// <summary>Tổng số lần thử tối đa của một delivery (MassTransit retry + sweeper cộng lại).</summary>
    public int MaxAttempts { get; set; } = 10;

    /// <summary>Delivery cũ hơn mốc này thì bỏ cuộc (<c>abandoned</c>) thay vì gửi muộn.</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromHours(6);

    /// <summary>Delivery kẹt ở <c>sending</c> lâu hơn mốc này được claim lại. Phải lớn hơn <c>Smtp:Timeout</c>.</summary>
    public TimeSpan ClaimLease { get; set; } = TimeSpan.FromMinutes(2);
}
