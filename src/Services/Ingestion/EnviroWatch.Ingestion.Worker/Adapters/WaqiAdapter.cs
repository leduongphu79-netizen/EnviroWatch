using System.Globalization;
using System.Text.Json;
using EnviroWatch.Contracts.Metrics;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EnviroWatch.Ingestion.Worker.Adapters;

/// <summary>
/// WAQI (trạm quan trắc thật, cần token) — port <c>prototype/src/adapters/waqi.js</c>.
/// <b>Chỉ cung cấp AQI tổng</b> (khác prototype: bỏ nhiệt độ / độ ẩm / gió của trạm — xem design doc §4.3).
/// </summary>
/// <remarks>
/// <b>Token đi trên query string</b> nên: (1) HttpClient <c>waqi</c> đăng ký với <c>RemoveAllLoggers()</c> —
/// IHttpClientFactory không log URL; (2) mọi message lỗi đi qua <see cref="Redact"/>; (3) adapter tự nó
/// không bao giờ log URL. Có test bắt token rò rỉ.
/// </remarks>
public sealed class WaqiAdapter : IDataSourceAdapter
{
    public const string HttpClientName = "waqi";
    public const string RedactedToken = "***";

    private readonly IHttpClientFactory _httpFactory;
    private readonly WaqiOptions _options;
    private readonly ILogger _logger;

    public WaqiAdapter(IHttpClientFactory httpFactory, WaqiOptions options, ILogger<WaqiAdapter>? logger = null)
    {
        if (!options.HasToken)
        {
            throw new ArgumentException("WaqiAdapter requires a token (Ingestion:Waqi:Token / WAQI_API_KEY).", nameof(options));
        }

        _httpFactory = httpFactory;
        _options = options;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Name => Sources.Waqi;

    public async Task<IReadOnlyList<RawMeasurement>> FetchAsync(Region region, DateTimeOffset now, CancellationToken ct)
    {
        var url = new Uri(string.Create(CultureInfo.InvariantCulture,
            $"{_options.BaseUrl.TrimEnd('/')}/feed/geo:{region.Latitude};{region.Longitude}/?token={Uri.EscapeDataString(_options.Token)}"));

        try
        {
            using var doc = await HttpJson.GetAsync(_httpFactory.CreateClient(HttpClientName), url, ct).ConfigureAwait(false);
            var parsed = Parse(doc.RootElement, region, now, _options.MaxStationAge, _options.MaxStationDistanceKm);

            _logger.LogInformation(
                "WAQI {Region}: station '{Station}' (idx {StationIdx}) {DistanceKm:0.0} km away, observed at {ObservedTime}, {Count} metrics",
                region.Slug, parsed.StationName ?? "?", parsed.StationIdx ?? "?", parsed.DistanceKm,
                parsed.ObservedAt?.ToString("O") ?? "?", parsed.Measurements.Count);

            return parsed.Measurements;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Phòng thủ: dù message gốc có gì, token không được đi ra ngoài adapter.
            throw new DataSourceException(Redact(ex.Message, _options.Token));
        }
    }

    /// <summary>Thay mọi lần xuất hiện của token (thô và đã URL-encode) bằng <c>***</c>.</summary>
    public static string Redact(string text, string token)
    {
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(text))
        {
            return text;
        }

        return text.Replace(token, RedactedToken, StringComparison.Ordinal)
            .Replace(Uri.EscapeDataString(token), RedactedToken, StringComparison.Ordinal);
    }

    public sealed record ParseResult(
        IReadOnlyList<RawMeasurement> Measurements,
        string? StationName,
        string? StationIdx,
        DateTimeOffset? ObservedAt,
        double DistanceKm);

    /// <summary>
    /// Parse body của <c>/feed/geo:...</c>. Ném <see cref="DataSourceException"/> (để nguồn khác thay thế) khi:
    /// <c>status != ok</c>; trạm thiếu <c>city.geo</c> hoặc xa region hơn <paramref name="maxStationDistanceKm"/>;
    /// <c>time.iso</c> cũ hơn <paramref name="maxStationAge"/>. Message có tên trạm + khoảng cách, không có token.
    /// </summary>
    public static ParseResult Parse(
        JsonElement body,
        Region region,
        DateTimeOffset now,
        TimeSpan maxStationAge,
        double maxStationDistanceKm)
    {
        var status = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("status", out var s) &&
                     s.ValueKind == JsonValueKind.String
            ? s.GetString()
            : null;

        body.TryGetProperty("data", out var data);
        if (status != "ok")
        {
            var detail = data.ValueKind == JsonValueKind.String ? data.GetString() : "unexpected response";
            throw new DataSourceException($"WAQI error: {detail}");
        }

        if (data.ValueKind != JsonValueKind.Object)
        {
            throw new DataSourceException("WAQI error: unexpected response");
        }

        string? stationName = null;
        if (data.TryGetProperty("city", out var city) && city.ValueKind == JsonValueKind.Object &&
            city.TryGetProperty("name", out var cn) && cn.ValueKind == JsonValueKind.String)
        {
            stationName = cn.GetString();
        }

        string? stationIdx = data.TryGetProperty("idx", out var idx) ? idx.ToString() : null;

        // feed/geo: trả trạm gần nhất CÒN số liệu — có thể ở nước khác. Thiếu geo thì không kiểm chứng
        // được nên cũng loại.
        if (!TryReadGeo(city, out var stationLat, out var stationLon))
        {
            throw new DataSourceException(
                $"WAQI station '{stationName ?? "?"}' for {region.Slug} has no city.geo coordinates — rejected");
        }

        var distanceKm = GeoDistance.HaversineKm(region.Latitude, region.Longitude, stationLat, stationLon);
        if (distanceKm > maxStationDistanceKm)
        {
            throw new DataSourceException(string.Create(CultureInfo.InvariantCulture,
                $"WAQI station '{stationName ?? "?"}' is {distanceKm:0.0} km from {region.Slug} (max {maxStationDistanceKm} km) — rejected"));
        }

        DateTimeOffset? observedAt = null;
        if (data.TryGetProperty("time", out var time) && time.ValueKind == JsonValueKind.Object &&
            time.TryGetProperty("iso", out var iso) && iso.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(iso.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
        {
            observedAt = t;
        }

        if (observedAt is { } at && now - at > maxStationAge)
        {
            throw new DataSourceException(
                $"WAQI station '{stationName ?? "?"}' data is stale: observed {at:O}, older than {maxStationAge}");
        }

        // CHỈ lấy aqi. Nhiệt độ / độ ẩm / gió của trạm (iaqi.t/h/w) KHÔNG dùng: chúng chỉ được chọn đúng
        // lúc Open-Meteo lỗi — cũng là lúc không có gì để kiểm chứng cảm biến trạm (smoke 3a: WAQI Bangkok
        // báo 0 °C khi Open-Meteo là 27,7 °C). Khi đó fallback lấp, nhãn simulated-fallback rõ ràng.
        var result = new List<RawMeasurement>();
        if (ReadAqi(data) is { } aqi && double.IsFinite(aqi))
        {
            result.Add(new RawMeasurement(EnviroMetrics.Aqi, aqi, Sources.Waqi));
        }

        return new ParseResult(result, stationName, stationIdx, observedAt, distanceKm);
    }

    /// <summary><c>city.geo</c> = <c>[lat, lon]</c>.</summary>
    private static bool TryReadGeo(JsonElement city, out double lat, out double lon)
    {
        lat = lon = 0;
        if (city.ValueKind != JsonValueKind.Object || !city.TryGetProperty("geo", out var geo) ||
            geo.ValueKind != JsonValueKind.Array || geo.GetArrayLength() < 2)
        {
            return false;
        }

        if (!TryNumber(geo[0], out lat) || !TryNumber(geo[1], out lon))
        {
            return false;
        }

        return lat is >= -90 and <= 90 && lon is >= -180 and <= 180;
    }

    private static bool TryNumber(JsonElement e, out double value)
    {
        value = 0;
        return e.ValueKind switch
        {
            JsonValueKind.Number => e.TryGetDouble(out value) && double.IsFinite(value),
            JsonValueKind.String => double.TryParse(e.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                                    double.IsFinite(value),
            _ => false,
        };
    }

    private static double? ReadAqi(JsonElement data)
    {
        if (!data.TryGetProperty("aqi", out var aqi))
        {
            return null;
        }

        return aqi.ValueKind switch
        {
            JsonValueKind.Number when aqi.TryGetDouble(out var d) => d,
            // WAQI trả "-" khi trạm không có số liệu.
            JsonValueKind.String when double.TryParse(aqi.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
            _ => null,
        };
    }
}
