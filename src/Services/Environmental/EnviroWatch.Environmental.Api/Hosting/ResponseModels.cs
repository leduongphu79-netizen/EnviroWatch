using System.Globalization;
using EnviroWatch.Contracts.Regions;
using EnviroWatch.Environmental.Api.Domain;
using EnviroWatch.Environmental.Api.Domain.Simulation;

namespace EnviroWatch.Environmental.Api.Hosting;

// Hình dạng JSON của API (camelCase mặc định của minimal API). Tách khỏi Domain để đổi hình dạng phản hồi
// không kéo theo đổi lõi. Null được GIỮ trong JSON (activeAlerts: null có nghĩa — design §13, câu 1).

public sealed record RegionDto(Guid Id, string Slug, string Name, string Country, double Lat, double Lon)
{
    public static RegionDto Create(Region r) => new(r.Id, r.Slug, r.Name, r.Country, r.Latitude, r.Longitude);
}

public sealed record RegionRefDto(Guid Id, string Slug, string Name, string Country)
{
    public static RegionRefDto Create(Region r) => new(r.Id, r.Slug, r.Name, r.Country);
}

public sealed record BandDto(double? UpTo, string Label, int Level, string Color);

public sealed record MetricInfoDto(
    string Metric, string Label, string Short, string Unit, string Group, int Decimals,
    string Standard, bool Illustrative, string? Note, IReadOnlyList<BandDto> Bands)
{
    public static MetricInfoDto Create(MetricDefinition d) => new(
        d.Metric, d.Label, d.Short, d.Unit, d.Group, d.Decimals, d.Standard, d.Illustrative, d.Note,
        d.Bands.Select(b => new BandDto(b.UpTo, b.Label, b.Level, CategoryPalette.ForLevel(b.Level))).ToArray());
}

public sealed record MetricsResponse(IReadOnlyList<MetricGroup> Groups, IReadOnlyList<MetricInfoDto> Metrics);

public sealed record CurrentMetricDto(
    string Metric, string Label, string Short, string Unit,
    double? Value, string? Display, DateTimeOffset? RecordedAt, string? Source, bool? Stale, Category? Category);

public sealed record CurrentResponse(RegionRefDto Region, DateTimeOffset? UpdatedAt, IReadOnlyList<CurrentMetricDto> Metrics)
{
    public static CurrentResponse Create(CurrentSnapshot s) => new(
        RegionRefDto.Create(s.Region),
        s.UpdatedAt,
        s.Metrics.Select(m => new CurrentMetricDto(
            m.Definition.Metric,
            m.Definition.Label,
            m.Definition.Short,
            // Luôn trả đơn vị chuẩn của catalog, kể cả khi message gửi đơn vị khác (đã log ở consumer).
            m.Definition.Unit,
            m.Reading?.Value,
            m.Reading is null ? null : Display(m.Reading.Value, m.Definition.Decimals),
            m.Reading?.RecordedAt,
            m.Reading?.Source,
            m.Stale,
            m.Category)).ToArray());

    /// <summary>Tương đương <c>value.toFixed(decimals)</c> của prototype.</summary>
    public static string Display(double value, int decimals) =>
        value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}

public sealed record HistoryPointDto(DateTimeOffset T, double Avg, double Min, double Max, int Count);

public sealed record HistoryResponse(
    RegionRefDto Region, string Metric, string Unit, int Hours, string Bucket,
    DateTimeOffset From, DateTimeOffset To, IReadOnlyList<HistoryPointDto> Points)
{
    public static HistoryResponse Create(HistorySeries s) => new(
        RegionRefDto.Create(s.Region),
        s.Metric.Metric,
        s.Metric.Unit,
        s.Hours,
        BucketPlanner.ToIso(s.BucketWidth),
        s.From,
        s.To,
        s.Points.Select(p => new HistoryPointDto(p.Start, p.Avg, p.Min, p.Max, p.Count)).ToArray());
}

/// <summary>Object chứ không phải số trần, để client không thể dùng giá trị mà không thấy cờ <c>simulated</c>.</summary>
public sealed record WindDirectionDto(int Degrees)
{
    public bool Simulated => true;
}

public sealed record MapEntryDto(
    Guid Id, string Slug, string Name, string Country, double Lat, double Lon,
    double? Aqi, DateTimeOffset? AqiRecordedAt, Category Category,
    double? Pm25, double? Temperature, double? Humidity, double? Wind,
    WindDirectionDto WindDirection, int? ActiveAlerts)
{
    public static MapEntryDto Create(MapEntry e) => new(
        e.Region.Id, e.Region.Slug, e.Region.Name, e.Region.Country, e.Region.Latitude, e.Region.Longitude,
        e.Aqi?.Value, e.Aqi?.RecordedAt, e.Category,
        e.Pm25, e.Temperature, e.Humidity, e.Wind,
        new WindDirectionDto(e.WindDirectionDegrees), e.ActiveAlerts);
}

public sealed record FiresResponse(string GeneratedFor, IReadOnlyList<FireHotspot> Hotspots)
{
    public bool Simulated => true;

    public string Source => "simulated-firms";

    public static FiresResponse Create(FireReport r) =>
        new(r.GeneratedFor.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), r.Hotspots);
}
