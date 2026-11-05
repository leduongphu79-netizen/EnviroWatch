namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Trạng thái của một lần gửi (<c>notification_deliveries.status</c>).
/// </summary>
/// <remarks>
/// Vòng đời: <c>pending</c> → (claim nguyên tử) <c>sending</c> → <c>sent</c> | <c>failed</c> | <c>rejected</c>;
/// <c>failed</c> → <c>sending</c> (retry MassTransit hoặc sweeper) ... → <c>abandoned</c> khi quá số lần / quá cũ.
/// <c>suppressed</c> do cooldown, đặt ngay lúc lập kế hoạch, không bao giờ gửi.
/// <c>sending</c> quá <c>ClaimLease</c> (worker chết giữa chừng) được claim lại.
/// </remarks>
public static class DeliveryStatus
{
    public const string Pending = "pending";
    public const string Sending = "sending";
    public const string Sent = "sent";
    public const string Failed = "failed";
    public const string Rejected = "rejected";
    public const string Suppressed = "suppressed";
    public const string Abandoned = "abandoned";

    public static readonly IReadOnlyList<string> All =
        new[] { Pending, Sending, Sent, Failed, Rejected, Suppressed, Abandoned };
}
