namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>Cấu hình Alert Service, bind từ section <c>Alert</c> (env: <c>Alert__ReadingTtl</c>).</summary>
public sealed class AlertOptions
{
    public const string SectionName = "Alert";

    /// <summary>
    /// Số đo cũ hơn khoảng này bị loại khỏi snapshot, nên không ghép được vào luật composite.
    /// </summary>
    /// <remarks>
    /// KHÁC prototype: <c>prototype/src/alerts.js</c> không có TTL vì Ingestor poll cả 13 metric
    /// một lượt nên <c>latest</c> luôn đầy đủ và cùng tuổi.
    /// Mặc định 30 phút = 2x chu kỳ polling dự kiến (15 phút) của Ingestion: nếu TTL bằng đúng
    /// chu kỳ thì reading hết hạn ngay trước khi reading mới tới, làm luật composite chập chờn.
    /// </remarks>
    public TimeSpan ReadingTtl { get; set; } = TimeSpan.FromMinutes(30);
}
