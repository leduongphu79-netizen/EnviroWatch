using System.Collections.Frozen;
using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>
/// 13 metric, chép từ <c>prototype/src/metrics.js</c> (nhãn, đơn vị, số lẻ, dải). Thứ tự khai báo là
/// thứ tự hiển thị (<c>METRIC_ORDER</c>) — phải tường minh vì <see cref="EnviroMetrics.All"/> là HashSet.
/// </summary>
/// <remarks>
/// Đây là bảng nội bộ của Environmental (design §13, câu 11). Đơn vị + thứ tự được đối chiếu chéo với
/// Alert/Ingestion trong <c>tests/EnviroWatch.IntegrationTests</c>; đổi ở đây mà không đổi bên kia thì test đỏ.
/// KHÔNG sửa số trong dải nếu không sửa prototype — test biên dùng bảng kỳ vọng viết tay riêng.
/// </remarks>
public static class MetricDefinitions
{
    private const double Inf = double.PositiveInfinity;
    private const string Ugm3 = "µg/m³";

    public static IReadOnlyList<MetricGroup> Groups { get; } =
    [
        new("air", "Air quality"),
        new("weather", "Weather & sun"),
        new("noise", "Noise"),
    ];

    public static IReadOnlyList<MetricDefinition> Ordered { get; } =
    [
        new(EnviroMetrics.Aqi, "Air Quality Index (US)", "AQI", "", "air", 0, MetricStandards.UsEpa,
            Bands((50, "Good", 0), (100, "Moderate", 1), (150, "Unhealthy for sensitive groups", 2),
                  (200, "Unhealthy", 3), (300, "Very unhealthy", 4), (Inf, "Hazardous", 5))),
        new(EnviroMetrics.Pm25, "PM2.5", "PM2.5", Ugm3, "air", 1, MetricStandards.UsEpa2024,
            Bands((9.0, "Good", 0), (35.4, "Moderate", 1), (55.4, "Unhealthy for sensitive groups", 2),
                  (125.4, "Unhealthy", 3), (225.4, "Very unhealthy", 4), (Inf, "Hazardous", 5))),
        new(EnviroMetrics.Pm10, "PM10", "PM10", Ugm3, "air", 1, MetricStandards.UsEpa,
            Bands((54, "Good", 0), (154, "Moderate", 1), (254, "Unhealthy for sensitive groups", 2),
                  (354, "Unhealthy", 3), (424, "Very unhealthy", 4), (Inf, "Hazardous", 5))),
        new(EnviroMetrics.Co, "Carbon monoxide (CO)", "CO", Ugm3, "air", 0, MetricStandards.Illustrative,
            Bands((4000, "Good", 0), (10000, "Moderate", 1), (15000, "Poor", 2),
                  (30000, "Very poor", 3), (Inf, "Extremely poor", 4))),
        new(EnviroMetrics.No2, "Nitrogen dioxide (NO₂)", "NO₂", Ugm3, "air", 1, MetricStandards.EeaHourly,
            Bands((40, "Good", 0), (90, "Fair", 1), (120, "Moderate", 2),
                  (230, "Poor", 3), (340, "Very poor", 4), (Inf, "Extremely poor", 5))),
        new(EnviroMetrics.So2, "Sulphur dioxide (SO₂)", "SO₂", Ugm3, "air", 1, MetricStandards.EeaHourly,
            Bands((100, "Good", 0), (200, "Fair", 1), (350, "Moderate", 2),
                  (500, "Poor", 3), (750, "Very poor", 4), (Inf, "Extremely poor", 5))),
        new(EnviroMetrics.O3, "Ozone (O₃)", "O₃", Ugm3, "air", 1, MetricStandards.EeaHourly,
            Bands((50, "Good", 0), (100, "Fair", 1), (130, "Moderate", 2),
                  (240, "Poor", 3), (380, "Very poor", 4), (Inf, "Extremely poor", 5))),
        new(EnviroMetrics.Temperature, "Temperature", "Temp", "°C", "weather", 1, MetricStandards.Illustrative,
            Bands((15, "Cool", 0), (28, "Comfortable", 0), (33, "Warm", 1), (38, "Hot", 3), (Inf, "Extreme heat", 5))),
        new(EnviroMetrics.Humidity, "Relative humidity", "Humidity", "%", "weather", 0, MetricStandards.Illustrative,
            Bands((30, "Dry", 1), (60, "Comfortable", 0), (80, "Humid", 1), (Inf, "Very humid", 2))),
        new(EnviroMetrics.Uv, "UV index", "UV", "", "weather", 1, MetricStandards.WhoUv,
            Bands((2.9, "Low", 0), (5.9, "Moderate", 1), (7.9, "High", 2), (10.9, "Very high", 3), (Inf, "Extreme", 5))),
        new(EnviroMetrics.Rainfall, "Rainfall", "Rain", "mm", "weather", 1, MetricStandards.Illustrative,
            Bands((0, "No rain", 0), (2.5, "Light", 1), (7.6, "Moderate", 2), (50, "Heavy", 3), (Inf, "Violent", 5)),
            // Yêu cầu của chủ dự án (design §13): giá trị gộp bucket là trung bình các số đo "mm trong giờ
            // trước đó" của Open-Meteo, tức xấp xỉ mm/giờ trung bình — KHÔNG phải tổng lượng mưa.
            Note: "Approximately the average mm per hour; not total rainfall."),
        new(EnviroMetrics.Wind, "Wind speed", "Wind", "km/h", "weather", 1, MetricStandards.Illustrative,
            Bands((19.9, "Light", 0), (38.9, "Moderate", 1), (61.9, "Strong", 2), (88.9, "Gale", 4), (Inf, "Storm", 5))),
        new(EnviroMetrics.Noise, "Noise level", "Noise", "dB", "noise", 0, MetricStandards.Illustrative,
            Bands((55, "Quiet", 0), (70, "Moderate", 1), (85, "Loud", 2), (100, "Very loud (harmful)", 4), (Inf, "Dangerous", 5))),
    ];

    private static readonly FrozenDictionary<string, MetricDefinition> ByMetric =
        Ordered.ToFrozenDictionary(d => d.Metric, StringComparer.Ordinal);

    public static IReadOnlyList<string> OrderedNames { get; } = Ordered.Select(d => d.Metric).ToArray();

    /// <summary>Tra theo tên, phân biệt hoa/thường (whitelist của API).</summary>
    public static MetricDefinition? Find(string? metric) =>
        metric is null ? null : ByMetric.GetValueOrDefault(metric);

    private static MetricBand[] Bands(params (double UpTo, string Label, int Level)[] bands) =>
        bands.Select(b => new MetricBand(double.IsPositiveInfinity(b.UpTo) ? null : b.UpTo, b.Label, b.Level)).ToArray();
}
