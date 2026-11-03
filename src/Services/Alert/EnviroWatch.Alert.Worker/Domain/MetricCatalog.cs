using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Thông tin metric mà Alert Service thực sự dùng: tên (để validate luật) và đơn vị (để log).
/// Tên metric lấy từ <see cref="EnviroMetrics"/> trong Contracts, không khai báo lại string literal.
/// </summary>
/// <remarks>
/// Alert Service KHÔNG dùng dải phân loại (bands / classify) hay pm25ToAqi của
/// <c>prototype/src/metrics.js</c>: luật cảnh báo so sánh thẳng với ngưỡng của chính nó.
/// TODO Phase 2: chuyển class này lên BuildingBlocks để Environmental/Ingestion/Notification
/// dùng chung MỘT nguồn metric + đơn vị.
/// </remarks>
public static class MetricCatalog
{
    private const string MicrogramsPerCubicMetre = "µg/m³";

    private static readonly Dictionary<string, string> UnitByMetric = new(StringComparer.Ordinal)
    {
        [EnviroMetrics.Aqi] = string.Empty,
        [EnviroMetrics.Pm25] = MicrogramsPerCubicMetre,
        [EnviroMetrics.Pm10] = MicrogramsPerCubicMetre,
        [EnviroMetrics.Co] = MicrogramsPerCubicMetre,
        [EnviroMetrics.No2] = MicrogramsPerCubicMetre,
        [EnviroMetrics.So2] = MicrogramsPerCubicMetre,
        [EnviroMetrics.O3] = MicrogramsPerCubicMetre,
        [EnviroMetrics.Temperature] = "°C",
        [EnviroMetrics.Humidity] = "%",
        [EnviroMetrics.Uv] = string.Empty,
        [EnviroMetrics.Rainfall] = "mm",
        [EnviroMetrics.Wind] = "km/h",
        [EnviroMetrics.Noise] = "dB"
    };

    /// <summary>13 metric đã biết, đồng bộ với <see cref="EnviroMetrics.All"/>.</summary>
    public static IReadOnlySet<string> Known => EnviroMetrics.All;

    public static IReadOnlyDictionary<string, string> Units => UnitByMetric;

    public static bool IsKnown(string metric) => EnviroMetrics.All.Contains(metric);

    /// <summary>Đơn vị của metric; chuỗi rỗng với metric không đơn vị (aqi, uv).</summary>
    public static string UnitOf(string metric) =>
        UnitByMetric.TryGetValue(metric, out var unit)
            ? unit
            : throw new KeyNotFoundException($"Metric '{metric}' không có trong MetricCatalog.");
}
