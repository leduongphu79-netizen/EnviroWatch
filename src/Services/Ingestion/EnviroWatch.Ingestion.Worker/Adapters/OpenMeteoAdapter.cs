using System.Globalization;
using System.Text.Json;
using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EnviroWatch.Ingestion.Worker.Adapters;

/// <summary>
/// Open-Meteo (miễn phí, không key) — port <c>prototype/src/adapters/openMeteo.js</c>.
/// Hai endpoint gọi song song; một endpoint lỗi vẫn trả phần còn lại, cả hai lỗi thì ném.
/// </summary>
public sealed class OpenMeteoAdapter : IDataSourceAdapter
{
    public const string HttpClientName = "open-meteo";

    /// <summary>field Open-Meteo → (metric, đơn vị Open-Meteo mong đợi). Đơn vị đã khớp đơn vị chuẩn.</summary>
    public static readonly IReadOnlyList<(string Field, string Metric, string ExpectedUnit)> WeatherFields =
    [
        ("temperature_2m", EnviroMetrics.Temperature, "°C"),
        ("relative_humidity_2m", EnviroMetrics.Humidity, "%"),
        ("precipitation", EnviroMetrics.Rainfall, "mm"),
        ("wind_speed_10m", EnviroMetrics.Wind, "km/h"), // vì gửi wind_speed_unit=kmh
    ];

    public static readonly IReadOnlyList<(string Field, string Metric, string ExpectedUnit)> AirFields =
    [
        ("us_aqi", EnviroMetrics.Aqi, "USAQI"),
        ("pm2_5", EnviroMetrics.Pm25, MetricUnits.MicroGramsPerCubicMeter),
        ("pm10", EnviroMetrics.Pm10, MetricUnits.MicroGramsPerCubicMeter),
        ("carbon_monoxide", EnviroMetrics.Co, MetricUnits.MicroGramsPerCubicMeter),
        ("nitrogen_dioxide", EnviroMetrics.No2, MetricUnits.MicroGramsPerCubicMeter),
        ("sulphur_dioxide", EnviroMetrics.So2, MetricUnits.MicroGramsPerCubicMeter),
        ("ozone", EnviroMetrics.O3, MetricUnits.MicroGramsPerCubicMeter),
        ("uv_index", EnviroMetrics.Uv, ""),
    ];

    private readonly IHttpClientFactory _httpFactory;
    private readonly OpenMeteoOptions _options;
    private readonly ILogger _logger;

    public OpenMeteoAdapter(IHttpClientFactory httpFactory, OpenMeteoOptions options, ILogger<OpenMeteoAdapter>? logger = null)
    {
        _httpFactory = httpFactory;
        _options = options;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Name => Sources.OpenMeteo;

    public async Task<IReadOnlyList<RawMeasurement>> FetchAsync(Region region, DateTimeOffset now, CancellationToken ct)
    {
        var http = _httpFactory.CreateClient(HttpClientName);
        var loc = string.Create(CultureInfo.InvariantCulture,
            $"latitude={region.Latitude}&longitude={region.Longitude}&timezone=auto");

        var weatherUrl = new Uri(
            $"{_options.WeatherUrl}?{loc}&current={string.Join(',', WeatherFields.Select(f => f.Field))}&wind_speed_unit=kmh");
        var airUrl = new Uri($"{_options.AirQualityUrl}?{loc}&current={string.Join(',', AirFields.Select(f => f.Field))}");

        var weatherTask = HttpJson.GetAsync(http, weatherUrl, ct);
        var airTask = HttpJson.GetAsync(http, airUrl, ct);

        var (weather, weatherError) = await Settle(weatherTask, ct).ConfigureAwait(false);
        var (air, airError) = await Settle(airTask, ct).ConfigureAwait(false);

        using (weather)
        using (air)
        {
            if (weather is null && air is null)
            {
                throw new DataSourceException($"weather: {weatherError!.Message}; air: {airError!.Message}");
            }

            var result = new List<RawMeasurement>();
            if (weather is not null)
            {
                result.AddRange(Parse(weather.RootElement, WeatherFields, region, "weather", _logger));
            }

            if (air is not null)
            {
                result.AddRange(Parse(air.RootElement, AirFields, region, "air", _logger));
            }

            return result;
        }
    }

    private static async Task<(JsonDocument? Doc, Exception? Error)> Settle(Task<JsonDocument> task, CancellationToken ct)
    {
        try
        {
            return (await task.ConfigureAwait(false), null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (null, ex);
        }
    }

    /// <summary>
    /// Đọc <c>current.*</c>. Chỉ nhận số hữu hạn. Nếu có <c>current_units</c> mà đơn vị KHÁC kỳ vọng thì
    /// BỎ metric đó + log Warning (không tự quy đổi) — fallback sẽ lấp.
    /// </summary>
    public static IReadOnlyList<RawMeasurement> Parse(
        JsonElement body,
        IReadOnlyList<(string Field, string Metric, string ExpectedUnit)> fields,
        Region region,
        string endpoint,
        ILogger logger)
    {
        var result = new List<RawMeasurement>();
        if (body.ValueKind != JsonValueKind.Object ||
            !body.TryGetProperty("current", out var current) ||
            current.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        var hasUnits = body.TryGetProperty("current_units", out var units) && units.ValueKind == JsonValueKind.Object;

        if (logger.IsEnabled(LogLevel.Debug))
        {
            // Hạn chế đã biết: event mang thời điểm POLL, không phải giờ quan trắc của nguồn — log để truy vết.
            var observed = current.TryGetProperty("time", out var t) ? t.ToString() : "?";
            var offset = body.TryGetProperty("utc_offset_seconds", out var o) ? o.ToString() : "?";
            logger.LogDebug("Open-Meteo {Endpoint} {Region}: observed at {ObservedTime} (utc_offset_seconds={Offset})",
                endpoint, region.Slug, observed, offset);
        }

        foreach (var (field, metric, expectedUnit) in fields)
        {
            if (!current.TryGetProperty(field, out var v) || v.ValueKind != JsonValueKind.Number ||
                !v.TryGetDouble(out var value) || !double.IsFinite(value))
            {
                continue;
            }

            if (hasUnits && units.TryGetProperty(field, out var u) && u.ValueKind == JsonValueKind.String)
            {
                var actual = MetricUnits.NormalizeUnitText(u.GetString());
                if (!string.Equals(actual, MetricUnits.NormalizeUnitText(expectedUnit), StringComparison.Ordinal))
                {
                    logger.LogWarning(
                        "Open-Meteo {Region}: field {Field} has unit '{ActualUnit}', expected '{ExpectedUnit}' — metric {Metric} dropped",
                        region.Slug, field, actual, expectedUnit, metric);
                    continue;
                }
            }

            result.Add(new RawMeasurement(metric, value, Sources.OpenMeteo));
        }

        return result;
    }
}
