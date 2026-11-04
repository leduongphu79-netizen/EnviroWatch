using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.Ingestion.Worker.Domain;

/// <summary>
/// Khoảng hợp lệ (vật lý / thang đo) của từng metric, ở đơn vị chuẩn của <see cref="MetricUnits"/>.
/// Áp cho MỌI nguồn, TRƯỚC khi chọn nguồn ưu tiên: giá trị ngoài khoảng bị bỏ như thể nguồn không có
/// metric đó (để nguồn kế tiếp / fallback thay thế). Bảng + lý do: docs/ingestion-service-design.md §5.6.
/// </summary>
/// <remarks>
/// Đây là lưới chặn số PHI LÝ (lỗi cảm biến, lỗi đơn vị), không phải phát hiện bất thường: một giá trị
/// sai nhưng nằm trong khoảng (ví dụ WAQI Bangkok 0 °C) vẫn lọt — xem giới hạn đã biết trong design doc.
/// </remarks>
public static class MetricRanges
{
    private static readonly Dictionary<string, (double Min, double Max)> Ranges = new(StringComparer.Ordinal)
    {
        [EnviroMetrics.Aqi] = (0, 999),           // thang WAQI chặn ở 999; Open-Meteo US AQI ≤ 500
        [EnviroMetrics.Pm25] = (0, 2000),         // kỷ lục cháy rừng / khói ~1.000–1.500 µg/m³
        [EnviroMetrics.Pm10] = (0, 10000),        // bão bụi (Bắc Kinh, Lahore) có thể vài nghìn µg/m³
        [EnviroMetrics.Co] = (0, 100000),         // ≈ 87 ppm; nền đô thị ~200–2.000 µg/m³
        [EnviroMetrics.No2] = (0, 2000),          // cực đoan theo giờ ~400–1.000 µg/m³
        [EnviroMetrics.So2] = (0, 5000),          // núi lửa / công nghiệp vài nghìn µg/m³
        [EnviroMetrics.O3] = (0, 1000),           // smog cực đoan ~400–800 µg/m³
        [EnviroMetrics.Temperature] = (-60, 60),  // kỷ lục thế giới −89 / +56,7 °C; 28 region châu Á nằm gọn
        [EnviroMetrics.Humidity] = (0, 100),
        [EnviroMetrics.Uv] = (0, 20),             // cực đại thực tế vùng nhiệt đới thấp ~14–16
        [EnviroMetrics.Rainfall] = (0, 500),      // mm mỗi bước đo; kỷ lục 1 giờ ~305 mm
        [EnviroMetrics.Wind] = (0, 400),          // km/h; kỷ lục gió giật ~408 km/h
        [EnviroMetrics.Noise] = (0, 140),         // dB; ngưỡng đau ~130–140 dB
    };

    public static IReadOnlyDictionary<string, (double Min, double Max)> All => Ranges;

    public static (double Min, double Max) Of(string metric) =>
        Ranges.TryGetValue(metric, out var r)
            ? r
            : throw new KeyNotFoundException($"Metric '{metric}' không có trong MetricRanges.");

    /// <summary>True nếu metric đã biết, giá trị hữu hạn và nằm trong [Min, Max] (bao gồm hai đầu).</summary>
    public static bool IsValid(string metric, double value) =>
        double.IsFinite(value) && Ranges.TryGetValue(metric, out var r) && value >= r.Min && value <= r.Max;
}
