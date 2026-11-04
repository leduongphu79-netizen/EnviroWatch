using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.Ingestion.Worker.Domain;

/// <summary>
/// Đơn vị chuẩn + số chữ số thập phân hiển thị của 13 metric (theo <c>prototype/src/metrics.js</c>).
/// Bảng nội bộ của Ingestion — KHÔNG phải contract.
/// </summary>
/// <remarks>
/// <c>aqi</c> và <c>uv</c> là chỉ số không thứ nguyên: unit là chuỗi rỗng <c>""</c> (không phải null).
/// Ký tự micro là <c>µ</c> (U+00B5).
/// </remarks>
public static class MetricUnits
{
    public const string MicroGramsPerCubicMeter = "µg/m³";

    private static readonly (string Metric, string Unit, int Decimals)[] Table =
    [
        (EnviroMetrics.Aqi, "", 0),
        (EnviroMetrics.Pm25, MicroGramsPerCubicMeter, 1),
        (EnviroMetrics.Pm10, MicroGramsPerCubicMeter, 1),
        (EnviroMetrics.Co, MicroGramsPerCubicMeter, 0),
        (EnviroMetrics.No2, MicroGramsPerCubicMeter, 1),
        (EnviroMetrics.So2, MicroGramsPerCubicMeter, 1),
        (EnviroMetrics.O3, MicroGramsPerCubicMeter, 1),
        (EnviroMetrics.Temperature, "°C", 1),
        (EnviroMetrics.Humidity, "%", 0),
        (EnviroMetrics.Uv, "", 1),
        (EnviroMetrics.Rainfall, "mm", 1),
        (EnviroMetrics.Wind, "km/h", 1),
        (EnviroMetrics.Noise, "dB", 0),
    ];

    private static readonly Dictionary<string, (string Unit, int Decimals)> ByMetric =
        Table.ToDictionary(t => t.Metric, t => (t.Unit, t.Decimals), StringComparer.Ordinal);

    /// <summary>13 metric theo thứ tự <c>METRIC_ORDER</c> của prototype (= thứ tự khai báo trong EnviroMetrics).</summary>
    public static IReadOnlyList<string> Ordered { get; } = Array.AsReadOnly(Table.Select(t => t.Metric).ToArray());

    public static string Of(string metric) =>
        ByMetric.TryGetValue(metric, out var x)
            ? x.Unit
            : throw new KeyNotFoundException($"Metric '{metric}' không có trong MetricUnits.");

    public static int DecimalsOf(string metric) =>
        ByMetric.TryGetValue(metric, out var x)
            ? x.Decimals
            : throw new KeyNotFoundException($"Metric '{metric}' không có trong MetricUnits.");

    /// <summary>Vị trí của metric trong <see cref="Ordered"/> (dùng để sắp xếp đầu ra).</summary>
    public static int OrderOf(string metric)
    {
        for (var i = 0; i < Table.Length; i++)
        {
            if (Table[i].Metric == metric)
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    /// <summary>
    /// Chuẩn hóa chuỗi đơn vị do nguồn trả về để so sánh: trim và đổi <c>μ</c> (U+03BC, Hy Lạp)
    /// thành <c>µ</c> (U+00B5, micro sign).
    /// </summary>
    public static string NormalizeUnitText(string? unit) =>
        (unit ?? string.Empty).Trim().Replace('μ', 'µ');
}
