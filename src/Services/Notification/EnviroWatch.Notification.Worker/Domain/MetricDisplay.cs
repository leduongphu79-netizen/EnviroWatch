using System.Globalization;
using EnviroWatch.Contracts.Metrics;

namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Tên hiển thị, đơn vị và số chữ số thập phân của 13 metric — chỉ để trình bày trong email.
/// Đơn vị khớp <c>MetricCatalog</c> của Alert / <c>MetricUnits</c> của Ingestion; số thập phân khớp
/// bảng <c>decimals</c> (docs/ingestion-service-design.md §4.1).
/// </summary>
/// <remarks>TODO Phase 2: gom cùng MetricCatalog của Alert lên BuildingBlocks làm nguồn chung.</remarks>
public static class MetricDisplay
{
    private const string Microgram = "µg/m³";

    private sealed record Info(string Name, string Unit, int Decimals);

    private static readonly Dictionary<string, Info> ByMetric = new(StringComparer.Ordinal)
    {
        [EnviroMetrics.Aqi] = new("AQI", "", 0),
        [EnviroMetrics.Pm25] = new("PM2.5", Microgram, 1),
        [EnviroMetrics.Pm10] = new("PM10", Microgram, 1),
        [EnviroMetrics.Co] = new("CO", Microgram, 0),
        [EnviroMetrics.No2] = new("NO2", Microgram, 1),
        [EnviroMetrics.So2] = new("SO2", Microgram, 1),
        [EnviroMetrics.O3] = new("O3", Microgram, 1),
        [EnviroMetrics.Temperature] = new("Temperature", "°C", 1),
        [EnviroMetrics.Humidity] = new("Humidity", "%", 0),
        [EnviroMetrics.Uv] = new("UV index", "", 1),
        [EnviroMetrics.Rainfall] = new("Rainfall", "mm", 1),
        [EnviroMetrics.Wind] = new("Wind speed", "km/h", 1),
        [EnviroMetrics.Noise] = new("Noise", "dB", 0),
    };

    public static IReadOnlyCollection<string> Metrics => ByMetric.Keys;

    public static string NameOf(string metric) => Get(metric).Name;

    public static string UnitOf(string metric) => Get(metric).Unit;

    /// <summary>Giá trị kèm đơn vị: <c>162</c>, <c>92 %</c>, <c>35.2 °C</c> (InvariantCulture, không số 0 thừa).</summary>
    public static string FormatValue(string metric, double value)
    {
        var info = Get(metric);
        var number = Math.Round(value, info.Decimals, MidpointRounding.AwayFromZero)
            .ToString("0.#####", CultureInfo.InvariantCulture);
        return info.Unit.Length == 0 ? number : $"{number} {info.Unit}";
    }

    /// <summary><c>AQI 162 (threshold &gt;= 151)</c>.</summary>
    public static string FormatCondition(string metric, double value, string comparator, double threshold) =>
        $"{NameOf(metric)} {FormatValue(metric, value)} (threshold {comparator} {FormatValue(metric, threshold)})";

    private static Info Get(string metric) =>
        ByMetric.TryGetValue(metric, out var info)
            ? info
            : throw new KeyNotFoundException($"Metric '{metric}' không có trong MetricDisplay.");
}
