using MassTransit;

namespace EnviroWatch.Environmental.Api.Messaging;

/// <summary>Cấu hình receive endpoint dùng chung cho production và test harness (test chỉ rút ngắn retry).</summary>
public static class EnvironmentalEndpoint
{
    public const string QueueName = "environmental-measurement-recorded";

    public static readonly TimeSpan[] DefaultRetryIntervals =
        [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)];

    public static void Configure(
        IReceiveEndpointConfigurator endpoint,
        IRegistrationContext context,
        IReadOnlyList<TimeSpan>? retryIntervals = null)
    {
        // Không cần partition theo RegionId như Alert: mỗi message chỉ là MỘT INSERT giao hoán (ON CONFLICT),
        // không đọc-rồi-ghi, nên xử lý song song không tạo race (design §2.2).
        endpoint.ConcurrentMessageLimit = 8;

        // Retry chỉ có ý nghĩa với lỗi hạ tầng tạm thời (Postgres restart); dữ liệu rác không bao giờ throw.
        endpoint.UseMessageRetry(r => r.Intervals((retryIntervals ?? DefaultRetryIntervals).ToArray()));

        endpoint.ConfigureConsumer<MeasurementRecordedConsumer>(context);
    }
}
